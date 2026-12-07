/* What ClankForth's sources ask of a system that ESP-IDF has no answer to, answered here - the whole of what the
 * port adds to them (esp-idf/components/clankforth/CMakeLists.txt). Three kinds:
 *   - C library functions ESP-IDF's has none of (it declares them, and links none);
 *   - a pool of processes (src/supervisor.c: as-nodes) - a chip has one program, so there is never a pool;
 *   - the network's event loop (src/net.c), not yet written for lwIP: no connections to close. */
#include "forth_internal.h"

#include <errno.h>
#include <signal.h>
#include <stdio.h>
#include <sys/file.h>
#include <time.h>
#include <unistd.h>

/* ---- the C library's ---- */

/* (no signals on a chip: nothing ever sends one - on-shutdown's words are never run by one, and a crash is the
 * chip's panic handler's to report) */
_sig_func_ptr signal(int sig, _sig_func_ptr handler) {
    (void)sig;
    (void)handler;
    errno = ENOSYS;
    return SIG_ERR;
}

/* (no shell: `shell` says the command could not be run) */
FILE *popen(const char *command, const char *mode) {
    (void)command;
    (void)mode;
    errno = ENOSYS;
    return NULL;
}
int pclose(FILE *stream) {
    (void)stream;
    errno = ENOSYS;
    return -1;
}

/* (usleep is FreeRTOS's delay there: the thread gives way for that long, rounded up to its tick) */
#define NS_PER_US 1000L
#define US_PER_S 1000000L
#define USLEEP_MAX_S 1000   /* (useconds_t is 32 bits: a long sleep is taken in parts) */
int nanosleep(const struct timespec *ask, struct timespec *left) {
    time_t s = ask->tv_sec;

    while (s > 0) {
        time_t part = s > USLEEP_MAX_S ? USLEEP_MAX_S : s;

        usleep((useconds_t)(part * US_PER_S));
        s -= part;
    }
    if (ask->tv_nsec > 0) {
        usleep((useconds_t)((ask->tv_nsec + NS_PER_US - 1) / NS_PER_US));
    }
    if (left != NULL) {
        left->tv_sec = 0;
        left->tv_nsec = 0;
    }
    return 0;
}

/* (one program on the chip: no other to hold a file's lock - file-lock always has it) */
int flock(int fd, int how) {
    (void)fd;
    (void)how;
    return 0;
}

int fdatasync(int fd) { return fsync(fd); }

/* ---- no pool of processes (src/supervisor.c) ---- */

int forth_pool_supervised(void) { return 0; }
int forth_pool_index(void) { return 1; }
int forth_pool_life(void) { return 1; }
int forth_pool_number(void) { return 0; }
void forth_pool_words(Forth *f) { (void)f; }   /* (no as-nodes: an unknown word) */
int forth_pool_send(int number, const void *packet, size_t n) {
    (void)number;
    (void)packet;
    (void)n;
    return 0;
}
void forth_pool_named(const char *name, size_t len, Cell address) {
    (void)name;
    (void)len;
    (void)address;
}
void forth_pool_greet(int number) { (void)number; }
Cell forth_pool_whereis(const char *name, size_t len) {
    (void)name;
    (void)len;
    return -1;
}
void forth_set_program(Forth *f, int argc, char **argv) {
    (void)f;
    (void)argc;
    (void)argv;
}

/* ---- no network yet (src/net.c) ---- */

void forth_net_free(Forth *f) { (void)f; }
void forth_net_orphaned(Forth *f, int first) {
    (void)f;
    (void)first;
}
