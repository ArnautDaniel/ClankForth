/* The c vocabulary: a C library's functions as words.
 *
 *   LIBRARY: sqlite libsqlite3.so.0
 *   sqlite FUNCTION: sqlite3_libversion ( -- cell )
 *   sqlite FUNCTION: sqlite3_open ( path db* -- int )
 *
 * A library is opened as the system's loader opens one (dlopen, LoadLibrary) and known by a small number; a function
 * is looked up in it once, as its word is defined, and called with what its stack comment counts - whole numbers
 * and addresses (cells), and doubles from the float stack after an `F:` (`S:` back to cells), eight at most - giving
 * back what the comment's last item says: `int` or `uint` (32 bits), `cell` (64: a long, a size, an address),
 * `double` (onto the float stack), or nothing. No structure passed whole, no C `float` (32 bits), no function taking
 * a count of arguments that varies (printf), none calling back.
 *
 * This is the one vocabulary where a mistake is not an error but a crash: a comment that doesn't say what the C
 * function takes, an address it writes past. A host gives it (forth_c) only to scripts it trusts with its process -
 * docs/c.md. */
#include "forth_internal.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#if defined(_WIN32)
#include <windows.h>
#else
#include <dlfcn.h>
#endif

#define FOREIGN_ARGS_MAX 8        /* a function's arguments, at most: each a cell or a double */
#define FOREIGN_PATH_BYTES 1024   /* a library's path, a function's name, at most (its 0 too) */
#define FOREIGN_WHY_BYTES 256     /* why the loader couldn't, as it says */
#define LIBRARIES_FIRST 8

enum { RESULT_NONE, RESULT_CELL, RESULT_INT, RESULT_UINT, RESULT_DOUBLE };   /* what a function gives back */
enum { BODY_FUNCTION, BODY_ARGS, BODY_RESULT, BODY_FLOATS, BODY_CELLS };     /* a function word's body */
/* (a slow function's job carries its call in j->arg: the count, which arguments are doubles, the result's kind) */
#define JOB_COUNT(arg) ((int)((arg) & 0xFF))
#define JOB_FLOATS(arg) ((unsigned)(((arg) >> 8) & 0xFF))
#define JOB_RESULT(arg) ((int)(((arg) >> 16) & 0xFF))
static const char slow_job[] = "SLOW-FUNCTION:";               /* (its job's name: found again as its word goes on) */

/* the libraries a Forth has opened: each known to the scripts by its place here, from 1 (a number that is no
 * library's is an error, not an address handed to the loader) */
struct ForthForeign {
    void **libraries;
    int n, cap;
};

/* clang's -fsanitize=function reads a type signature before what an indirect call goes to: a C function called
 * with cells where it takes ints has another */
#if defined(__clang__)
#define NOT_TYPE_CHECKED __attribute__((no_sanitize("function")))
#else
#define NOT_TYPE_CHECKED
#endif

/* ---- the loader ---- */

#if defined(_WIN32)
static void *library_open(const char *path, char *why, size_t n) {
    void *lib = path[0] != '\0' ? (void *)LoadLibraryA(path) : (void *)GetModuleHandleA(NULL);

    if (lib == NULL) {
        snprintf(why, n, "the system's error %lu", (unsigned long)GetLastError());
    }
    return lib;
}
static void *library_symbol(void *lib, const char *name) {
    FARPROC p = GetProcAddress((HMODULE)lib, name);
    void *at;

    memcpy(&at, &p, sizeof(at));   /* (a function's address as data: not a cast C has) */
    return at;
}
#else
/* ("": the program itself, and what it has loaded) */
static void *library_open(const char *path, char *why, size_t n) {
    void *lib = dlopen(path[0] != '\0' ? path : NULL, RTLD_NOW | RTLD_LOCAL);

    if (lib == NULL) {
        const char *said = dlerror();

        snprintf(why, n, "%s", said != NULL ? said : "no reason given");
    }
    return lib;
}
static void *library_symbol(void *lib, const char *name) { return dlsym(lib, name); }
#endif

