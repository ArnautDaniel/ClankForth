/* The compression vocabulary: DEFLATE (RFC 1951) both ways, and gzip's wrapping (RFC 1952) - what a web server's
 * pages go in (Content-Encoding: gzip) and a WebSocket's messages (permessage-deflate, RFC 7692). The work is zlib's;
 * a call keeps nothing after it and shares nothing with another: any actor's, on any node, at once. Every host has
 * it (USING: compression ;). Docs: docs/libraries.md, "compression". */
#include "forth_internal.h"

#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <zlib.h>

#define INPUT_MAX ((size_t)1 << 30)   /* bytes deflate takes at once, at most */
#define GZIP_HEADER 10
#define GZIP_TRAILER 8            /* its CRC-32 and length */
#define GZIP_ID1 0x1f
#define GZIP_ID2 0x8b
#define GZIP_DEFLATE 8
#define GZIP_OS_UNKNOWN 255
#define GZ_FHCRC 2                /* gzip's flags: a header CRC, extra fields, a name, a comment */
#define GZ_FEXTRA 4
#define GZ_FNAME 8
#define GZ_FCOMMENT 16

/* ---- bytes out ---- */
typedef struct Out {
    uint8_t *p;
    size_t n, cap;
    int failed;   /* out of memory */
} Out;

static void out_byte(Out *o, uint8_t b) {
    if (o->n == o->cap) {
        size_t cap = o->cap ? o->cap * 2 : 1024;
        uint8_t *p = realloc(o->p, cap);

        if (p == NULL) {
            o->failed = 1;
            return;
        }
        o->p = p;
        o->cap = cap;
    }
    o->p[o->n++] = b;
}
static void out_le32(Out *o, uint32_t x) {
    int i;

    for (i = 0; i < 4; i++) {
        out_byte(o, (uint8_t)(x >> (8 * i)));
    }
}

/* ---- what is inflated: its bytes, how far they are read, what they made ---- */
typedef struct In {
    const uint8_t *p;
    size_t n, at;
    Out out;
    size_t max;   /* the bytes it may make, at most */
    int bad;
    int full;     /* ... bad because it would make more */
} In;

/* ---- the work done by zlib: a stream of its own for each call (zlib keeps nothing between calls) ---- */
#define ZLIB_WINDOW_BITS_MIN 9    /* a window of 512 bytes: zlib's least */
#define ZLIB_WINDOW_BITS_MAX 15   /* ... and DEFLATE's most, 32 KB: what inflating must allow for */
#define ZLIB_HASH_UNDER_WINDOW 7  /* zlib's memLevel is its hash table's bits less 7: a table as big as the window */
#define ZLIB_CHUNK ((size_t)1 << 30)   /* bytes given to zlib at a call, at most (its counts are 32 bits) */
#define ZLIB_AT_BLOCK_END 128     /* data_type's bit: inflate stopped where a block ended */
#define INFLATED_FIRST 1024       /* room for what is inflated, to begin with - or ... */
#define INFLATED_GUESS 4          /* ... this many times its input */
#define ZLIB_LEVEL 3               /* how hard zlib looks for matches (1-9; its own default 6). A web server's: every
                                   * page is deflated as it is asked for - a 2.5 KB page took 291,000 instructions
                                   * at 6 and 235,000 at 3 (2% longer), a 62 KB JSON text 2.6 million and 0.93 (10%) */
#define SYNC_TAIL 4               /* a sync flush's last bytes, 00 00 FF FF: left off */
#define IN_PLACE_BYTES 8192       /* what is deflated, or made inflating, where the word stands: under a handler's
                                   * slice of time (a tenth of a millisecond) - more, on a worker */

/* room for so many more bytes after o's: 0 if out of memory */
static int out_room(Out *o, size_t more) {
    uint8_t *p;

    if (o->cap - o->n >= more) {
        return 1;
    }
    p = realloc(o->p, o->n + more);
    if (p == NULL) {
        return 0;
    }
    o->p = p;
    o->cap = o->n + more;
    return 1;
}
/* the window for n bytes: no bigger than they are (what zlib allocates and clears at each call is by its window -
 * 300 bytes deflated with the 32 KB one took 37 us, with this 7) */
