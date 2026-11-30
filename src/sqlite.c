/* The sqlite vocabulary's words of C: SQLite (third_party/sqlite, built in) asked from actors. A database open is a
 * pool of connections to its file the process shares - any node's actors use it - each lent to one request at a time
 * (or kept for one transaction: a session) and given back. Every request is a job: done on a worker thread while
 * the actor that asked waits, its node running the others - the file's reads, writes and syncs never hold a node.
 *
 * A lock held by another (SQLITE_BUSY: a writer's, or every connection lent) isn't waited for on the worker: the
 * request comes back "busy", undone, and the vocabulary's Forth waits by the clock and asks again - a worker never
 * sits on a lock while the transaction that holds it waits behind it for a worker. So no busy handler, and a request
 * that may come back busy is one that can be asked again: a statement alone (undone by SQLite), several (in a
 * transaction of their own, rolled back), a BEGIN, a COMMIT.
 *
 * The words are system's (a database is files: a host gives them with forth_system); basis/sqlite/sqlite.fs has
 * what scripts say. Docs: docs/sqlite.md. */
#include "forth_internal.h"

#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include "sqlite3.h"

#define DBS_MAX 256              /* databases open at once in the process */
#define DB_INDEX_BITS 8          /* a database's handle: its place under these bits, its generation over them */
#define DB_INDEX_MASK 0xFF
#define DB_GEN_MASK 0xFFFF
#define CONNS_MAX 128            /* connections a database may be let open, at most (sqlite-connections!) ... */
#define CONNS_DEFAULT 32         /* ... and unless it is told: past its limit a request is busy, as for a lock */
#define SESSION_SLOT_MASK 0xFF   /* a session's handle: its connection's place (and 1) under 8 bits, its generation over */
#define SESSION_GEN_BITS 8
#define SESSION_GEN_MASK 0xFFFFFF
#define RESULT_MAX ((size_t)64 << 20)   /* an answer's bytes, at most */
#define SESSION_IDLE_MS 10000    /* a transaction no request has used for so long is rolled back: its actor gone (its
                                  * write lock held meanwhile: writers wait, sqlite-busy-ms, then fail) */
#define ROWS_BREATH 64           /* rows made between one look at the clock and the next */
#define PATH_MAX_BYTES 4096
#define MS_PER_S 1000LL
#define NS_PER_MS 1000000LL

_Static_assert(DBS_MAX == DB_INDEX_MASK + 1, "a database's place fits its handle's bits");
_Static_assert(CONNS_MAX < SESSION_SLOT_MASK, "a connection's place fits a session handle's bits");

enum { CONN_NONE, CONN_OPENING, CONN_IDLE, CONN_LENT, CONN_PINNED, CONN_PINNED_LENT };
enum { OP_RUN, OP_BEGIN, OP_COMMIT, OP_ROLLBACK };
enum { RAN = 0, BUSY = 1, FAILED = -1 };
enum { V_NULL = 'n', V_INT = 'i', V_FLOAT = 'f', V_TEXT = 't', V_BLOB = 'b' };   /* a value's tag, packed */

typedef struct Conn {
    sqlite3 *db;
    int state;
    uint32_t gen;        /* a session's handle names this: one more each time it is given back unpinned */
    long long since_ms;  /* (pinned) when its last request ended */
    int abandoned;       /* (pinned) its session's task let go mid-way: rolled back as soon as it can be */
} Conn;

typedef struct Db {
    char *path;          /* (as SQLite opens it: a file's name, or a URI) */
    int closing;         /* sqlite-close: its connections closed as they come back, and it freed with the last */
    long long idle_ms;   /* a session's longest wait between requests */
    int max;             /* the connections it opens, at most (CONNS_MAX the most) */
    Conn conns[CONNS_MAX];
} Db;

static pthread_mutex_t sLock = PTHREAD_MUTEX_INITIALIZER;   /* the table, and every database's connections' states */
static Db *sDbs[DBS_MAX];
static uint16_t sGens[DBS_MAX];
static unsigned long sMemories;   /* in-memory databases named so far */

static long long now_ms(void) {
    struct timespec ts;

    clock_gettime(CLOCK_MONOTONIC, &ts);
    return (long long)ts.tv_sec * MS_PER_S + ts.tv_nsec / NS_PER_MS;
}

/* ---- bytes packed: parameters in, rows out ---- */
typedef struct Out {
    uint8_t *p;
    size_t n, cap;
    int failed;   /* out of memory, or past RESULT_MAX */
} Out;

static void put(Out *o, const void *p, size_t n) {
    if (o->failed) {
        return;
    }
    if (o->n + n > RESULT_MAX) {
        o->failed = 1;
        return;
    }
    if (o->n + n > o->cap) {
        size_t cap = o->cap ? o->cap : 1024;
        uint8_t *q;

        while (cap < o->n + n) {
            cap *= 2;
        }
        if ((q = realloc(o->p, cap)) == NULL) {
            o->failed = 1;
            return;
        }
        o->p = q;
        o->cap = cap;
    }
    memcpy(o->p + o->n, p, n);
    o->n += n;
}
static void put_tag(Out *o, int tag) {
    uint8_t t = (uint8_t)tag;

    put(o, &t, 1);
}
static void put_u64(Out *o, uint64_t x) { put(o, &x, sizeof(x)); }
static void put_text(Out *o, int tag, const void *p, size_t n) {   /* a tag, a length, the bytes */
    put_tag(o, tag);
    put_u64(o, n);
    put(o, p, n);
}

