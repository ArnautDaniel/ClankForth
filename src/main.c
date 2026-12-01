/* `clankforth`: the tool with the language and its actor kernel (src/tool.c). */
#include "actors.h"

#ifndef _WIN32
#include <sys/resource.h>
#endif

static void bind(Forth *f) {   /* (actors with no bodies: no host's world - and no table of the host's by slot) */
    forth_actors(f, 0);
    forth_set_actors_max(f, FORTH_ACTOR_SLOTS_MAX);
    forth_system(f);   /* (a program's tool: its files, its arguments, the clock) */
    forth_net(f);      /* (and the network) */
    forth_c(f);        /* (and C libraries: its scripts are the program's own) */
    forth_set_slice(f, FORTH_SLICE_STEPS);   /* (a server: its handlers sliced - a long one doesn't hold its node) */
}

FORTH_SANITIZER_DEFAULTS   /* (a sanitizer's build: its fake stacks off - forth.h) */

/* (a server's connections are descriptors: the soft limit - often 1024 - raised to the hard one, so
 * http-connections-max is what turns them away, not the system) */
static void more_descriptors(void) {
#ifndef _WIN32
    struct rlimit r;

    if (getrlimit(RLIMIT_NOFILE, &r) == 0 && r.rlim_cur < r.rlim_max) {
        r.rlim_cur = r.rlim_max;
        (void)setrlimit(RLIMIT_NOFILE, &r);
    }
#endif
}

int main(int argc, char **argv) {
    more_descriptors();
    return forth_tool_main(argc, argv, bind);
}