static struct ForthForeign *foreign(Forth *f) {
    if (f->foreign == NULL && (f->foreign = calloc(1, sizeof(struct ForthForeign))) == NULL) {
        forth_error(f, "c: out of memory");
    }
    return f->foreign;
}

/* the library opened, its number */
static Cell open_library(Forth *f, const char *path, const char *word) {
    struct ForthForeign *o = foreign(f);
    char why[FOREIGN_WHY_BYTES];
    void *lib = library_open(path, why, sizeof(why));

    if (lib == NULL) {
        forth_error(f, "%s: can't open %s: %s", word, path[0] != '\0' ? path : "the program itself", why);
    }
    if (o->n == o->cap) {
        int cap = o->cap ? o->cap * 2 : LIBRARIES_FIRST;
        void **more = realloc(o->libraries, (size_t)cap * sizeof(void *));

        if (more == NULL) {
            forth_error(f, "%s: out of memory", word);
        }
        o->libraries = more;
        o->cap = cap;
    }
    o->libraries[o->n++] = lib;
    return o->n;
}

static void *library_arg(Forth *f, Cell x, const char *word) {
    const struct ForthForeign *o = f->foreign;

    if (o == NULL || x < 1 || x > o->n) {
        forth_error(f, "%s: not a library (what LIBRARY: or c-library gave): %ld", word, (long)x);
    }
    return o->libraries[x - 1];
}

/* a function of a library, by its name: its address - an error if the library has none */
static void *symbol_of(Forth *f, void *lib, const char *name, const char *word) {
    void *at = library_symbol(lib, name);

    if (at == NULL) {
        forth_error(f, "%s: the library has no %s", word, name);
    }
    return at;
}

/* the text on the stack ( a n ) as C's, in buf (FOREIGN_PATH_BYTES) */
static const char *text_arg(Forth *f, char *buf, const char *word) {
    Cell n = forth_pop(f), a = forth_pop(f);
    size_t len;
    const char *s = forth_string_arg(f, a, n, word, &len);

    if (len >= FOREIGN_PATH_BYTES) {
        forth_error(f, "%s: a name of %zu bytes (%d at most)", word, len, FOREIGN_PATH_BYTES - 1);
    }
    memcpy(buf, s, len);
    buf[len] = '\0';
    return buf;
}

/* ---- the call ---- */

/* the function at `at` called with n cells, as C calls one taking that many whole numbers or addresses */
NOT_TYPE_CHECKED static Cell call_cells(const void *at, const Cell *a, int n) {
    void (*fn)(void);   /* (the one function type a cast to any other is no warning from) */

    memcpy(&fn, &at, sizeof(fn));
    switch (n) {
    case 0: return ((Cell (*)(void))fn)();
    case 1: return ((Cell (*)(Cell))fn)(a[0]);
    case 2: return ((Cell (*)(Cell, Cell))fn)(a[0], a[1]);
    case 3: return ((Cell (*)(Cell, Cell, Cell))fn)(a[0], a[1], a[2]);
    case 4: return ((Cell (*)(Cell, Cell, Cell, Cell))fn)(a[0], a[1], a[2], a[3]);
    case 5: return ((Cell (*)(Cell, Cell, Cell, Cell, Cell))fn)(a[0], a[1], a[2], a[3], a[4]);
    case 6: return ((Cell (*)(Cell, Cell, Cell, Cell, Cell, Cell))fn)(a[0], a[1], a[2], a[3], a[4], a[5]);
    case 7:
        return ((Cell (*)(Cell, Cell, Cell, Cell, Cell, Cell, Cell))fn)(a[0], a[1], a[2], a[3], a[4], a[5], a[6]);
    default:
        return ((Cell (*)(Cell, Cell, Cell, Cell, Cell, Cell, Cell, Cell))fn)(a[0], a[1], a[2], a[3], a[4], a[5],
                                                                               a[6], a[7]);
    }
}