typedef struct In {   /* what is unpacked: where it is, where it ends */
    const uint8_t *p, *end;
} In;
static uint64_t get_u64(In *in) {
    uint64_t x = 0;

    if ((size_t)(in->end - in->p) >= sizeof(x)) {
        memcpy(&x, in->p, sizeof(x));
        in->p += sizeof(x);
    }
    return x;
}
static const uint8_t *get_bytes(In *in, size_t *n) {   /* a length, the bytes */
    const uint8_t *at;

    *n = (size_t)get_u64(in);
    if (*n > (size_t)(in->end - in->p)) {
        *n = (size_t)(in->end - in->p);
    }
    at = in->p;
    in->p += *n;
    return at;
}

/* ---- the table of databases, and their connections (sLock held by the callers of these) ---- */
static Db *db_of(Cell h) {   /* the open database of a handle, or NULL */
    UCell u = (UCell)h;
    unsigned at = (unsigned)(u & DB_INDEX_MASK);

    if (u >> (DB_INDEX_BITS + 16) != 0 || sDbs[at] == NULL || sDbs[at]->closing ||
        sGens[at] != (uint16_t)((u >> DB_INDEX_BITS) & DB_GEN_MASK)) {
        return NULL;
    }
    return sDbs[at];
}
static int db_unused(const Db *d) {   /* no connection left */
    int i;

    for (i = 0; i < CONNS_MAX; i++) {
        if (d->conns[i].state != CONN_NONE) {
            return 0;
        }
    }
    return 1;
}
static void db_unlist(const Db *d) {   /* its place free (its handle named nothing already: closing) */
    int i;

    for (i = 0; i < DBS_MAX; i++) {
        if (sDbs[i] == d) {
            sDbs[i] = NULL;
        }
    }
}
static void db_free(Db *d) {
    free(d->path);
    free(d);
}

/* a connection to the database's file, as the pool's are: SQLite's extended codes, its defensive mode (no SQL that
 * could corrupt the file: writable_schema ...), no busy handler (busy comes back: the file's comment) */
static sqlite3 *conn_open(const char *path, char *why, size_t why_n) {
    sqlite3 *c = NULL;
    int rc = sqlite3_open_v2(path, &c, SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE | SQLITE_OPEN_URI |
                             SQLITE_OPEN_NOMUTEX | SQLITE_OPEN_EXRESCODE, NULL);

    if (rc != SQLITE_OK) {
        snprintf(why, why_n, "sqlite: %s can't be opened: %s", path, c != NULL ? sqlite3_errmsg(c) : sqlite3_errstr(rc));
        sqlite3_close_v2(c);
        return NULL;
    }
    sqlite3_db_config(c, SQLITE_DBCONFIG_DEFENSIVE, 1, (int *)NULL);
    return c;
}

static int conns_open(const Db *d) {   /* its connections open (or opening) */
    int i, n = 0;

    for (i = 0; i < CONNS_MAX; i++) {
        n += d->conns[i].state != CONN_NONE;
    }
    return n;
}

/* the connection given back to its database: idle again - or kept for its session (pin) - or closed: the database
 * closing (and freed with its last), or more open than its limit (lowered since it was opened) */
static void give_back(Db *d, int slot, int pin) {
    sqlite3 *close_it = NULL, *extra[CONNS_MAX];
    int free_it = 0, nextra = 0, i;
    Conn *c = &d->conns[slot];

    if (pin) {   /* (its session's task let go while this request ran: no one to end it - rolled back now) */
        pthread_mutex_lock(&sLock);
        pin = !c->abandoned;
        pthread_mutex_unlock(&sLock);
        if (!pin) {
            sqlite3_exec(c->db, "ROLLBACK", NULL, NULL, NULL);
        }
    }
    pthread_mutex_lock(&sLock);
    c->abandoned = c->abandoned && pin;   /* (pinned again, it may have been let go since: reap's, then) */
    if (!d->closing && !pin && conns_open(d) > d->max) {
        close_it = c->db;
        c->db = NULL;
        c->state = CONN_NONE;
        c->gen++;
        for (i = 0; i < CONNS_MAX && conns_open(d) > d->max; i++) {   /* (and the idle ones over it with it) */
            if (d->conns[i].state == CONN_IDLE) {
                extra[nextra++] = d->conns[i].db;
                d->conns[i].db = NULL;
                d->conns[i].state = CONN_NONE;
                d->conns[i].gen++;
            }
        }
    } else if (d->closing) {
        close_it = c->db;
        c->db = NULL;
        c->state = CONN_NONE;
        c->gen++;
        free_it = db_unused(d);
        if (free_it) {
            db_unlist(d);
        }
    } else if (pin) {
        c->state = CONN_PINNED;
        c->since_ms = now_ms();
    } else {
        c->state = CONN_IDLE;
        c->gen++;   /* (a session that had it is over: its handle names it no more) */
    }
    pthread_mutex_unlock(&sLock);
    if (close_it != NULL) {
        sqlite3_close_v2(close_it);
    }
    for (i = 0; i < nextra; i++) {
        sqlite3_close_v2(extra[i]);
    }
    if (free_it) {
        db_free(d);
    }
}

/* sessions no request has used for the database's idle time, rolled back and given back: the actor whose
 * transaction it was is gone (killed between its requests) - its write lock would be held for good */
