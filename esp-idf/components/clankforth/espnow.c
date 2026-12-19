/* espnow-open's radio (net.c's word): ESP-NOW - an ESP32's Wi-Fi radio sending packets of 250 bytes at most to
 * every radio in reach on its channel, with no access point and no connection - as a stream net.c's loop watches.
 * The loop watches sockets, and ESP-NOW has none: so a pair of UDP sockets on lwIP's loopback stands between them.
 * What the radio hears (told on the Wi-Fi task) is sent into the pair as a datagram - a byte of its length, then
 * its bytes; what the Forth writes so is read by a small task here and sent to every radio (the broadcast address).
 * Nothing is encrypted or acknowledged here: what is sent is the program's to seal (the mesh's packets are).
 * One radio a chip: opened once, and it stays the program's - its socket is handed to a connection and, that one
 * let go, to the next (net.c does not close an ESP-NOW connection's socket). */
#include "forth_internal.h"

#include <fcntl.h>
#include <string.h>
#include <sys/socket.h>
#include <unistd.h>

#include "esp_event.h"
#include "esp_netif.h"
#include "esp_now.h"
#include "esp_wifi.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "lwip/inet.h"

#define FRAME_LENGTH 1                    /* a frame in the stream: a byte of its length ... */
#define FRAME_MAX (FRAME_LENGTH + ESP_NOW_MAX_DATA_LEN)   /* ... then as many bytes, ESP-NOW's 250 at most */
#define WRITTEN_MAX 1472                  /* a datagram of the Forth's writing: frames one after another */
#define SENDER_STACK 4096                 /* the sending task's stack: recv, and ESP-NOW's send */
#define SENDER_PRIORITY 5

static const uint8_t sEveryone[ESP_NOW_ETH_ALEN] = {0xff, 0xff, 0xff, 0xff, 0xff, 0xff};
static int sRadioEnd = -1;   /* the pair's end here: what is heard goes in, what is to be sent comes out */
static int sForthEnd = -1;   /* the pair's other end: what the Forth reads and writes - the radio's own, kept */
static int sRadio;           /* the Wi-Fi radio and ESP-NOW started */
static int sOpened;          /* the pair of sockets made, the sending task started */

/* a packet heard (the Wi-Fi task's call): into the pair, its length before it - or let go, if the Forth is behind */
static void heard(const esp_now_recv_info_t *from, const uint8_t *data, int n) {
    uint8_t frame[FRAME_MAX];

    (void)from;
    if (n <= 0 || n > ESP_NOW_MAX_DATA_LEN || sRadioEnd < 0) {
        return;
    }
    frame[0] = (uint8_t)n;
    memcpy(frame + FRAME_LENGTH, data, (size_t)n);
    (void)send(sRadioEnd, frame, (size_t)n + FRAME_LENGTH, MSG_DONTWAIT);
}
/* the sending task: each datagram the Forth wrote, its frames sent one by one (a frame cut short ends it) */
static void sender(void *arg) {
    uint8_t *written = arg;

    for (;;) {
        ssize_t n = recv(sRadioEnd, written, WRITTEN_MAX, 0);
        ssize_t at = 0;

        if (n < 0) {
            vTaskDelay(pdMS_TO_TICKS(100));   /* (a socket's hiccup: not a loop that spins) */
            continue;
        }
        while (at < n && written[at] > 0 && at + FRAME_LENGTH + written[at] <= n) {
            if (written[at] <= ESP_NOW_MAX_DATA_LEN) {
                (void)esp_now_send(sEveryone, written + at + FRAME_LENGTH, written[at]);
            }
            at += FRAME_LENGTH + written[at];
        }
    }
}
/* a UDP socket on the loopback, at a port of the system's choosing (*port) */
static int loopback_socket(struct sockaddr_in *at) {
    int s = socket(AF_INET, SOCK_DGRAM, 0);
    socklen_t len = sizeof(*at);

    memset(at, 0, sizeof(*at));
    at->sin_family = AF_INET;
    at->sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    if (s < 0 || bind(s, (struct sockaddr *)at, sizeof(*at)) != 0 ||
        getsockname(s, (struct sockaddr *)at, &len) != 0) {
        if (s >= 0) {
            close(s);
        }
        return -1;
    }
    return s;
}
/* the Wi-Fi radio on, as a station with no access point; ESP-NOW on it, every radio its peer. A program that has
 * started Wi-Fi itself keeps its own (its channel too, if it is connected: an access point's) */