/* The function at `at` called with doubles among its arguments (floats: a bit for each that is one, its bits in that
 * cell of a), or giving a double back (dresult: into *dr). Where C puts a double depends on the system:
 * - Linux (x86-64's System V, ARM64's AAPCS64): whole numbers and doubles go in two sets of registers, each filled in
 *   its own order - so one call does for every mix: the cells in their order, then the doubles in theirs (the
 *   function reads what it takes; the rest is nothing to it, the caller's to clear). Past the registers, the stack
 *   holds the cells past the sixth (x86-64) in their order: the doubles, eight at most, are all in registers.
 * - Windows x64: by place - each of the first four arguments in a whole number's register or a double's, as its type
 *   is; the rest in 8 bytes of stack each, whatever it is. So a call for each mix of the first four (sixteen), the
 *   rest given as their bits. */
NOT_TYPE_CHECKED static Cell call_mixed(const void *at, const Cell *a, int n, unsigned floats, int dresult,
                                        double *dr) {
    void (*fn)(void);
    Cell c[FOREIGN_ARGS_MAX] = {0};
    double d[FOREIGN_ARGS_MAX] = {0};
    int i;

    memcpy(&fn, &at, sizeof(fn));
#if defined(_WIN32)
    for (i = 0; i < n; i++) {   /* (each place both ways: the call takes the one its type says) */
        c[i] = a[i];
        memcpy(&d[i], &a[i], sizeof(double));
    }
#define WIN_CALL(T0, T1, T2, T3, V0, V1, V2, V3)                                                                       \
    if (dresult) {                                                                                                     \
        *dr = ((double (*)(T0, T1, T2, T3, Cell, Cell, Cell, Cell))fn)(V0, V1, V2, V3, c[4], c[5], c[6], c[7]);        \
        return 0;                                                                                                      \
    }                                                                                                                  \
    return ((Cell (*)(T0, T1, T2, T3, Cell, Cell, Cell, Cell))fn)(V0, V1, V2, V3, c[4], c[5], c[6], c[7])
    switch (floats & 0xF) {
    case 0: WIN_CALL(Cell, Cell, Cell, Cell, c[0], c[1], c[2], c[3]);
    case 1: WIN_CALL(double, Cell, Cell, Cell, d[0], c[1], c[2], c[3]);
    case 2: WIN_CALL(Cell, double, Cell, Cell, c[0], d[1], c[2], c[3]);
    case 3: WIN_CALL(double, double, Cell, Cell, d[0], d[1], c[2], c[3]);
    case 4: WIN_CALL(Cell, Cell, double, Cell, c[0], c[1], d[2], c[3]);
    case 5: WIN_CALL(double, Cell, double, Cell, d[0], c[1], d[2], c[3]);
    case 6: WIN_CALL(Cell, double, double, Cell, c[0], d[1], d[2], c[3]);
    case 7: WIN_CALL(double, double, double, Cell, d[0], d[1], d[2], c[3]);
    case 8: WIN_CALL(Cell, Cell, Cell, double, c[0], c[1], c[2], d[3]);
    case 9: WIN_CALL(double, Cell, Cell, double, d[0], c[1], c[2], d[3]);
    case 10: WIN_CALL(Cell, double, Cell, double, c[0], d[1], c[2], d[3]);
    case 11: WIN_CALL(double, double, Cell, double, d[0], d[1], c[2], d[3]);
    case 12: WIN_CALL(Cell, Cell, double, double, c[0], c[1], d[2], d[3]);
    case 13: WIN_CALL(double, Cell, double, double, d[0], c[1], d[2], d[3]);
    case 14: WIN_CALL(Cell, double, double, double, c[0], d[1], d[2], d[3]);
    case 15: WIN_CALL(double, double, double, double, d[0], d[1], d[2], d[3]);
    }
#undef WIN_CALL
    return 0;
#else
    {
        int nc = 0, nd = 0;

        for (i = 0; i < n; i++) {
            if (floats >> i & 1) {
                memcpy(&d[nd++], &a[i], sizeof(double));
            } else {
                c[nc++] = a[i];
            }
        }
    }
    if (dresult) {
        *dr = ((double (*)(Cell, Cell, Cell, Cell, Cell, Cell, Cell, Cell, double, double, double, double, double,
                           double, double, double))fn)(c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7], d[0], d[1],
                                                       d[2], d[3], d[4], d[5], d[6], d[7]);
        return 0;
    }
    return ((Cell (*)(Cell, Cell, Cell, Cell, Cell, Cell, Cell, Cell, double, double, double, double, double, double,
                      double, double))fn)(c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7], d[0], d[1], d[2], d[3], d[4],
                                          d[5], d[6], d[7]);