static int window_bits(size_t n) {
    int bits = ZLIB_WINDOW_BITS_MIN;

    while (bits < ZLIB_WINDOW_BITS_MAX && ((size_t)1 << bits) < n) {
        bits++;
    }
    return bits;
}
/* in as DEFLATE onto o: its last block final - or (sync) ended as a sync flush is, its 00 00 FF FF left off
 * (permessage-deflate's form); 0 if out of memory. (n is INPUT_MAX at most: the words see to it.) */
static int deflate_to(Out *o, const uint8_t *in, size_t n, int sync) {
    z_stream z;
    int bits = window_bits(n), done = 0;

    memset(&z, 0, sizeof(z));
    if (deflateInit2(&z, ZLIB_LEVEL, Z_DEFLATED, -bits, bits - ZLIB_HASH_UNDER_WINDOW, Z_DEFAULT_STRATEGY) != Z_OK) {
        return 0;
    }
    z.next_in = (Bytef *)(uintptr_t)in;
    z.avail_in = (uInt)n;
    while (!done) {   /* (once, but for a sync flush that deflateBound's room was short for) */
        size_t room = (size_t)deflateBound(&z, (uLong)z.avail_in) + SYNC_TAIL + 1;
        int r;

        if (!out_room(o, room)) {
            deflateEnd(&z);
            return 0;
        }
        z.next_out = o->p + o->n;
        z.avail_out = (uInt)room;
        r = deflate(&z, sync ? Z_SYNC_FLUSH : Z_FINISH);
        o->n += room - z.avail_out;
        if (r != Z_OK && r != Z_STREAM_END && r != Z_BUF_ERROR) {
            deflateEnd(&z);
            return 0;
        }
        done = sync ? z.avail_out > 0 : r == Z_STREAM_END;   /* (a flush is whole when it left room over) */
    }
    deflateEnd(&z);
    if (sync) {
        o->n -= SYNC_TAIL;
    }
    return 1;
}
/* DEFLATE inflated (at most max bytes made): 1 if it was whole - its final block, or (open) its input ending at a
 * block's end (permessage-deflate's, its 00 00 FF FF put back); s->at where it ended */
static int inflate_from(In *s, int open) {
    z_stream z;
    size_t limit = s->max < SIZE_MAX ? s->max + 1 : s->max;   /* (a byte past max: more is seen, and not made) */
    int whole = 0, at_block_end = 1;   /* (before the first block: where one ends) */

    memset(&z, 0, sizeof(z));
    if (inflateInit2(&z, -ZLIB_WINDOW_BITS_MAX) != Z_OK) {
        s->bad = 1;
        return 0;
    }
    for (;;) {
        size_t fed = s->n - s->at, room;
        int r;

        if (s->out.n == s->out.cap) {
            size_t cap = s->out.cap ? s->out.cap * 2 : s->n < limit / INFLATED_GUESS ? s->n * INFLATED_GUESS : limit;

            if (cap < INFLATED_FIRST) {
                cap = INFLATED_FIRST;
            }
            if (cap > limit) {
                cap = limit;
            }
            if (cap == s->out.n) {   /* (more than max) */
                s->full = 1;
                break;
            }
            if (!out_room(&s->out, cap - s->out.n)) {   /* (no memory: said - it isn't "not DEFLATE") */
                s->out.failed = 1;
                break;
            }
        }
        room = s->out.cap - s->out.n;
        if (fed > ZLIB_CHUNK) {
            fed = ZLIB_CHUNK;
        }
        if (room > ZLIB_CHUNK) {
            room = ZLIB_CHUNK;
        }
        z.next_in = (Bytef *)(uintptr_t)(s->p + s->at);
        z.avail_in = (uInt)fed;
        z.next_out = s->out.p + s->out.n;
        z.avail_out = (uInt)room;
        r = inflate(&z, Z_NO_FLUSH);
        if (fed != z.avail_in || room != z.avail_out) {   /* (a call with nothing to do says nothing of where the
                                                           * one before stopped: zlib tells it once) */
            at_block_end = (z.data_type & ZLIB_AT_BLOCK_END) != 0;
        }
        s->at += fed - z.avail_in;
        s->out.n += room - z.avail_out;
        if (r == Z_STREAM_END) {
            whole = 1;
            break;
        }
        if (r != Z_OK && r != Z_BUF_ERROR) {   /* (not DEFLATE) */
            break;
        }
        if (s->at == s->n && z.avail_out > 0) {   /* (the input over, and all it makes made) */
            whole = open && at_block_end;
            break;
        }
    }
    inflateEnd(&z);
    if (s->out.n > s->max) {
        whole = 0;
        s->full = 1;
    }
    if (!whole) {
        s->bad = 1;
    }
    return whole;
}
/* a CRC-32 carried on over more bytes (crc: the bytes before's; 0 to begin) */
static uint32_t crc32_more(uint32_t crc, const uint8_t *p, size_t n) { return (uint32_t)crc32_z(crc, p, n); }
uint32_t forth_crc32(uint32_t crc, const uint8_t *p, size_t n) { return crc32_more(crc, p, n); }   /* (forth.c's word) */
static uint32_t crc32_of(const uint8_t *p, size_t n) { return crc32_more(0, p, n); }