static void reap(Cell h) {
    for (;;) {
        Db *d;
        int slot = -1, i;
        long long now = now_ms();

        pthread_mutex_lock(&sLock);
        if ((d = db_of(h)) != NULL) {
            for (i = 0; i < CONNS_MAX; i++) {
                Conn *c = &d->conns[i];

                if (c->state == CONN_PINNED && (c->abandoned || now - c->since_ms >= d->idle_ms)) {
                    c->state = CONN_LENT;
                    c->gen++;   /* (the session's handle names it no more: its next request is told) */
                    slot = i;
                    break;
                }
            }
        }
        pthread_mutex_unlock(&sLock);
        if (slot < 0) {
            return;
        }
        sqlite3_exec(d->conns[slot].db, "ROLLBACK", NULL, NULL, NULL);
        give_back(d, slot, 0);
    }
}

/* a connection lent for a request: the session's, or one idle - or one opened, under the database's limit. RAN (d, slot set),
 * BUSY (all lent), or FAILED (why said) */
static int take(Cell h, Cell session, Db **dp, int *slotp, char *why, size_t why_n) {
    Db *d;
    int i, free_it;
    sqlite3 *c;

    if (session == 0) {
        reap(h);
    }
    pthread_mutex_lock(&sLock);
    if ((d = db_of(h)) == NULL) {
        pthread_mutex_unlock(&sLock);
        snprintf(why, why_n, "sqlite: the database is closed");
        return FAILED;
    }
    *dp = d;
    if (session != 0) {
        UCell s = (UCell)session;
        int at = (int)(s & SESSION_SLOT_MASK) - 1;

        if (at < 0 || at >= CONNS_MAX || d->conns[at].state != CONN_PINNED ||
            (d->conns[at].gen & SESSION_GEN_MASK) != (uint32_t)((s >> SESSION_GEN_BITS) & SESSION_GEN_MASK)) {
            pthread_mutex_unlock(&sLock);
            snprintf(why, why_n, "sqlite: the transaction is over (rolled back: idle too long, or ended already)");
            return FAILED;
        }
        d->conns[at].state = CONN_PINNED_LENT;
        pthread_mutex_unlock(&sLock);
        *slotp = at;
        return RAN;
    }
    for (i = 0; i < CONNS_MAX; i++) {
        if (d->conns[i].state == CONN_IDLE) {
            d->conns[i].state = CONN_LENT;
            pthread_mutex_unlock(&sLock);
            *slotp = i;
            return RAN;
        }
    }
    for (i = 0; i < CONNS_MAX && d->conns[i].state != CONN_NONE; i++) {
    }
    if (i == CONNS_MAX || conns_open(d) >= d->max) {
        pthread_mutex_unlock(&sLock);
        return BUSY;
    }
    d->conns[i].state = CONN_OPENING;   /* (its place kept - and the database with it - while it opens) */
    pthread_mutex_unlock(&sLock);
    c = conn_open(d->path, why, why_n);
    pthread_mutex_lock(&sLock);
    d->conns[i].db = c;
    d->conns[i].state = c != NULL ? CONN_LENT : CONN_NONE;
    free_it = c == NULL && d->closing && db_unused(d);   /* (closed meanwhile, and this its last: freed) */
    if (free_it) {
        db_unlist(d);
    }
    pthread_mutex_unlock(&sLock);
    if (free_it) {
        db_free(d);
    }
    if (c == NULL) {
        return FAILED;
    }
    *slotp = i;
    return RAN;
}

/* a session's rollback, no task waiting for it: ctx its database, arg its connection's place (taken already) */
static void run_rollback(ForthJob *j) {
    Db *d = (Db *)(uintptr_t)j->ctx;
    int slot = (int)j->arg;

    sqlite3_exec(d->conns[slot].db, "ROLLBACK", NULL, NULL, NULL);
    give_back(d, slot, 0);
}
/* (forth_task_on_end's) the task whose transaction this is let go before it ended it - its actor killed: rolled back
 * now, on a worker - its write lock let go at once, not after the idle time - or, a request of its running, as that
 * ends. Nothing here raises an error: the task is being let go. */
static void session_abandoned(Forth *f, Cell h, Cell session) {
    UCell s = (UCell)session;
    int at = (int)(s & SESSION_SLOT_MASK) - 1, taken = 0;
    Db *d;

    pthread_mutex_lock(&sLock);
    d = db_of(h);   /* (closing: its close rolls it back) */
    if (d != NULL && at >= 0 && at < CONNS_MAX &&
        (d->conns[at].gen & SESSION_GEN_MASK) == (uint32_t)((s >> SESSION_GEN_BITS) & SESSION_GEN_MASK)) {
        Conn *c = &d->conns[at];

        if (c->state == CONN_PINNED) {
            c->state = CONN_LENT;
            c->gen++;
            taken = 1;
        } else if (c->state == CONN_PINNED_LENT) {
            c->abandoned = 1;
        }
    }
    pthread_mutex_unlock(&sLock);
    if (taken && !forth_job_detached(f, run_rollback, d, at)) {   /* (no memory for the job: the next request's) */
        pthread_mutex_lock(&sLock);
        d->conns[at].state = CONN_PINNED;
        d->conns[at].abandoned = 1;
        pthread_mutex_unlock(&sLock);
    }
}