#endif
}

/* the call: cells only as ever (call_cells), else with its doubles (call_mixed) - a double given back, its bits */
static Cell call_c(const void *at, const Cell *a, int n, unsigned floats, int result) {
    double r = 0;
    Cell bits;

    if (floats == 0 && result != RESULT_DOUBLE) {
        return call_cells(at, a, n);
    }
    if (result != RESULT_DOUBLE) {
        return call_mixed(at, a, n, floats, 0, &r);
    }
    call_mixed(at, a, n, floats, 1, &r);
    memcpy(&bits, &r, sizeof(bits));
    return bits;
}

/* what the function gave, as its word's comment says it: an int's 32 bits with their sign, a uint's without (the
 * rest of the register is whatever was there), a cell whole, a double onto the float stack - or nothing kept */
static void push_result(Forth *f, Cell r, Cell kind) {
    if (kind == RESULT_DOUBLE) {
        Float x;

        memcpy(&x, &r, sizeof(x));
        forth_fpush(f, x);
    } else if (kind == RESULT_INT) {
        forth_push(f, (Cell)(int32_t)(uint32_t)r);
    } else if (kind == RESULT_UINT) {
        forth_push(f, (Cell)(uint32_t)r);
    } else if (kind == RESULT_CELL) {
        forth_push(f, r);
    }
}

/* the arguments, from the stacks: a double's from the float stack (its bits in its cell), each stack the last on top */
static int take_args(Forth *f, const Word *w, Cell *args) {
    int n = (int)w->body[BODY_ARGS], i;
    unsigned floats = (unsigned)w->body[BODY_FLOATS];

    for (i = n - 1; i >= 0; i--) {
        if (floats >> i & 1) {
            Float x = forth_fpop(f);

            memcpy(&args[i], &x, sizeof(x));
            continue;
        }
        args[i] = forth_pop(f);
        if (FORTH_IS_REF(args[i])) {   /* (a string, or bytes, by its reference: C is given where its bytes are - a
                                        *  string's with the 0 after them. Another object: an error, not a wild pointer) */
            size_t len;
            const char *bytes = forth_object_bytes(f, args[i], &len);

            if (bytes == NULL) {
                forth_error(f, "%s: an object given to C that is no string, nor bytes", w->name);
            }
            args[i] = (Cell)bytes;
        }
    }
    return n;
}

/* a function's word: its arguments taken, the function called here, what it gave pushed */
static void doforeign(Forth *f, Word *w) {
    Cell args[FOREIGN_ARGS_MAX] = {0}, r;
    int n = take_args(f, w, args);

    r = call_c((const void *)w->body[BODY_FUNCTION], args, n, (unsigned)w->body[BODY_FLOATS],
               (int)w->body[BODY_RESULT]);
    push_result(f, r, w->body[BODY_RESULT]);
}

/* A slow function's word: in an actor's handler the call is made on a worker thread (jobs.c) while the handler waits
 * and its node's other actors go on; elsewhere, here. A string's or bytes' argument goes as a copy of its bytes the job
 * owns: the actor killed while it waits, its objects are freed - the worker still running the function on them read
 * another object's memory. Bytes the function wrote are copied back once it is over, to an asker still there.
 *
 * The job's data: its n argument cells (a string's or bytes' pointing into the copies further on), then each one's
 * object (0: a number) and length, then the copies, each with a 0 after it (C's text). */
