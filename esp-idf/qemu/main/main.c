/* Suites run on the chip, each in a Forth of its own, what they print on the console (esp-idf/qemu/run.sh reads it). */
#include "actors.h"
#include "forth.h"

#include "esp_netif.h"
#include "esp_pthread.h"
#include "esp_system.h"

#include <pthread.h>
#include <stdio.h>
#include <string.h>

#define STACK_BYTES (64 * 1024)
#define DICTIONARY_BYTES ((size_t)1 << 20)   /* (of the emulator's 4 MB) */

#define SUITE(n) \
    extern const char n##_start[] asm("_binary_" #n "_fs_start"); \
    extern const char n##_end[] asm("_binary_" #n "_fs_end");
SUITE(test_strings)
SUITE(test_net)
SUITE(test_actors)
#define ENTRY(n) {#n ".fs", n##_start, n##_end}
static const struct {
    const char *name, *start, *end;
} suites[] = {ENTRY(test_strings), ENTRY(test_net), ENTRY(test_actors)};

static void p_exit_status(Forth *f, Word *w) {   /* ( n -- ) the tool's word: a suite says how many failed */
    (void)w;
    printf("[failed: %d]\n", (int)forth_pop(f));
}

static void bind(Forth *f) {
    forth_prim(f, "exit-status", p_exit_status);
    forth_actors(f, 0);
    forth_set_actors_max(f, FORTH_ACTOR_SLOTS_MAX);
    forth_system(f);
    forth_net(f);
    forth_set_slice(f, FORTH_SLICE_STEPS);
}

static void *run(void *arg) {
    size_t i;

    (void)arg;
    for (i = 0; i < sizeof(suites) / sizeof(suites[0]); i++) {
        Forth *f = forth_new(DICTIONARY_BYTES);

        if (f == NULL) {
            printf("no memory for a Forth\n");
            break;
        }
        bind(f);
        forth_set_node_setup(f, bind);
        printf("=== %s (free memory: %u)\n", suites[i].name, (unsigned)esp_get_free_heap_size());
        if (forth_prelude(f) != 0 ||   /* (the text's last byte is the 0 the build put after it) */
            forth_eval(f, suites[i].start, (size_t)(suites[i].end - suites[i].start - 1), suites[i].name) != 0) {
            printf("[stopped: %s]\n", forth_last_error(f));
        }
        forth_free(f);
    }
    printf("=== done\n");
    return NULL;
}

void app_main(void) {
    esp_pthread_cfg_t cfg = esp_pthread_get_default_config();
    pthread_t thread;

    esp_netif_init();
    cfg.stack_size = STACK_BYTES;
    cfg.inherit_cfg = true;
    esp_pthread_set_cfg(&cfg);
    pthread_create(&thread, NULL, run, NULL);
    pthread_join(thread, NULL);
    fflush(stdout);
    esp_restart();   /* (QEMU run with -no-reboot ends here) */
}