/* ---- statements run ---- */
static int busy_code(int rc) { return (rc & 0xFF) == SQLITE_BUSY; }
static int failed_with(sqlite3 *c, char *why, size_t why_n) {
    snprintf(why, why_n, "sqlite: %s", sqlite3_errmsg(c));
    return FAILED;
}
static int more_follows(const char *at, const char *end) {   /* text past a statement that isn't blank */
    for (; at < end; at++) {
        if (*at != ' ' && *at != '\t' && *at != '\n' && *at != '\r' && *at != ';') {
            return 1;
        }
    }
    return 0;
}
/* the parameters packed (a name, a value: each a tag and its bytes) bound to the statement's by name */
static int bind_params(sqlite3_stmt *st, const uint8_t *params, size_t pn, char *why, size_t why_n) {
    int i, count = sqlite3_bind_parameter_count(st);

    for (i = 1; i <= count; i++) {
        const char *name = sqlite3_bind_parameter_name(st, i);
        size_t want = name != NULL ? strlen(name) - 1 : 0;
        In in = {params, params + pn};
        int rc = SQLITE_OK, found = 0;

        if (name == NULL) {
            snprintf(why, why_n, "sqlite: a parameter has a name (:name, @name or $name) - ? has none");
            return FAILED;
        }
        while (in.p < in.end && !found) {
            size_t kn, vn = 0;
            const uint8_t *k = get_bytes(&in, &kn);
            int tag = in.p < in.end ? *in.p++ : V_NULL;
            uint64_t x = 0;
            const uint8_t *v = NULL;
            double d;

            if (tag == V_TEXT || tag == V_BLOB) {
                v = get_bytes(&in, &vn);
            } else if (tag != V_NULL) {
                x = get_u64(&in);
            }
            if (kn != want || memcmp(k, name + 1, kn) != 0) {
                continue;
            }
            found = 1;
            switch (tag) {
            case V_INT: rc = sqlite3_bind_int64(st, i, (sqlite3_int64)x); break;
            case V_FLOAT: memcpy(&d, &x, sizeof(d)); rc = sqlite3_bind_double(st, i, d); break;
            case V_TEXT: rc = sqlite3_bind_text64(st, i, (const char *)v, vn, SQLITE_STATIC, SQLITE_UTF8); break;
            case V_BLOB: rc = sqlite3_bind_blob64(st, i, v, vn, SQLITE_STATIC); break;
            default: rc = sqlite3_bind_null(st, i); break;
            }
        }
        if (!found) {
            snprintf(why, why_n, "sqlite: no value given for the parameter %s", name);
            return FAILED;
        }
        if (rc != SQLITE_OK) {
            return failed_with(sqlite3_db_handle(st), why, why_n);
        }
    }
    return RAN;
}
static void put_row(Out *o, sqlite3_stmt *st, int cols) {
    int i;

    for (i = 0; i < cols; i++) {
        double d;

        switch (sqlite3_column_type(st, i)) {
        case SQLITE_INTEGER: put_tag(o, V_INT); put_u64(o, (uint64_t)sqlite3_column_int64(st, i)); break;
        case SQLITE_FLOAT: d = sqlite3_column_double(st, i); put_tag(o, V_FLOAT); put(o, &d, sizeof(d)); break;
        case SQLITE_TEXT: {
            const unsigned char *p = sqlite3_column_text(st, i);

            put_text(o, V_TEXT, p, (size_t)sqlite3_column_bytes(st, i));
            break;
        }
        case SQLITE_BLOB: {
            const void *p = sqlite3_column_blob(st, i);

            put_text(o, V_BLOB, p, (size_t)sqlite3_column_bytes(st, i));
            break;
        }
        default: put_tag(o, V_NULL); break;
        }
    }
}
static void put_names(Out *o, sqlite3_stmt *st, int cols) {   /* a result's start: its columns' names */
    int i;

    o->n = 0;
    put_u64(o, (uint64_t)cols);
    for (i = 0; i < cols; i++) {
        const char *name = sqlite3_column_name(st, i);

        put_text(o, V_TEXT, name != NULL ? name : "", name != NULL ? strlen(name) : 0);
    }
}
static int exec_plain(sqlite3 *c, const char *sql) { return sqlite3_exec(c, sql, NULL, NULL, NULL); }

/* the statements of the text, one after another: the rows of the last that has columns (o), the rows changed by the
 * last that writes (-1: none wrote). own_tx: several are run in a transaction of their own - all or none, so a busy
 * one leaves nothing done. RAN, BUSY (nothing done: ask again), or FAILED. */