static void run_call(ForthJob *j) {   /* ctx: the function; data: as above; arg: the call (JOB_...); result: its answer */
    Cell args[FOREIGN_ARGS_MAX] = {0};
    int n = JOB_COUNT(j->arg);

    memcpy(args, j->data, (size_t)n * sizeof(Cell));
    j->result = (long long)call_c(j->ctx, args, n, JOB_FLOATS(j->arg), JOB_RESULT(j->arg));
}
static void slow_args(Forth *f, Word *w, ForthJob *j) {   /* (the arguments, from the stack, into the job's data) */
    Cell args[FOREIGN_ARGS_MAX] = {0}, refs[FOREIGN_ARGS_MAX] = {0};
    size_t lens[FOREIGN_ARGS_MAX] = {0}, total, at;
    int n = (int)w->body[BODY_ARGS], i;
    unsigned floats = (unsigned)w->body[BODY_FLOATS];
    char *d;

    for (i = n - 1; i >= 0; i--) {
        if (floats >> i & 1) {   /* (a double: its bits, from the float stack) */
            Float x = forth_fpop(f);

            memcpy(&args[i], &x, sizeof(x));
            continue;
        }
        args[i] = forth_pop(f);
        if (FORTH_IS_REF(args[i]) && forth_object_bytes(f, args[i], &lens[i]) == NULL) {
            forth_job_free(j);
            forth_error(f, "%s: an object given to C that is no string, nor bytes", w->name);
        }
        refs[i] = FORTH_IS_REF(args[i]) ? args[i] : 0;
    }
    total = (size_t)n * (2 * sizeof(Cell) + sizeof(size_t));
    for (i = 0; i < n; i++) {
        total += refs[i] ? lens[i] + 1 : 0;
    }
    if ((d = malloc(total ? total : 1)) == NULL) {
        forth_job_free(j);
        forth_error(f, "%s: out of memory", w->name);
    }
    at = (size_t)n * (2 * sizeof(Cell) + sizeof(size_t));
    for (i = 0; i < n; i++) {
        if (refs[i]) {
            size_t len;
            const char *bytes = forth_object_bytes(f, refs[i], &len);

            memcpy(d + at, bytes, lens[i]);
            d[at + lens[i]] = 0;
            args[i] = (Cell)(d + at);
            at += lens[i] + 1;
        }
    }
    memcpy(d, args, (size_t)n * sizeof(Cell));
    memcpy(d + (size_t)n * sizeof(Cell), refs, (size_t)n * sizeof(Cell));
    memcpy(d + (size_t)n * 2 * sizeof(Cell), lens, (size_t)n * sizeof(size_t));
    j->data = d;
    j->data_n = total;
    j->arg = (long long)n | (long long)floats << 8 | (long long)w->body[BODY_RESULT] << 16;
}
static void copy_back(Forth *f, const ForthJob *j) {   /* (what the function wrote into a bytes argument: the asker's) */
    int n = JOB_COUNT(j->arg), i;
    const Cell *args = (const Cell *)j->data, *refs = args + n;
    const size_t *lens = (const size_t *)(refs + n);

    for (i = 0; i < n; i++) {
        size_t now;
        char *b = refs[i] ? forth_bytes_writable(f, refs[i], &now) : NULL;

        if (b != NULL) {
            memcpy(b, (const char *)args[i], now < lens[i] ? now : lens[i]);
        }
    }
}
static void doforeign_slow(Forth *f, Word *w) {
    ForthJob *j = forth_job_taken(f, slow_job);   /* (threaded: run again as its task goes on, the call made) */

    if (j == NULL) {
        j = forth_job_new(f, run_call, slow_job);
        j->ctx = (const void *)w->body[BODY_FUNCTION];
        slow_args(f, w, j);
        if (!forth_job_may(f, w)) {
            j->run(j);
        } else if ((j = forth_job_wait(f, j)) == NULL) {
            return;
        }
    }
    copy_back(f, j);
    push_result(f, (Cell)j->result, w->body[BODY_RESULT]);
    forth_job_free(j);
}

/* ---- the defining words ---- */

/* a word `name ( args -- result )` read from the source and made, calling the function `at` (NULL: the function of
 * that name in lib) - its arguments as many as the comment's items before -- (cells; doubles after an F:, cells again
 * after an S:), its result what the item after says */