/* ---- what a word makes of its bytes: nothing of a Forth's in it - done on its node, or on a worker ---- */
enum { OP_DEFLATE, OP_DEFLATE_SYNC, OP_GZIP, OP_INFLATE, OP_GUNZIP };

/* the bytes deflated onto o (raw; ended as a sync flush is; or in gzip's form): 0 if out of memory */
static int deflated(int op, const uint8_t *p, size_t n, Out *o) {
    static const uint8_t header[GZIP_HEADER] = {GZIP_ID1, GZIP_ID2, GZIP_DEFLATE, 0, 0, 0, 0, 0, 0, GZIP_OS_UNKNOWN};
    int i;

    if (op == OP_GZIP) {
        for (i = 0; i < GZIP_HEADER; i++) {
            out_byte(o, header[i]);
        }
    }
    if (!deflate_to(o, p, n, op == OP_DEFLATE_SYNC)) {
        o->failed = 1;
    }
    if (op == OP_GZIP) {
        out_le32(o, crc32_of(p, n));
        out_le32(o, (uint32_t)n);
    }
    return !o->failed;
}
/* a gzip member's header at p[*at]: *at past it (the member's blocks begin there); 0 if there is none whole */
static int gzip_header(const uint8_t *p, size_t n, size_t *at) {
    size_t i = *at;
    int flags;

    if (n - i < GZIP_HEADER + GZIP_TRAILER || p[i] != GZIP_ID1 || p[i + 1] != GZIP_ID2 || p[i + 2] != GZIP_DEFLATE) {
        return 0;
    }
    flags = p[i + 3];
    i += GZIP_HEADER;
    if (flags & GZ_FEXTRA) {
        if (n - i < 2) {
            return 0;
        }
        i += 2 + (size_t)(p[i] | p[i + 1] << 8);
    }
    if (flags & GZ_FNAME) {
        while (i < n && p[i++] != 0) {
        }
    }
    if (flags & GZ_FCOMMENT) {
        while (i < n && p[i++] != 0) {
        }
    }
    if (flags & GZ_FHCRC) {
        i += 2;
    }
    if (i > n || n - i < GZIP_TRAILER) {
        return 0;
    }
    *at = i;
    return 1;
}
/* the bytes inflated onto o, at most max made (raw, its input perhaps ending at a block's end; or gzip's form: its
 * members one after another - a file of several is their bytes together - each one's CRC and length checked): 1; 0
 * for what isn't that - bytes after gzip's last member too - or for more than max, *full then saying it was the
 * limit; -1 out of memory */