static int run_sql(sqlite3 *c, const char *sql, size_t n, const uint8_t *params, size_t pn, int own_tx, Out *o,
                   long long *changes, char *why, size_t why_n) {
    const char *at = sql, *end = sql + n;
    int wrapped = 0, result = RAN, have_set = 0, ran = 0;   /* (ran: a statement of the text's has been run) */

    *changes = -1;
    while (at < end && result == RAN) {
        sqlite3_stmt *st = NULL;
        const char *next = end;
        int rc = sqlite3_prepare_v3(c, at, (int)(end - at), 0, &st, &next), cols;
        sqlite3_int64 before;

        if (rc != SQLITE_OK) {
            /* (busy before any ran, or in its own transaction - rolled back: nothing done. A session's, after one
             *  ran: an error - asked again, that one would run twice) */
            result = busy_code(rc) && (own_tx || !ran) ? BUSY : failed_with(c, why, why_n);
            break;
        }
        if (st == NULL) {   /* (blanks, a comment) */
            at = next;
            continue;
        }
        if (own_tx && !wrapped && sqlite3_get_autocommit(c) && more_follows(next, end)) {
            if ((rc = exec_plain(c, "BEGIN IMMEDIATE")) != SQLITE_OK) {
                result = busy_code(rc) ? BUSY : failed_with(c, why, why_n);
                sqlite3_finalize(st);
                break;
            }
            wrapped = 1;
        }
        if ((result = bind_params(st, params, pn, why, why_n)) != RAN) {
            sqlite3_finalize(st);
            break;
        }
        if ((cols = sqlite3_column_count(st)) > 0) {
            put_names(o, st, cols);
            have_set = 1;
        }
        before = sqlite3_total_changes64(c);
        ran = 1;
        while ((rc = sqlite3_step(st)) == SQLITE_ROW) {
            put_row(o, st, cols);
            if (o->failed) {
                break;
            }
        }
        if (o->failed) {
            snprintf(why, why_n, "sqlite: an answer of more than %zu MB, or no memory for it", RESULT_MAX >> 20);
            result = FAILED;
        } else if (rc != SQLITE_DONE) {
            /* (busy, alone or in its own transaction: undone - asked again. In a session's, its transaction would
             *  be left half done: an error - SQLite's own advice) */
            result = busy_code(rc) && (own_tx || sqlite3_get_autocommit(c)) ? BUSY : failed_with(c, why, why_n);
        } else if (!sqlite3_stmt_readonly(st)) {
            *changes = sqlite3_total_changes64(c) != before ? (long long)sqlite3_changes64(c) : 0;
        }
        sqlite3_finalize(st);
        at = next;
    }
    if (wrapped) {
        int rc = result == RAN ? exec_plain(c, "COMMIT") : SQLITE_OK;

        if (result != RAN || rc != SQLITE_OK) {
            if (result == RAN) {
                result = busy_code(rc) ? BUSY : failed_with(c, why, why_n);
            }
            exec_plain(c, "ROLLBACK");
        }
    }
    if (result == RAN && !have_set) {
        o->n = 0;
        put_u64(o, 0);
    }
    return result;
}

/* ---- the jobs: on a worker ---- */
typedef struct Req {   /* at the start of a job's data; the parameters packed after it */
    int op;
    Cell db, session;
} Req;

static void job_fail(ForthJob *j, const char *why) {
    j->failed = 1;
    snprintf(j->why, sizeof(j->why), "%s", why);
}
/* a request: the text's statements run (OP_RUN), or a session begun, committed, rolled back. arg: RAN or BUSY; result:
 * the rows changed (OP_BEGIN: the session's handle); out: the rows packed */
static void run_request(ForthJob *j) {
    Req req;
    const uint8_t *params = (const uint8_t *)j->data + sizeof(Req);
    size_t pn = j->data_n - sizeof(Req);
    Db *d = NULL;
    int slot = -1, r;
    char why[sizeof(j->why)];
    Out o = {0};
    long long changes = -1;
    sqlite3 *c;

    memcpy(&req, j->data, sizeof(req));
    why[0] = 0;
    r = take(req.db, req.session, &d, &slot, why, sizeof(why));
    if (r != RAN) {
        j->arg = r;
        if (r == FAILED) {
            job_fail(j, why);
        }
        return;
    }
    c = d->conns[slot].db;
    switch (req.op) {
    case OP_BEGIN:
        r = exec_plain(c, "BEGIN IMMEDIATE");
        r = r == SQLITE_OK ? RAN : busy_code(r) ? BUSY : failed_with(c, why, sizeof(why));
        changes = (long long)(slot + 1) | (long long)(d->conns[slot].gen & SESSION_GEN_MASK) << SESSION_GEN_BITS;
        give_back(d, slot, r == RAN);
        break;
    case OP_COMMIT:
        r = exec_plain(c, "COMMIT");
        r = r == SQLITE_OK ? RAN : busy_code(r) ? BUSY : failed_with(c, why, sizeof(why));
        if (r == FAILED && !sqlite3_get_autocommit(c)) {
            exec_plain(c, "ROLLBACK");
        }
        give_back(d, slot, r == BUSY);   /* (busy: the transaction still open, its own - asked again) */
        break;
    case OP_ROLLBACK:
        if (!sqlite3_get_autocommit(c)) {
            exec_plain(c, "ROLLBACK");
        }
        r = RAN;
        give_back(d, slot, 0);
        break;
    default:
        r = run_sql(c, j->in, j->in_n, params, pn, req.session == 0, &o, &changes, why, sizeof(why));
        if (req.session == 0 && !sqlite3_get_autocommit(c)) {   /* (a BEGIN of the text's own: never lent on open) */
            exec_plain(c, "ROLLBACK");
        }
        give_back(d, slot, req.session != 0);
        break;
    }
    j->arg = r == BUSY ? BUSY : RAN;
    j->result = changes;
    if (r == FAILED) {
        free(o.p);
        job_fail(j, why);
        return;
    }
    j->out = (char *)o.p;
    j->out_n = o.n;
}

/* a database opened: its first connection (the file read - not a database: said now), WAL for a file's (readers
 * and a writer at once; a file's lasting setting) - in: its name as SQLite opens it; result: its handle */
