/* ClankForth on the board: /files/main.fs run as it starts (the flash's files: esp-idf/example/files), then its
 * prompt on the console (the tool, src/tool.c: lines read from stdin, what they print on stdout) - idf.py monitor is
 * the terminal. */
#include "actors.h"
#include "forth.h"

#include "driver/uart.h"
#include "driver/uart_vfs.h"
#include "esp_netif.h"
#include "esp_pthread.h"
#include "esp_vfs_fat.h"
#include "sdkconfig.h"

#include <pthread.h>
#include <stdio.h>
#include <stdlib.h>

/* The C stack of every thread ClankForth runs on: the interpreter's, a node's (start-node), a worker's (files and
 * other work that blocks). ESP-IDF's own default is 3 KB - a FreeRTOS task's, under what an interpreter needs: the
 * suites' deepest on an emulated ESP32 was 6.6 KB (the prelude compiled), and six nodes ran there in 16 KB each.
 * 32 leaves room for what they didn't do - JSON written from lists a hundred deep is some 20 KB more. They are of
 * the chip's own RAM, not the PSRAM: a thread that writes to the flash can't have its stack there. */
#define FORTH_STACK_BYTES (32 * 1024)
/* the dictionary (the tool's CLANKFORTH_DICTIONARY_KB; a node has as much again): the language's own words take 70 KB
 * of it, the rest is the program's */
#define DICTIONARY_KB "512"
#define FILES "/files"           /* where the flash's files are (the partition `files`: partitions.csv) */
#define FILES_OPEN_MAX 8
#define CONSOLE_RX_BYTES 1024   /* the console's driver: what is typed, kept till it is read */

static void bind(Forth *f) {
    forth_actors(f, 0);
    forth_system(f);
    forth_net(f);   /* (sockets, and the timers: after, every - and serve) */
    forth_set_slice(f, FORTH_SLICE_STEPS);
}

static void *run(void *arg) {
    static char name[] = "clankforth", then_prompt[] = "-i", program[] = FILES "/main.fs";
    char *argv[] = {name, then_prompt, program, NULL};
    FILE *there = fopen(program, "r");

    (void)arg;
    if (there != NULL) {   /* (the program, its folder where its USING:s are looked for - then the prompt) */
        fclose(there);
        forth_tool_main(3, argv, bind);
    } else {
        argv[1] = NULL;
        forth_tool_main(1, argv, bind);
    }
    return NULL;
}

void app_main(void) {
    esp_pthread_cfg_t cfg = esp_pthread_get_default_config();
    esp_vfs_fat_mount_config_t mount = {.max_files = FILES_OPEN_MAX, .format_if_mount_failed = true};
    wl_handle_t wl;
    pthread_t thread;

#ifdef CONFIG_ESP_CONSOLE_UART
    /* (a read of stdin waits for a line only through the UART's driver: without it, it returns at once) */
    uart_driver_install(CONFIG_ESP_CONSOLE_UART_NUM, CONSOLE_RX_BYTES, 0, 0, NULL, 0);
    uart_vfs_dev_use_driver(CONFIG_ESP_CONSOLE_UART_NUM);
#endif
    esp_netif_init();   /* (lwIP started: forth_net's sockets are its - its own loop is woken through two of them) */
    if (esp_vfs_fat_spiflash_mount_rw_wl(FILES, "files", &mount, &wl) != ESP_OK) {
        printf("clankforth: the flash's files (" FILES ") could not be mounted: no files\n");
    }
    setvbuf(stdin, NULL, _IONBF, 0);
    setenv("CLANKFORTH_DICTIONARY_KB", DICTIONARY_KB, 0);
    cfg.stack_size = FORTH_STACK_BYTES;
    cfg.inherit_cfg = true;   /* (the threads ClankForth starts from this one have the same) */
    cfg.thread_name = "clankforth";
    esp_pthread_set_cfg(&cfg);
    if (pthread_create(&thread, NULL, run, NULL) != 0) {
        printf("clankforth: no thread to run on\n");
        return;
    }
    pthread_join(thread, NULL);
}