static int inflated(int op, const uint8_t *p, size_t n, size_t max, Out *o, int *full) {
    size_t at = 0;
    In s;
    int whole;

    *full = 0;
    memset(&s, 0, sizeof(s));
    do {
        size_t made = s.out.n;
        Out out = s.out;

        if (op == OP_GUNZIP && !gzip_header(p, n, &at)) {
            *o = out;
            return 0;
        }
        memset(&s, 0, sizeof(s));
        s.out = out;   /* (a member's bytes after the one before's) */
        s.p = p + at;
        s.n = op == OP_GUNZIP ? n - at - GZIP_TRAILER : n;
        s.max = max;
        whole = inflate_from(&s, op == OP_INFLATE) && !s.bad;
        *o = s.out;
        *full = s.full;
        if (s.out.failed) {
            return -1;
        }
        if (whole && op == OP_GUNZIP) {
            const uint8_t *t = p + at + s.at;   /* (the trailer, after what the blocks took) */
            uint32_t crc = t[0] | (uint32_t)t[1] << 8 | (uint32_t)t[2] << 16 | (uint32_t)t[3] << 24;
            uint32_t size = t[4] | (uint32_t)t[5] << 8 | (uint32_t)t[6] << 16 | (uint32_t)t[7] << 24;

            whole = crc == crc32_of(o->p + made, o->n - made) && size == (uint32_t)(o->n - made);
            at += s.at + GZIP_TRAILER;
        } else {
            at = n;   /* (raw: one stream. After a final block, more is passed over - permessage-deflate's sender may
                       *  end a message so, an empty block after it: RFC 7692, 7.2.3.4) */
        }
    } while (whole && at < n);
    return whole;
}
static int inflates(int op) { return op == OP_INFLATE || op == OP_GUNZIP; }
/* the work as a job, on a worker: arg which, arg2 its limit, in the bytes; out what it made, result whether it did
 * (inflating: 0 for what isn't DEFLATE, or too much) */
static void run_compress(ForthJob *j) {
    Out o = {0};
    int op = (int)j->arg, full;

    if (inflates(op)) {
        j->result = inflated(op, (const uint8_t *)j->in, j->in_n, (size_t)j->arg2, &o, &full);
    } else {
        j->result = deflated(op, (const uint8_t *)j->in, j->in_n, &o) ? 1 : -1;
    }
    if (j->result < 0) {   /* (no memory: said - of what is inflated too: it isn't "not DEFLATE") */
        j->failed = 1;
        snprintf(j->why, sizeof(j->why), "%s: out of memory", j->word);
    }
    if (j->failed || !j->result) {
        free(o.p);
        return;
    }
    j->out = (char *)o.p;
    j->out_n = o.n;
}

/* ---- the words ---- */
static const uint8_t *bytes_arg(Forth *f, size_t *n, const char *word) {   /* ( a n -- ) */
    Cell len = forth_pop(f), a = forth_pop(f);

    return (const uint8_t *)forth_string_arg(f, a, len, word, n);
}
static void push_made(Forth *f, const uint8_t *p, size_t n) {   /* ( -- s len ) a new string of the bytes */
    forth_push(f, (Cell)forth_new_string(f, p != NULL ? (const char *)p : "", n));
    forth_push(f, (Cell)n);
}
/* a word's work: where it stands if that takes no longer than a handler's slice does - or where the task can't wait
 * (the prompt, a host with no slices) - and else on a worker, the handler waiting while its node's other actors go
 * on. Deflating ( a n -- s len ); inflating ( a n max -- s len true | false ). */
