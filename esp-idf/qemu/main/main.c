/* Suites run on the chip from its flash's files, each in a Forth of its own, what they print on the console
 * (esp-idf/qemu/run.sh reads it). */
#include "actors.h"
#include "forth.h"

#include "esp_netif.h"
#include "esp_pthread.h"
#include "esp_system.h"
#include "esp_vfs_fat.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"

#include <pthread.h>
#include <stdio.h>
#include <string.h>

/* (in the chip's own RAM, not the PSRAM: a thread that writes to the flash can't have its stack there - ESP-IDF
 * stops with "stack is sane cache disabled". The suites' deepest is 6.6 KB - said after each, below) */
#define STACK_BYTES (16 * 1024)
#define DICTIONARY_BYTES ((size_t)384 << 10)   /* (of the emulator's 4 MB: each node a suite starts has as much) */
#define FILES "/files"
#define FILES_OPEN_MAX 8

static const char *const suites[] = {FILES "/test_chip.fs", FILES "/test_strings.fs", FILES "/test_net.fs",
                                     FILES "/test_nodes.fs", FILES "/test_actors.fs"};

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
        forth_add_root(f, FILES);
        printf("=== %s (free memory: %u)\n", suites[i], (unsigned)esp_get_free_heap_size());
        if (forth_prelude(f) != 0 || forth_include(f, suites[i]) != 0) {
            printf("[stopped: %s]\n", forth_last_error(f));
        }
        forth_free(f);
        /* (the most of this thread's C stack ever used: what says how small a board's threads' may be) */
        printf("[C stack: %u of %u bytes used at the most]\n",
               (unsigned)(STACK_BYTES - uxTaskGetStackHighWaterMark(NULL)), (unsigned)STACK_BYTES);
    }
    printf("=== done\n");
    return NULL;
}

void app_main(void) {
    esp_pthread_cfg_t cfg = esp_pthread_get_default_config();
    esp_vfs_fat_mount_config_t mount = {.max_files = FILES_OPEN_MAX, .format_if_mount_failed = false};
    wl_handle_t wl;
    pthread_t thread;

    esp_netif_init();
    if (esp_vfs_fat_spiflash_mount_rw_wl(FILES, "files", &mount, &wl) != ESP_OK) {
        printf("[stopped: the flash's files could not be mounted]\n");
    }
    cfg.stack_size = STACK_BYTES;
    cfg.inherit_cfg = true;
    esp_pthread_set_cfg(&cfg);
    pthread_create(&thread, NULL, run, NULL);
    pthread_join(thread, NULL);
    fflush(stdout);
    esp_restart();   /* (QEMU run with -no-reboot ends here) */
}
