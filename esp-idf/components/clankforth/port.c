/* What ClankForth's sources ask of a system that ESP-IDF has no answer to, answered here - the whole of what the
 * port adds to them (esp-idf/components/clankforth/CMakeLists.txt). Three kinds:
 *   - C library functions ESP-IDF's has none of (it declares them, and links none);
 *   - a pool of processes (src/supervisor.c: as-nodes) - a chip has one program, so there is never a pool;
 *   - devices (src/devices.c's part): a serial port is a UART of the chip's; no terminal, no other programs. */
#include "forth_internal.h"

#include "driver/uart.h"
#include "driver/uart_vfs.h"

#include <errno.h>
#include <fcntl.h>
#include <signal.h>
#include <stdio.h>
#include <string.h>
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

int forth_pool_listen(long port, const char *host) {   /* (asked only of a pool's supervisor) */
    (void)port;
    (void)host;
    return ENOSYS;
}
void forth_pool_unlisten(long port) { (void)port; }

/* ---- devices (src/devices.c's part): a serial port is one of the chip's UARTs, read and written through
 * ESP-IDF's driver as a file the net loop polls. The console is the tool's, not a terminal to open; a chip starts no
 * programs. ---- */

#define SERIAL_RX_BYTES 4096   /* the driver's buffer: what came and the loop hasn't read yet */
#define SERIAL_PATH_BYTES 24

/* serial-open's path: "uart1" (its pins as the board's program set them - uart_set_pin - or the chip's own for it),
 * or "uart1:4,5" - its TX pin and its RX pin, by their GPIO numbers. 8 data bits, no parity, 1 stop bit, no flow
 * control - as a desktop's serial-open. */
intptr_t forth_serial_open(const char *path, long baud, int *plain, char *why) {
    uart_config_t config = {.baud_rate = (int)baud,
                            .data_bits = UART_DATA_8_BITS,
                            .parity = UART_PARITY_DISABLE,
                            .stop_bits = UART_STOP_BITS_1,
                            .flow_ctrl = UART_HW_FLOWCTRL_DISABLE,
                            .source_clk = UART_SCLK_DEFAULT};
    int port = -1, tx = UART_PIN_NO_CHANGE, rx = UART_PIN_NO_CHANGE, named = 0, pinned = 0, fd;
    char device[SERIAL_PATH_BYTES];

    if (sscanf(path, "uart%d%n", &port, &named) != 1 || port < 0 || port >= UART_NUM_MAX ||
        (path[named] != 0 && (sscanf(path + named, ":%d,%d%n", &tx, &rx, &pinned) != 2 || path[named + pinned] != 0))) {
        snprintf(why, FORTH_DEVICE_WHY, "a chip's port is uart<n> (0 to %d), or uart<n>:<tx pin>,<rx pin>",
                 UART_NUM_MAX - 1);
        return -1;
    }
    if (!uart_is_driver_installed(port) && uart_driver_install(port, SERIAL_RX_BYTES, 0, 0, NULL, 0) != ESP_OK) {
        snprintf(why, FORTH_DEVICE_WHY, "no driver for it");
        return -1;
    }
    if (uart_param_config(port, &config) != ESP_OK ||
        uart_set_pin(port, tx, rx, UART_PIN_NO_CHANGE, UART_PIN_NO_CHANGE) != ESP_OK) {
        snprintf(why, FORTH_DEVICE_WHY, "the chip won't have that speed or those pins");
        return -1;
    }
    uart_vfs_dev_use_driver(port);
    uart_vfs_dev_port_set_rx_line_endings(port, ESP_LINE_ENDINGS_LF);   /* (its bytes as they are: no line ending */
    uart_vfs_dev_port_set_tx_line_endings(port, ESP_LINE_ENDINGS_LF);   /*  made another) */
    snprintf(device, sizeof(device), "/dev/uart/%d", port);
    if ((fd = open(device, O_RDWR | O_NONBLOCK)) < 0) {
        snprintf(why, FORTH_DEVICE_WHY, "%s", strerror(errno));
        return -1;
    }
    *plain = 1;
    return fd;
}
#ifndef FORTH_ESPNOW   /* (CLANKFORTH_ESPNOW=OFF: a chip with no Wi-Fi of its own - espnow.c is the one that opens it) */
intptr_t forth_espnow_open(long channel, int *plain, char *why) {
    (void)channel;
    (void)plain;
    snprintf(why, FORTH_DEVICE_WHY, "ESP-NOW is not in this build (CLANKFORTH_ESPNOW=OFF: docs/small-devices.md)");
    return -1;
}
#endif
int forth_terminal_present(void) { return 0; }
intptr_t forth_terminal_open(int *plain, void (*wake)(void *ctx), void *ctx, char *why) {
    (void)plain;
    (void)wake;
    (void)ctx;
    snprintf(why, FORTH_DEVICE_WHY, "a chip has no terminal to open: its console is the prompt's");
    return -1;
}
void forth_terminal_closed(void) {}
int forth_terminal_resized(void) { return 0; }
int forth_terminal_size(int *rows, int *cols) {
    (void)rows;
    (void)cols;
    return 0;
}
intptr_t forth_program_open(const char *command, ForthProgram **p, void (*wake)(void *ctx), void *ctx, int *plain,
                            char *why) {
    (void)command;
    (void)p;
    (void)wake;
    (void)ctx;
    (void)plain;
    snprintf(why, FORTH_DEVICE_WHY, "a chip starts no programs");
    return -1;
}
int forth_program_ended(ForthProgram *p, int *status) {   /* (none was ever started) */
    (void)p;
    *status = 0;
    return 1;
}
void forth_program_kill(ForthProgram *p) { (void)p; }
void forth_program_let_go(ForthProgram *p) { (void)p; }
void forth_program_keep(ForthProgram *p) { (void)p; }
void forth_program_drop(ForthProgram *p) { (void)p; }