static void run_open(ForthJob *j) {
    char why[sizeof(j->why)];
    sqlite3 *c = conn_open(j->in, why, sizeof(why));
    Db *d;
    int at;

    if (c == NULL) {
        job_fail(j, why);
        return;
    }
    if (exec_plain(c, "SELECT count(*) FROM sqlite_schema") != SQLITE_OK) {
        failed_with(c, why, sizeof(why));
        sqlite3_close_v2(c);
        job_fail(j, why);
        return;
    }
    if (!j->arg) {   /* (memory's: no WAL there) */
        exec_plain(c, "PRAGMA journal_mode=WAL");   /* (a file only read: left as it is) */
    }
    if ((d = calloc(1, sizeof(Db))) == NULL || (d->path = strdup(j->in)) == NULL) {
        free(d);
        sqlite3_close_v2(c);
        job_fail(j, "sqlite-open: out of memory");
        return;
    }
    d->idle_ms = SESSION_IDLE_MS;
    d->max = CONNS_DEFAULT;
    d->conns[0].db = c;
    d->conns[0].state = CONN_IDLE;
    pthread_mutex_lock(&sLock);
    for (at = 0; at < DBS_MAX && sDbs[at] != NULL; at++) {
    }
    if (at < DBS_MAX) {
        sDbs[at] = d;
        if (++sGens[at] == 0) {
            sGens[at] = 1;   /* (a handle is never 0) */
        }
        j->result = (long long)at | (long long)sGens[at] << DB_INDEX_BITS;
    }
    pthread_mutex_unlock(&sLock);
    if (at == DBS_MAX) {
        db_free(d);
        sqlite3_close_v2(c);
        job_fail(j, "sqlite-open: 256 databases open already");
    }
}

/* a database closed: its handle names nothing from now; its idle connections closed (a session's too: rolled back as
 * it closes), those lent as they come back - the database freed with its last. arg: its handle */
static void run_close(ForthJob *j) {
    sqlite3 *close_them[CONNS_MAX];
    int n = 0, i, free_it;
    Db *d;

    pthread_mutex_lock(&sLock);
    if ((d = db_of(j->arg)) == NULL) {
        pthread_mutex_unlock(&sLock);
        return;
    }
    d->closing = 1;
    for (i = 0; i < CONNS_MAX; i++) {
        Conn *c = &d->conns[i];

        if (c->state == CONN_IDLE || c->state == CONN_PINNED) {
            close_them[n++] = c->db;
            c->db = NULL;
            c->state = CONN_NONE;
            c->gen++;
        }
    }
    free_it = db_unused(d);
    if (free_it) {
        db_unlist(d);
    }
    pthread_mutex_unlock(&sLock);
    for (i = 0; i < n; i++) {
        sqlite3_close_v2(close_them[i]);
    }
    if (free_it) {
        db_free(d);
    }
}

/* the job run: on a worker where the task may wait, else here and now - unless it is done already (fresh 0: taken
 * as the primitive runs again). Its error thrown; done: the job (freed by the caller) - or NULL, threaded: the
 * primitive runs again later */
static ForthJob *job_done(Forth *f, const Word *w, ForthJob *j, int fresh) {
    if (!fresh) {
    } else if (forth_job_may(f, w)) {
        if ((j = forth_job_wait(f, j)) == NULL) {
            return NULL;
        }
    } else {
        j->run(j);
    }
    if (j->failed) {
        char why[sizeof(j->why)];

        memcpy(why, j->why, sizeof(why));
        forth_job_free(j);
        forth_error(f, "%s", why);
    }
    return j;
}

/* ---- the words ---- */

/* (sqlite-open) ( path n -- handle ) a database opened - a file's name (made if it isn't there), a URI
 * (file:data.db?mode=ro), or ":memory:" (or "") for one in memory, the pool's connections all its */
static void p_sqlite_open(Forth *f, Word *w) {
    static const char word[] = "sqlite-open";
    ForthJob *j = forth_job_taken(f, word);
    int fresh = j == NULL;

    if (j == NULL) {
        Cell len = forth_pop(f), a = forth_pop(f);
        size_t n;
        const char *path = forth_string_arg(f, a, len, word, &n);
        char name[PATH_MAX_BYTES];
        int memory = n == 0 || (n == strlen(":memory:") && memcmp(path, ":memory:", n) == 0);

        if (n >= sizeof(name) || memchr(path, 0, n) != NULL) {
            forth_error(f, "%s: a name of 0 to %d bytes, no NUL in it", word, PATH_MAX_BYTES - 1);
        }
        memcpy(name, path, n);
        name[n] = 0;
        if (!memory && strncmp(name, "file:", strlen("file:")) == 0 &&
            (strstr(name, ":memory:") != NULL || strstr(name, "mode=memory") != NULL)) {
            /* (each connection of the pool would have a database of its own: no shared cache in this build) */
            forth_error(f, "%s: an in-memory URI is each connection's own database - say :memory:", word);
        }
        if (memory) {   /* (memdb's: one database by its name, shared by every connection to it, while one is open) */
            pthread_mutex_lock(&sLock);
            snprintf(name, sizeof(name), "file:/clankforth-memory-%lu?vfs=memdb", ++sMemories);
            pthread_mutex_unlock(&sLock);
        }
        j = forth_job_new(f, run_open, word);
        j->in = forth_job_copy(f, j, name, strlen(name));
        j->in_n = strlen(name);
        j->arg = memory;
    }
    if ((j = job_done(f, w, j, fresh)) == NULL) {
        return;
    }
    forth_push(f, (Cell)j->result);
    forth_job_free(j);
}

/* (sqlite-close) ( handle -- ) */
static void p_sqlite_close(Forth *f, Word *w) {
    static const char word[] = "sqlite-close";
    ForthJob *j = forth_job_taken(f, word);
    int fresh = j == NULL;

    if (j == NULL) {
        j = forth_job_new(f, run_close, word);
        j->arg = forth_pop(f);
    }
    if ((j = job_done(f, w, j, fresh)) != NULL) {
        forth_job_free(j);
    }
}

/* (sqlite-max!) ( n handle -- ) the connections the database opens, at most: 1 to CONNS_MAX. Lowered, those over it
 * are closed as they come back */
