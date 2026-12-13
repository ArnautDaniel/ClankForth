/* The `forth` tool (forth.h's forth_tool_main): the Forth system on its own, for trying things and for tests.
 *
 *   forth                  a prompt
 *   forth a.fs b.fs        run the files, then exit (status: `exit-status` if a file set it,
 *                          1 if a file had an error, else 0)
 *   forth -i a.fs          run the files, then a prompt
 *   forth a.fs -- x y      run the file, its `args` (the system vocabulary's) x and y
 *   forth --version        say the version (forth.h's CLANKFORTH_VERSION) and exit
 *
 * Each file's folder is a root its USING:s are looked for in. */
#include "actors.h"
#include "forth.h"
#include "forth_internal.h"   /* (forth_console_line) */

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define LINE_MAX_BYTES 1024
#define PATH_MAX_BYTES 1024
#define STATUS_MAX_BYTES 512   /* the prompt: "root#0 <2> 1 2" */

static int sStatus;

static void p_exit_status(Forth *f, Word *w) {   /* ( n -- ) the tool's exit status */
    (void)w;
    sStatus = (int)forth_pop(f);
}

/* the prompt, what is typed going on after it: the actor the lines run as - root, or `attach`'s - and its stack,
 * as .s has it ("root#0 <2> 1 2") */
static void prompt(Forth *f) {
    char status[STATUS_MAX_BYTES];

    forth_prompt_status(f, forth_task(f), status, sizeof(status));
    printf("%s ", status);
    fflush(stdout);
}

/* Each line typed is run, and answered on a line of its own - ok, error (said above it; the stack emptied), or
 * compiling (a definition open: the next line goes on with it) - then the prompt again, but in a definition.
 * `bye` is answered bye, and the prompt ends: the program with it - but where the console is a session the program
 * outlives (a chip's), only the session: FORTH_CONSOLE_END sent, and the prompt waits for the next. */
static void repl(Forth *f) {
    char line[LINE_MAX_BYTES];

    (void)forth_prompt_actor(f);   /* (the prompt is an actor: its own, root, till it attaches to another) */
    prompt(f);
    while (!forth_bye(f) && forth_console_line(line, sizeof(line))) {
        int failed;

        f->line_open = 0;   /* (the line typed ended with its newline) */
        failed = forth_eval(f, line, strlen(line), "input") != 0;
        if (forth_bye(f)) {   /* (said, on a line of its own; then the program's end - or, a chip's, the session's) */
            printf("%sbye\n", forth_fresh_line(f));
            if (!forth_console_session()) {
                fflush(stdout);
                break;
            }
            f->bye = 0;   /* (as a repl session's bye: the program goes on, the prompt waits for the next line) */
            printf("%c", FORTH_CONSOLE_END);
            prompt(f);
            continue;
        }
        printf("%s%s\n", forth_fresh_line(f), failed ? "error" : forth_compiling(f) ? "compiling" : "ok");
        if (!forth_compiling(f)) {
            prompt(f);
        } else {
            fflush(stdout);
        }
    }
}

#define DICTIONARY_MB_DEFAULT 16   /* the dictionary's megabytes (what a program's words and data take) */
#define DICTIONARY_MB_MAX 4096
#define DICTIONARY_KB_MIN 128       /* (the prelude's own words and data take about 70 KB) */
#define DICTIONARY_KB_MAX ((long)DICTIONARY_MB_MAX << 10)
/* CLANKFORTH_DICTIONARY_MB, if it is set to a number of megabytes (a small board's 2, a big program's 256): else 16.
 * Only what is used is touched - but a board with little memory says less: CLANKFORTH_DICTIONARY_KB, in kilobytes
 * (a microcontroller's 512; it counts before the megabytes). A node it starts has as much. */
static size_t dictionary_bytes(void) {
    const char *s = getenv("CLANKFORTH_DICTIONARY_MB"), *k = getenv("CLANKFORTH_DICTIONARY_KB");
    long mb = s != NULL ? strtol(s, NULL, 10) : 0, kb = k != NULL ? strtol(k, NULL, 10) : 0;

    if (kb >= DICTIONARY_KB_MIN && kb <= DICTIONARY_KB_MAX) {
        return (size_t)kb << 10;
    }
    if (mb < 1 || mb > DICTIONARY_MB_MAX) {
        mb = DICTIONARY_MB_DEFAULT;
    }
    return (size_t)mb << 20;
}

/* CLANKFORTH_PATH: folders for USING: to look in after the program's own, written as PATH is (`:` between them,
 * `;` on Windows) */
static void path_roots(Forth *f) {
    const char *path = getenv("CLANKFORTH_PATH");
#ifdef _WIN32
    const char sep = ';';
#else
    const char sep = ':';
#endif

    while (path != NULL && *path != 0) {
        const char *end = strchr(path, sep);
        size_t n = end != NULL ? (size_t)(end - path) : strlen(path);
        char root[PATH_MAX_BYTES];

        if (n > 0 && n < sizeof(root)) {
            snprintf(root, sizeof(root), "%.*s", (int)n, path);
            forth_add_root(f, root);
        }
        path = end != NULL ? end + 1 : NULL;
    }
}

int forth_tool_main(int argc, char **argv, void (*bind)(Forth *f)) {
    Forth *f;
    int i, interactive = argc == 1, failed = 0, pathed = 0;

    if (argc == 2 && strcmp(argv[1], "--version") == 0) {
        printf("clankforth %s\n", forth_version());
        return 0;
    }
    forth_memory_steady();   /* (a server: no handler held by the allocator's own long steps) */
    f = forth_new(dictionary_bytes());
    forth_set_program(f, argc, argv);   /* (`as-nodes`: each node is this command line again) */
    forth_prim(f, "exit-status", p_exit_status);
    if (bind != NULL) {
        bind(f);
        forth_set_node_setup(f, bind);   /* (a node it starts has the host's words too) */
    }
    forth_report_crashes(f);
    if (forth_prelude(f) != 0) {
        return 1;
    }
    for (i = 1; i < argc; i++) {   /* (after --: the scripts' arguments, not files) */
        if (strcmp(argv[i], "--") == 0) {
            forth_set_args(f, argc - i - 1, argv + i + 1);
            argc = i;
            interactive = argc == 1;   /* (no file before it: a prompt) */
            break;
        }
    }
    for (i = 1; i < argc && !forth_bye(f); i++) {
        if (strcmp(argv[i], "-i") == 0) {
            interactive = 1;
        } else {
            char root[PATH_MAX_BYTES], *slash;

            snprintf(root, sizeof(root), "%s", argv[i]);   /* its folder: for its USING:s */
            slash = strrchr(root, '/');
            if (slash != NULL) {
                *slash = 0;
                forth_add_root(f, root);
            }
            if (!pathed) {   /* (CLANKFORTH_PATH's after the first file's folder) */
                path_roots(f);
                pathed = 1;
            }
            if (forth_include(f, argv[i]) != 0) {
                failed = 1;
            }
        }
    }
    if (interactive) {
        if (!pathed) {
            path_roots(f);
        }
        repl(f);
    }
    forth_free(f);
    return sStatus != 0 ? sStatus : failed;
}
