/* ClankForth's prompt on the board's console (the tool, src/tool.c: lines read from stdin, what they print on
 * stdout) - idf.py monitor is the terminal. */
#include "actors.h"
#include "forth.h"

#include "driver/uart.h"
#include "driver/uart_vfs.h"
#include "esp_netif.h"
#include "esp_pthread.h"
#include "sdkconfig.h"

#include <pthread.h>
#include <stdio.h>
#include <stdlib.h>

/* The C stack of every thread ClankForth runs on: the interpreter's, a node's (start-node), a worker's (files and
 * other work that blocks). ESP-IDF's own default is 3 KB - a FreeRTOS task's, far under what an interpreter needs
 * (the prelude loads in under 28 KB; a desktop gives each megabytes). */
#define FORTH_STACK_BYTES (64 * 1024)
#define DICTIONARY_MB "4"       /* the dictionary (the tool's CLANKFORTH_DICTIONARY_MB): of the board's 32 MB */
#define CONSOLE_RX_BYTES 1024   /* the console's driver: what is typed, kept till it is read */

static void bind(Forth *f) {
    forth_actors(f, 0);
    forth_system(f);
    forth_net(f);   /* (sockets, and the timers: after, every - and serve) */
    forth_set_slice(f, FORTH_SLICE_STEPS);
}

static void *run(void *arg) {
    static char name[] = "clankforth";
    char *argv[] = {name, NULL};

    (void)arg;
    forth_tool_main(1, argv, bind);
    return NULL;
}

void app_main(void) {
    esp_pthread_cfg_t cfg = esp_pthread_get_default_config();
    pthread_t thread;

#ifdef CONFIG_ESP_CONSOLE_UART
    /* (a read of stdin waits for a line only through the UART's driver: without it, it returns at once) */
    uart_driver_install(CONFIG_ESP_CONSOLE_UART_NUM, CONSOLE_RX_BYTES, 0, 0, NULL, 0);
    uart_vfs_dev_use_driver(CONFIG_ESP_CONSOLE_UART_NUM);
#endif
    esp_netif_init();   /* (lwIP started: forth_net's sockets are its - its own loop is woken through two of them) */
    setvbuf(stdin, NULL, _IONBF, 0);
    setenv("CLANKFORTH_DICTIONARY_MB", DICTIONARY_MB, 0);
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