static void compress_word(Forth *f, const Word *w, int op, const char *word) {
    ForthJob *j = forth_job_taken(f, word);
    int ok;

    if (j == NULL) {
        Cell max = inflates(op) ? forth_pop(f) : 0;
        size_t n, limit = max > 0 ? (size_t)max : 0;
        const uint8_t *p = bytes_arg(f, &n, word);
        Out o = {0};
        int full = 0, here;

        if (!inflates(op) && n > INPUT_MAX) {
            forth_error(f, "%s: more than %lu bytes", word, (unsigned long)INPUT_MAX);
        }
        /* (what is made inflating isn't known till it is made: up to a slice's worth is made here - most are no
         *  more - and only one that would be longer begun again on a worker) */
        here = inflates(op) ? n < IN_PLACE_BYTES : n <= IN_PLACE_BYTES;
        if (here || !forth_job_may(f, w)) {
            size_t most = here && limit > IN_PLACE_BYTES && forth_job_may(f, w) ? IN_PLACE_BYTES : limit;
            long long since = 0;

            (void)forth_work_steps(&since);
            ok = inflates(op) ? inflated(op, p, n, most, &o, &full) : deflated(op, p, n, &o) ? 1 : -1;
            forth_slice_charge(f, forth_work_steps(&since));   /* (what it took, counted against the handler's slice) */
            if (ok != 0 || !full || most == limit) {
                if (ok <= 0) {
                    free(o.p);
                    if (ok < 0) {
                        forth_error(f, "%s: out of memory", word);
                    }
                    forth_push(f, 0);
                    return;
                }
                push_made(f, o.p, o.n);
                free(o.p);
                if (inflates(op)) {
                    forth_push(f, -1);
                }
                return;
            }
            free(o.p);   /* (more than a slice's worth: all of it on a worker) */
        }
        j = forth_job_new(f, run_compress, word);
        j->in = forth_job_copy(f, j, p, n);
        j->in_n = n;
        j->arg = op;
        j->arg2 = (long long)limit;
        if ((j = forth_job_wait(f, j)) == NULL) {
            return;   /* (threaded: this primitive again as the task goes on, its bytes made) */
        }
    }
    if (j->failed) {
        char why[sizeof(j->why)];

        memcpy(why, j->why, sizeof(why));
        forth_job_free(j);
        forth_error(f, "%s", why);
    }
    ok = (int)j->result;
    if (ok) {
        push_made(f, (const uint8_t *)j->out, j->out_n);
    }
    forth_job_free(j);
    if (inflates(op)) {
        forth_push(f, ok ? -1 : 0);
    }
}
/* deflate ( a n -- s len ) the bytes as DEFLATE (raw: no header), a new string */
static void p_deflate(Forth *f, Word *w) { compress_word(f, w, OP_DEFLATE, "deflate"); }
/* deflate-sync ( a n -- s len ) as deflate, ended as a sync flush is - its last 00 00 FF FF left off: a WebSocket
 * message's (permessage-deflate) */
static void p_deflate_sync(Forth *f, Word *w) { compress_word(f, w, OP_DEFLATE_SYNC, "deflate-sync"); }
/* inflate ( a n max -- s len true | false ) DEFLATE (raw) inflated - at most max bytes made: false for more, or for
 * what isn't DEFLATE. Its input may end at a block's end, unfinished (a WebSocket message's, its 00 00 FF FF put back) */
static void p_inflate(Forth *f, Word *w) { compress_word(f, w, OP_INFLATE, "inflate"); }
/* gzip ( a n -- s len ) the bytes in gzip's form: a .gz file's, Content-Encoding: gzip's */
static void p_gzip(Forth *f, Word *w) { compress_word(f, w, OP_GZIP, "gzip"); }
/* gunzip ( a n max -- s len true | false ) gzip's form undone (at most max bytes made): false for more, for what isn't
 * gzip, or for a CRC or a length that doesn't match */
static void p_gunzip(Forth *f, Word *w) { compress_word(f, w, OP_GUNZIP, "gunzip"); }

/* crc32-more ( crc a n -- crc' ) CRC-32 (zlib's, PNG's) carried on over the bytes - checksums.crc32's */
static void p_crc32_more(Forth *f, Word *w) {
    size_t n;
    const uint8_t *p = bytes_arg(f, &n, "crc32-more");
    Cell crc = forth_pop(f);

    (void)w;
    forth_push(f, (Cell)crc32_more((uint32_t)crc, p, n));
}

void forth_compress_words(Forth *f) {
    static const ForthPrim prims[] = {
        {"deflate", p_deflate, "( a n -- s len )"},
        {"deflate-sync", p_deflate_sync, "( a n -- s len )"},
        {"inflate", p_inflate, "( a n max -- s len true | false )"},
        {"gzip", p_gzip, "( a n -- s len )"},
        {"gunzip", p_gunzip, "( a n max -- s len true | false )"},
        {"crc32-more", p_crc32_more, "( crc a n -- crc' )"},
    };
    Vocab *was = forth_current(f), *v = forth_vocab(f, "compression");

    forth_set_current(f, v);   /* scripts say USING: compression ; */
    v->state = VOCAB_LOADED;
    forth_define_prims(f, prims, sizeof(prims) / sizeof(prims[0]));
    forth_set_current(f, was);
}