static void define_function(Forth *f, void *lib, const void *at, Code code, const char *word) {
    size_t len, tl;
    const char *t = forth_parse_name(f, &len);
    char name[WORD_NAME_MAX + 1], effect[8 * FOREIGN_ARGS_MAX + 32];
    int nargs = 0, ncells = 0, ndoubles = 0, result = RESULT_NONE, results = 0, doubles = 0, i;
    unsigned floats = 0;
    size_t used;
    Word *w;

    if (len == 0 || len > WORD_NAME_MAX) {
        forth_error(f, "%s: a function's name expected (%d characters at most: a longer one by c-symbol and c-function)",
                    word, WORD_NAME_MAX);
    }
    memcpy(name, t, len);
    name[len] = '\0';
    t = forth_parse_name(f, &tl);
    if (tl != 1 || t[0] != '(') {
        forth_error(f, "%s %s: its stack comment expected, ( args -- result )", word, name);
    }
    for (;;) {   /* its arguments: counted */
        t = forth_parse_name(f, &tl);
        if (tl == 0 || (tl == 1 && t[0] == ')')) {
            forth_error(f, "%s %s: the stack comment needs -- and )", word, name);
        }
        if (tl == 2 && t[0] == '-' && t[1] == '-') {
            break;
        }
        if (tl == 2 && t[1] == ':' && (t[0] == 'F' || t[0] == 'f' || t[0] == 'S' || t[0] == 's')) {
            doubles = t[0] == 'F' || t[0] == 'f';   /* (F: the doubles from here, S: cells again) */
            continue;
        }
        if (doubles && nargs < FOREIGN_ARGS_MAX) {
            floats |= 1u << nargs;
        }
        nargs++;
    }
    for (;;) {   /* its result: one, of a kind said (an F: before it, as a stack comment may say it, is nothing) */
        t = forth_parse_name(f, &tl);
        if (tl == 0) {
            forth_error(f, "%s %s: the stack comment isn't closed", word, name);
        }
        if (tl == 1 && t[0] == ')') {
            break;
        }
        if (tl == 2 && (t[0] == 'F' || t[0] == 'f') && t[1] == ':') {
            continue;
        }
        result = tl == 3 && memcmp(t, "int", 3) == 0 ? RESULT_INT : tl == 4 && memcmp(t, "uint", 4) == 0 ? RESULT_UINT
               : tl == 4 && memcmp(t, "cell", 4) == 0 ? RESULT_CELL
               : tl == 6 && memcmp(t, "double", 6) == 0 ? RESULT_DOUBLE : RESULT_NONE;
        if (result == RESULT_NONE || ++results > 1) {
            forth_error(f, "%s %s: its result is int, uint (32 bits), cell (64: a long, an address), double, or none",
                        word, name);
        }
    }
    if (nargs > FOREIGN_ARGS_MAX) {
        forth_error(f, "%s %s: %d arguments (%d at most)", word, name, nargs, FOREIGN_ARGS_MAX);
    }
    if (at == NULL) {
        at = symbol_of(f, lib, name, word);
    }
    w = forth_new_word(f, name, len, code);
    forth_comma(f, (Cell)at);
    forth_comma(f, nargs);
    forth_comma(f, result);
    forth_comma(f, (Cell)floats);
    for (i = 0; i < nargs; i++) {
        ncells += !(floats >> i & 1);
        ndoubles += floats >> i & 1;
    }
    /* (what the checker reads: so many cells in, so many doubles, one out - on its stack - or none) */
    used = (size_t)snprintf(effect, sizeof(effect), "(");
    for (i = 0; i < ncells; i++) {
        used += (size_t)snprintf(effect + used, sizeof(effect) - used, " x");
    }
    used += (size_t)snprintf(effect + used, sizeof(effect) - used,
                             result != RESULT_NONE && result != RESULT_DOUBLE ? " -- x ) ( F:" : " -- ) ( F:");
    for (i = 0; i < ndoubles; i++) {
        used += (size_t)snprintf(effect + used, sizeof(effect) - used, " r");
    }
    snprintf(effect + used, sizeof(effect) - used, result == RESULT_DOUBLE ? " -- r )" : " -- )");
    forth_set_effect(f, w, effect);
}