static const char *radio_start(void) {
    wifi_init_config_t config = WIFI_INIT_CONFIG_DEFAULT();
    wifi_mode_t mode;
    esp_now_peer_info_t everyone = {.channel = 0, .ifidx = WIFI_IF_STA, .encrypt = false};
    esp_err_t e;

    (void)esp_netif_init();                       /* (each done already by a program with a network: no error) */
    (void)esp_event_loop_create_default();
    if (esp_wifi_get_mode(&mode) != ESP_OK) {     /* (Wi-Fi not started by the program: started here) */
        config.nvs_enable = 0;                    /* (nothing kept in flash: no access point's name to remember) */
        if (esp_wifi_init(&config) != ESP_OK || esp_wifi_set_storage(WIFI_STORAGE_RAM) != ESP_OK ||
            esp_wifi_set_mode(WIFI_MODE_STA) != ESP_OK || esp_wifi_start() != ESP_OK) {
            return "the Wi-Fi radio would not start";
        }
    }
    if ((e = esp_now_init()) != ESP_OK && e != ESP_ERR_ESPNOW_EXIST) {
        return "ESP-NOW would not start";
    }
    memcpy(everyone.peer_addr, sEveryone, ESP_NOW_ETH_ALEN);
    if (!esp_now_is_peer_exist(sEveryone) && esp_now_add_peer(&everyone) != ESP_OK) {
        return "ESP-NOW would not take the broadcast address as a peer";
    }
    if (esp_now_register_recv_cb(heard) != ESP_OK) {
        return "ESP-NOW would not say what it hears";
    }
    return NULL;
}
/* the radio on that channel. Where it would not be, that is said: drones on other channels hear nothing of each
 * other, and nothing said of it - an access point's channel holds the radio while the chip is joined to it */
static const char *radio_channel(long channel) {
    if (esp_wifi_set_channel((uint8_t)channel, WIFI_SECOND_CHAN_NONE) != ESP_OK) {
        return "the Wi-Fi channel would not be set (an access point holds it?)";
    }
    return NULL;
}
/* The radio is the chip's and stays so: started once. Its socket goes to a connection and, that one let go, to
 * the next (net.c keeps it: an ESP-NOW connection's socket is not closed with it, and it says who may have it -
 * one at a time). So a drone whose link actor is started again has its radio, where it had none for the rest of
 * the program. What was heard while nothing listened waits in the socket: it comes to the next one, as a radio's
 * packets do. The channel is asked for each time: a reopen may name another, and one that would not be set is an
 * error - not a radio quietly on the access point's channel. */
intptr_t forth_espnow_open(long channel, int *plain, char *why) {
    const char *failed;

    *plain = 0;   /* (a socket) */
    if (!sRadio) {   /* (the first time: the radio; after that it is the program's) */
        if ((failed = radio_start()) != NULL) {
            snprintf(why, FORTH_DEVICE_WHY, "%s", failed);
            return -1;
        }
        sRadio = 1;
    }
    if ((failed = radio_channel(channel)) != NULL) {
        snprintf(why, FORTH_DEVICE_WHY, "%s", failed);
        return -1;
    }
    if (!sOpened) {   /* (the first time: the pair of sockets, and the task that sends) */
        struct sockaddr_in forth_at, radio_at;
        int forth_end = -1, radio_end = -1;
        uint8_t *written;

        if ((forth_end = loopback_socket(&forth_at)) < 0 || (radio_end = loopback_socket(&radio_at)) < 0 ||
            connect(forth_end, (struct sockaddr *)&radio_at, sizeof(radio_at)) != 0 ||
            connect(radio_end, (struct sockaddr *)&forth_at, sizeof(forth_at)) != 0 ||
            (written = malloc(WRITTEN_MAX)) == NULL) {
            if (forth_end >= 0) {
                close(forth_end);
            }
            if (radio_end >= 0) {
                close(radio_end);
            }
            snprintf(why, FORTH_DEVICE_WHY, "no loopback sockets for it (lwIP's loopback off? no memory?)");
            return -1;
        }
        sRadioEnd = radio_end;
        if (xTaskCreate(sender, "espnow", SENDER_STACK, written, SENDER_PRIORITY, NULL) != pdPASS) {
            sRadioEnd = -1;
            close(forth_end);
            close(radio_end);
            free(written);
            snprintf(why, FORTH_DEVICE_WHY, "no memory for the sending task");
            return -1;
        }
        sForthEnd = forth_end;
        /* (the loop reads a connection's socket till it would wait - net.c's read_all - so it must not block:
         * a packet heard and the socket drained, the next read waits for ever otherwise. The sender task's own
         * end stays as it is: it waits there for what the Forth writes.) */
        (void)fcntl(forth_end, F_SETFL, fcntl(forth_end, F_GETFL, 0) | O_NONBLOCK);
        sOpened = 1;
    }
    return sForthEnd;
}