/* ---- the console's lines, for the tool's prompt. A chip's console is a UART: nothing shows what is typed, nothing
 * takes a key back - a terminal program on the other end sends each key as it is pressed. So here: each key shown
 * as it comes, backspace (or delete) taking the last character back, ^U the whole line, ^C letting the line go;
 * the keys that move a cursor (their escape sequences) are passed over - there is no editing in the middle. ---- */
#define KEY_BACKSPACE 0x08
#define KEY_DELETE 0x7f
#define KEY_ESCAPE 0x1b
#define KEY_LINE_BACK 0x15   /* ^U */
#define KEY_LET_GO 0x03      /* ^C */
#define UTF8_MORE(c) (((c) & 0xc0) == 0x80)   /* a byte of a character after its first */

static void console_say(const char *s) {
    fputs(s, stdout);
    fflush(stdout);
}
static size_t console_back(char *line, size_t len) {   /* the last character taken back, off the screen too */
    if (len == 0) {
        return 0;
    }
    while (len > 1 && UTF8_MORE((unsigned char)line[len - 1])) {
        len--;
    }
    console_say("\b \b");
    return len - 1;
}
int forth_console_session(void) { return 1; }   /* (bye ends the session: the program goes on, its prompt waiting) */
int forth_console_line(char *line, size_t n) {
    static int after_cr;   /* (the last line ended with a CR: an LF right after it is the same line's end) */
    size_t len = 0;
    int c, escaped = 0;

    if (n < 2) {
        return 0;
    }
    for (;;) {
        if ((c = fgetc(stdin)) == EOF) {
            if (len == 0) {
                return 0;
            }
            break;
        }
        if (c == '\n' && after_cr) {
            after_cr = 0;
            continue;
        }
        after_cr = 0;
        if (escaped) {   /* (ESC [ ... a letter: a cursor key's - or ESC and one key) */
            escaped = escaped == 1 && c == '[' ? 2 : escaped == 2 && (c < 0x40 || c > 0x7e) ? 2 : 0;
        } else if (c == '\r' || c == '\n') {
            after_cr = c == '\r';
            break;
        } else if (c == KEY_BACKSPACE || c == KEY_DELETE) {
            len = console_back(line, len);
        } else if (c == KEY_LINE_BACK) {
            while (len > 0) {
                len = console_back(line, len);
            }
        } else if (c == KEY_LET_GO) {
            console_say("^C");
            len = 0;
            break;
        } else if (c == KEY_ESCAPE) {
            escaped = 1;
        } else if ((c >= ' ' || c == '\t') && len < n - 2) {
            char shown[2] = {(char)c, 0};

            line[len++] = (char)c;
            console_say(shown);
        }
    }
    console_say("\n");
    line[len++] = '\n';
    line[len] = 0;
    return 1;
}