static void p_sqlite_max(Forth *f, Word *w) {
    Cell h = forth_pop(f), n = forth_pop(f);
    Db *d;

    (void)w;
    if (n < 1 || n > CONNS_MAX) {
        forth_error(f, "sqlite-connections!: %ld connections - 1 to %d", (long)n, CONNS_MAX);
    }
    pthread_mutex_lock(&sLock);
    if ((d = db_of(h)) != NULL) {
        d->max = (int)n;
    }
    pthread_mutex_unlock(&sLock);
    if (d == NULL) {
        forth_error(f, "sqlite-connections!: the database is closed");
    }
}

/* (sqlite-open-count) ( handle -- n ) its connections open now (how many a test sees) */
static void p_sqlite_open_count(Forth *f, Word *w) {
    Cell h = forth_pop(f);
    Db *d;
    int n = 0;

    (void)w;
    pthread_mutex_lock(&sLock);
    if ((d = db_of(h)) != NULL) {
        n = conns_open(d);
    }
    pthread_mutex_unlock(&sLock);
    forth_push(f, n);
}

/* (sqlite-idle!) ( ms handle -- ) how long a session may wait between its requests before it is rolled back */
static void p_sqlite_idle(Forth *f, Word *w) {
    Cell h = forth_pop(f), ms = forth_pop(f);
    Db *d;

    (void)w;
    pthread_mutex_lock(&sLock);
    if ((d = db_of(h)) != NULL) {
        d->idle_ms = ms;
    }
    pthread_mutex_unlock(&sLock);
    if (d == NULL) {
        forth_error(f, "sqlite-session-idle-ms!: the database is closed");
    }
}

/* what a parameter's value is packed as: a whole number, a float (json-float), text, bytes, json's literals */
typedef struct Json {
    Cell null, yes, no, float_class;
    Word *make_float;
} Json;

static void pack_value(Forth *f, Out *o, const Json *js, Cell v, const char *name, size_t nn) {
    const char *p;
    size_t n;
    Cell slot;

    if (v == js->null) {
        put_tag(o, V_NULL);
    } else if (v == js->yes || v == js->no) {
        put_tag(o, V_INT);
        put_u64(o, v == js->yes);
    } else if (forth_is_bytes(f, v)) {
        p = forth_object_bytes(f, v, &n);
        put_text(o, V_BLOB, p, n);
    } else if ((p = forth_object_bytes(f, v, &n)) != NULL) {
        put_text(o, V_TEXT, p, n);
    } else if (forth_tuple_slot1(f, v, js->float_class, &slot)) {
        put_tag(o, V_FLOAT);
        put_u64(o, (uint64_t)slot);
    } else if (FORTH_IS_REF(v)) {
        free(o->p);
        forth_error(f, "sqlite: the parameter %.*s: a whole number, a float, text, bytes, true, false or null - not "
                    "a list, a map or another object", (int)nn, name);
    } else {
        put_tag(o, V_INT);
        put_u64(o, (uint64_t)v);
    }
}
/* the request and its parameters (a map of names - without : @ $ - to values; 0 none), packed */
static void pack_request(Forth *f, Out *o, const Json *js, int op, Cell db, Cell session, Cell params) {
    Req req;
    Cell i = 0, key, value;
    const char *name;
    size_t nn;

    if (params != 0 && !forth_is_map(f, params)) {   /* (before anything is packed: no block left by the error) */
        forth_error(f, "sqlite: the parameters are a map of names to values, or 0");
    }
    memset(&req, 0, sizeof(req));
    req.op = op;
    req.db = db;
    req.session = session;
    put(o, &req, sizeof(req));
    while (params != 0 && forth_map_next(f, params, &i, &name, &nn, &key, &value)) {
        if (name == NULL) {
            free(o->p);
            forth_error(f, "sqlite: a parameter's name is text, not %ld", (long)key);
        }
        put_u64(o, nn);   /* (its name: a length, the bytes) */
        put(o, name, nn);
        pack_value(f, o, js, value, name, nn);
    }
    if (o->failed) {
        free(o->p);
        forth_error(f, "sqlite: no memory for the parameters");
    }
}

/* the rows packed, as a list of maps (each column's name to its value), made a few rows at a time - giving way
 * between, a long answer not holding the node (what is made so far the task's own: nothing half made left) */
static Cell unpack_rows(Forth *f, const Json *js, Cell packed) {
    size_t total, cols, k;
    const uint8_t *p = forth_bytes_of(f, packed, &total, "sqlite");
    In in = {p, p + total};
    Cell rows = forth_new_list(f);
    In names;
    long long since;
    long made = 0;

    (void)forth_work_steps(&since);
    cols = (size_t)get_u64(&in);
    names = in;
    for (k = 0; k < cols; k++) {
        size_t n;

        in.p++;   /* (its tag) */
        (void)get_bytes(&in, &n);
    }
    while (in.p < in.end) {
        Cell row = forth_new_map(f);
        In name = names;

        for (k = 0; k < cols && in.p < in.end; k++) {
            size_t nn, vn;
            const uint8_t *np, *vp;
            int tag;
            uint64_t x;
            double d;
            Cell v;

            name.p++;
            np = get_bytes(&name, &nn);
            tag = *in.p++;
            switch (tag) {
            case V_INT:
                x = get_u64(&in);
                if (FORTH_IS_REF((Cell)x)) {   /* (no number may pass for an object's reference: as a float, as
                                                * JSON's reading has it) */
                    FPUSH((Float)(int64_t)x);
                    js->make_float->code(f, js->make_float);
                    v = POP();
                } else {
                    v = (Cell)x;
                }
                break;
            case V_FLOAT:
                x = get_u64(&in);
                memcpy(&d, &x, sizeof(d));
                FPUSH((Float)d);
                js->make_float->code(f, js->make_float);
                v = POP();
                break;
            case V_TEXT: vp = get_bytes(&in, &vn); v = forth_new_string(f, (const char *)vp, vn); break;
            case V_BLOB: vp = get_bytes(&in, &vn); v = forth_new_bytes(f, vp, vn); break;
            default: v = js->null; break;
            }
            forth_map_put_text(f, row, (const char *)np, nn, v);
        }
        forth_list_push(f, rows, row);
        if (++made % ROWS_BREATH == 0 && forth_give_way(f, forth_work_steps(&since))) {
            (void)forth_work_steps(&since);   /* (others have had turns: their time isn't this one's) */
        }
    }
    forth_slice_charge(f, forth_work_steps(&since));
    return rows;
}