static void p_function(Forth *f, Word *w) {   /* FUNCTION: ( lib "name" "( args -- result )" -- ) */
    (void)w;
    define_function(f, library_arg(f, forth_pop(f), "FUNCTION:"), NULL, doforeign, "FUNCTION:");
}
static void p_slow_function(Forth *f, Word *w) {   /* SLOW-FUNCTION: ( lib "name" "( args -- result )" -- ) */
    (void)w;
    define_function(f, library_arg(f, forth_pop(f), slow_job), NULL, doforeign_slow, slow_job);
}
/* c-function ( addr "name" "( args -- result )" -- ) a word for the function at an address */
static void p_c_function(Forth *f, Word *w) {
    Cell at = forth_pop(f);

    (void)w;
    define_function(f, NULL, forth_addr_n(f, at, 1), doforeign, "c-function");
}

static void p_library(Forth *f, Word *w) {   /* LIBRARY: ( "name" "path" -- ) the library opened: name gives it */
    size_t len, pl;
    const char *t = forth_parse_name(f, &len);
    char name[WORD_NAME_MAX + 1], path[FOREIGN_PATH_BYTES];

    (void)w;
    if (len == 0 || len > WORD_NAME_MAX) {
        forth_error(f, "LIBRARY: a name (%d characters at most), then the library's path, expected", WORD_NAME_MAX);
    }
    memcpy(name, t, len);
    name[len] = '\0';
    t = forth_parse_name(f, &pl);
    if (pl == 0 || pl >= sizeof(path)) {
        forth_error(f, "LIBRARY: %s: the library's path expected (one with a space in it: c-library)", name);
    }
    memcpy(path, t, pl);
    path[pl] = '\0';
    forth_constant(f, name, open_library(f, path, "LIBRARY:"));
}

static void p_c_library(Forth *f, Word *w) {   /* c-library ( path n -- lib ) opened ("": the program itself) */
    char path[FOREIGN_PATH_BYTES];

    (void)w;
    forth_push(f, open_library(f, text_arg(f, path, "c-library"), "c-library"));
}

/* c-symbol ( name n lib -- addr ) where a function (or a variable) of the library is */
static void p_c_symbol(Forth *f, Word *w) {
    void *lib = library_arg(f, forth_pop(f), "c-symbol");
    char name[FOREIGN_PATH_BYTES];

    (void)w;
    forth_push(f, (Cell)symbol_of(f, lib, text_arg(f, name, "c-symbol"), "c-symbol"));
}

static void p_z_to_string(Forth *f, Word *w) {   /* z>string ( z -- s len ) C's text (up to its 0) as a new string */
    const char *z = forth_addr_n(f, forth_pop(f), 1);
    size_t len = strlen(z);

    (void)w;
    forth_push(f, (Cell)forth_new_string(f, z, len));
    forth_push(f, (Cell)len);
}

void forth_foreign_free(Forth *f) {   /* (the libraries stay open: what they started - threads, handlers - may go on) */
    if (f->foreign != NULL) {
        free(f->foreign->libraries);
        free(f->foreign);
        f->foreign = NULL;
    }
}

void forth_c(Forth *f) {
    static const ForthPrim prims[] = {
        {"LIBRARY:", p_library, "( -- )"}, {"FUNCTION:", p_function, "( lib -- )"},
        {"SLOW-FUNCTION:", p_slow_function, "( lib -- )"}, {"c-function", p_c_function, "( addr -- )"},
        {"c-library", p_c_library, "( path n -- lib )"}, {"c-symbol", p_c_symbol, "( name n lib -- addr )"},
        {"z>string", p_z_to_string, "( z -- s len )"},
    };
    Vocab *was = forth_current(f), *v = forth_vocab(f, "c");

    forth_set_current(f, v);   /* scripts say USING: c ; */
    v->state = VOCAB_LOADED;
    forth_define_prims(f, prims, sizeof(prims) / sizeof(prims[0]));
    forth_set_current(f, was);
}