/* (sqlite-run) ( sql n params handle session op null true false float-class float-xt -- rows changes busy? ) a
 * request - the text's statements, or a session's begin (changes: its handle), commit, rollback. busy?: it was
 * undone (a lock another holds, every connection lent): ask again after a while - rows and changes 0 */
static void p_sqlite_run(Forth *f, Word *w) {
    static const char word[] = "sqlite";
    ForthJob *j = forth_job_taken(f, word);
    int fresh = j == NULL;
    Json js;
    Cell rows, packed;

    js.make_float = forth_xt_arg(f, forth_pop(f), word);
    js.float_class = forth_pop(f);
    js.no = forth_pop(f);
    js.yes = forth_pop(f);
    js.null = forth_pop(f);
    if (j == NULL) {
        Cell op = forth_pop(f), session = forth_pop(f), db = forth_pop(f), params = forth_pop(f);
        Cell len = forth_pop(f), a = forth_pop(f);
        size_t n;
        const char *sql = forth_string_arg(f, a, len, word, &n);
        Out o = {0};

        if (op < OP_RUN || op > OP_ROLLBACK) {
            forth_error(f, "(sqlite-run): no request %ld", (long)op);
        }
        if (n > INT_MAX) {
            forth_error(f, "sqlite: a text of more than 2 GB");
        }
        pack_request(f, &o, &js, (int)op, db, session, params);
        if (op == OP_COMMIT || op == OP_ROLLBACK) {   /* (ending it itself: no longer the task's end's to) */
            forth_task_end_drop(f, session_abandoned, db, session);
        }
        j = forth_job_new(f, run_request, word);
        j->data = (char *)o.p;
        j->data_n = o.n;
        j->in = forth_job_copy(f, j, sql, n);
        j->in_n = n;
    }   /* (else run again: the json words given again - put back below - the rest taken the first time) */
    if ((j = job_done(f, w, j, fresh)) == NULL) {
        /* (threaded: run again as the task goes on - the json words it takes put back for it) */
        forth_push(f, js.null);
        forth_push(f, js.yes);
        forth_push(f, js.no);
        forth_push(f, js.float_class);
        forth_push(f, (Cell)js.make_float);
        return;
    }
    {
        Req req;

        memcpy(&req, j->data, sizeof(req));
        if (req.op == OP_BEGIN && j->arg != BUSY) {   /* (begun: rolled back should the task be let go mid-way) */
            (void)forth_task_on_end(f, session_abandoned, req.db, (Cell)j->result);
        } else if (req.op == OP_COMMIT && j->arg == BUSY) {   /* (still open: asked again) */
            (void)forth_task_on_end(f, session_abandoned, req.db, req.session);
        }
    }
    if (j->arg == BUSY) {
        forth_job_free(j);
        forth_push(f, 0);
        forth_push(f, 0);
        forth_push(f, -1);
        return;
    }
    /* (the rows copied out of the job, into an object of the task's: made into maps giving way as they go, a task
     *  killed meanwhile leaves no job's block behind) */
    packed = forth_new_bytes(f, j->out != NULL ? j->out : "", j->out_n);
    forth_push(f, (Cell)j->result);
    forth_job_free(j);
    rows = unpack_rows(f, &js, packed);
    forth_object_dispose(f, packed);
    {
        Cell changes = forth_pop(f);

        forth_push(f, rows);
        forth_push(f, changes);
        forth_push(f, 0);
    }
}

/* sqlite-version ( -- s len ) the SQLite built in: "3.54.1" */
static void p_sqlite_version(Forth *f, Word *w) {
    const char *v = sqlite3_libversion();

    (void)w;
    forth_push(f, forth_new_string(f, v, strlen(v)));
    forth_push(f, (Cell)strlen(v));
}

void forth_sqlite_words(Forth *f) {
    static const ForthPrim prims[] = {
        {"(sqlite-open)", p_sqlite_open, "( path n -- handle )"},
        {"(sqlite-close)", p_sqlite_close, "( handle -- )"},
        {"(sqlite-idle!)", p_sqlite_idle, "( ms handle -- )"},
        {"(sqlite-max!)", p_sqlite_max, "( n handle -- )"},
        {"(sqlite-open-count)", p_sqlite_open_count, "( handle -- n )"},
        {"(sqlite-run)", p_sqlite_run,
         "( sql n params handle session op null true false float-class float-xt -- rows changes busy? )"},
        {"sqlite-version", p_sqlite_version, "( -- s len )"},
    };

    forth_define_prims(f, prims, sizeof(prims) / sizeof(prims[0]));
}
