/* Devices: a serial port, the program's terminal, another program - each opened as a stream the net loop watches, an
 * actor's as a connection is (net.c's serial-open, terminal-open, program-open). This file is the system's half: how
 * each is opened, and how it is let go.
 *
 * On Linux the loop watches each as it is: a serial port's or the terminal's descriptor (read and written, epoll
 * waiting on it), a program's socket pair (its standard input, output and errors). On Windows the completion port
 * waits only for sockets, so each is a loopback socket pair whose other end two threads of the device's pump: one
 * reads the device and sends what comes, one takes what is sent and writes it to the device. Either way the loop sees
 * a socket or a descriptor, and the words and messages are a connection's. */
#include "forth_internal.h"

#include <errno.h>
#include <pthread.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifdef _WIN32
#ifndef _WIN32_WINNT
#define _WIN32_WINNT 0x0600
#endif
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#else
#include <fcntl.h>
#include <signal.h>
#include <sys/ioctl.h>
#include <sys/socket.h>
#include <sys/syscall.h>
#include <sys/wait.h>
#include <termios.h>
#include <unistd.h>
#endif

#define WHY_BYTES FORTH_DEVICE_WHY
#define CHILD_FDS_MAX 65536     /* a program started: the descriptors past its three closed, up to this (no close_range) */
#define CHILD_EXEC_FAILED 127   /* a program that couldn't be started: the shell's own status for it */

/* ---- a program: started, ended, its status - the reaper thread's to say, the loop's to ask ---- */

struct ForthProgram {
    pthread_mutex_t lock;
    int refs;               /* the loop's, its connection's, the reaper's: freed by the last */
    int ended, status;
    void (*wake)(void *ctx);   /* told as it ends (the loop's wake - NULL once the loop has let it go) */
    void *ctx;
#ifdef _WIN32
    HANDLE process;
    HANDLE job;             /* the program and what it starts: ended together (and as this program ends) */
#else
    pid_t pid;
#endif
};

static void program_release(ForthProgram *p) {
    int last;

    pthread_mutex_lock(&p->lock);
    last = --p->refs == 0;
    pthread_mutex_unlock(&p->lock);
    if (last) {
#ifdef _WIN32
        CloseHandle(p->process);
        if (p->job != NULL) {
            CloseHandle(p->job);
        }
#endif
        pthread_mutex_destroy(&p->lock);
        free(p);
    }
}

/* (the reaper's) it has ended with this status: said, the loop woken */
static void program_ended(ForthProgram *p, int status) {
    pthread_mutex_lock(&p->lock);
    p->ended = 1;
    p->status = status;
    if (p->wake != NULL) {
        p->wake(p->ctx);
    }
    pthread_mutex_unlock(&p->lock);
}

int forth_program_ended(ForthProgram *p, int *status) {
    int ended;

    pthread_mutex_lock(&p->lock);
    ended = p->ended;
    *status = p->status;
    pthread_mutex_unlock(&p->lock);
    return ended;
}

void forth_program_keep(ForthProgram *p) {
    pthread_mutex_lock(&p->lock);
    p->refs++;
    pthread_mutex_unlock(&p->lock);
}

void forth_program_drop(ForthProgram *p) { program_release(p); }

void forth_program_let_go(ForthProgram *p) {
    pthread_mutex_lock(&p->lock);
    p->wake = NULL;   /* (the loop gone or done with it: nobody to wake) */
    pthread_mutex_unlock(&p->lock);
    program_release(p);
}

static ForthProgram *program_new(void (*wake)(void *ctx), void *ctx) {
    ForthProgram *p = calloc(1, sizeof(ForthProgram));

    if (p != NULL) {
        pthread_mutex_init(&p->lock, NULL);
        p->refs = 2;   /* (the loop's, the reaper's) */
        p->wake = wake;
        p->ctx = ctx;
    }
    return p;
}

#ifdef _WIN32

/* ---- Windows: a device's pump - a loopback socket pair, the loop's end one connection, the other two threads' ---- */

enum { PUMP_PIPE, PUMP_SERIAL, PUMP_CONSOLE };

#define PUMP_CHUNK 4096
#define PUMP_LOOK_MS 100        /* a serial port's read, a look at the console: given up so often to see if stopped */
#define CONSOLE_EVENTS 64       /* the console's input records read at once */

typedef struct Pump {
    int kind;               /* PUMP_* */
    HANDLE in, out;         /* what is read, what is written (a serial port's: the same handle) */
    SOCKET s;               /* the pump's end of the pair (blocking) */
    volatile LONG stop;     /* the loop's end closed: the reader stops at its next look */
    volatile LONG refs;     /* the two threads: the last lets it all go */
    DWORD console_was;      /* the console's input mode, out's (PUMP_CONSOLE: put back as it ends) */
    DWORD output_was;
    WCHAR high;             /* a surrogate pair's first half, waiting for its second (the console's keys) */
} Pump;

static int loopback_pair(SOCKET s[2]) {   /* s[0] the loop's (non-blocking), s[1] the pump's */
    struct sockaddr_in a;
    int len = sizeof(a);
    u_long on = 1;
    SOCKET l = socket(AF_INET, SOCK_STREAM, 0);

    s[0] = s[1] = INVALID_SOCKET;
    memset(&a, 0, sizeof(a));
    a.sin_family = AF_INET;
    a.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    if (l == INVALID_SOCKET || bind(l, (struct sockaddr *)&a, sizeof(a)) != 0 || listen(l, 1) != 0 ||
        getsockname(l, (struct sockaddr *)&a, &len) != 0 || (s[0] = socket(AF_INET, SOCK_STREAM, 0)) == INVALID_SOCKET ||
        connect(s[0], (struct sockaddr *)&a, sizeof(a)) != 0 || (s[1] = accept(l, NULL, NULL)) == INVALID_SOCKET) {
        if (s[0] != INVALID_SOCKET) {
            closesocket(s[0]);
        }
        if (l != INVALID_SOCKET) {
            closesocket(l);
        }
        s[0] = INVALID_SOCKET;
        return -1;
    }
    closesocket(l);
    ioctlsocket(s[0], FIONBIO, &on);
    return 0;
}

static void pump_release(Pump *p) {
    if (InterlockedDecrement(&p->refs) > 0) {
        return;
    }
    if (p->kind == PUMP_CONSOLE) {
        SetConsoleMode(p->in, p->console_was);
        SetConsoleMode(p->out, p->output_was);
    }
    if (p->in != INVALID_HANDLE_VALUE) {
        CloseHandle(p->in);
    }
    if (p->out != INVALID_HANDLE_VALUE && p->out != p->in) {
        CloseHandle(p->out);
    }
    closesocket(p->s);
    free(p);
}

static int send_all(SOCKET s, const char *b, size_t n) {
    while (n > 0) {
        int sent = send(s, b, (int)n, 0);

        if (sent <= 0) {
            return 0;
        }
        b += sent;
        n -= (size_t)sent;
    }
    return 1;
}

/* a key's character as UTF-8 into b (the console says UTF-16): its bytes, 0 for half a pair */
static int key_utf8(Pump *p, WCHAR c, char *b) {
    unsigned long u = c;

    if (c >= 0xD800 && c < 0xDC00) {
        p->high = c;
        return 0;
    }
    if (c >= 0xDC00 && c < 0xE000) {
        if (p->high == 0) {
            return 0;
        }
        u = 0x10000 + (((unsigned long)p->high - 0xD800) << 10) + (c - 0xDC00);
        p->high = 0;
    }
    if (u < 0x80) {
        b[0] = (char)u;
        return 1;
    }
    if (u < 0x800) {
        b[0] = (char)(0xC0 | u >> 6);
        b[1] = (char)(0x80 | (u & 0x3F));
        return 2;
    }
    if (u < 0x10000) {
        b[0] = (char)(0xE0 | u >> 12);
        b[1] = (char)(0x80 | (u >> 6 & 0x3F));
        b[2] = (char)(0x80 | (u & 0x3F));
        return 3;
    }
    b[0] = (char)(0xF0 | u >> 18);
    b[1] = (char)(0x80 | (u >> 12 & 0x3F));
    b[2] = (char)(0x80 | (u >> 6 & 0x3F));
    b[3] = (char)(0x80 | (u & 0x3F));
    return 4;
}

static void terminal_note_resized(void);

/* the console's keys, as a terminal's bytes (its input asked for VT sequences: an arrow is ESC [ A), the size changed
 * noted: so many bytes in b, -1 the console is gone */
static int console_read(Pump *p, char *b, size_t room) {
    INPUT_RECORD ev[CONSOLE_EVENTS];
    DWORD got = 0, i;
    size_t n = 0;

    if (WaitForSingleObject(p->in, PUMP_LOOK_MS) != WAIT_OBJECT_0) {
        return 0;
    }
    if (!ReadConsoleInputW(p->in, ev, room / 4 < CONSOLE_EVENTS ? (DWORD)(room / 4) : CONSOLE_EVENTS, &got)) {
        return -1;
    }
    for (i = 0; i < got; i++) {
        if (ev[i].EventType == KEY_EVENT && ev[i].Event.KeyEvent.bKeyDown && ev[i].Event.KeyEvent.uChar.UnicodeChar) {
            n += (size_t)key_utf8(p, ev[i].Event.KeyEvent.uChar.UnicodeChar, b + n);
        } else if (ev[i].EventType == WINDOW_BUFFER_SIZE_EVENT) {
            terminal_note_resized();
        }
    }
    return (int)n;
}

static DWORD WINAPI pump_reader(LPVOID arg) {   /* the device's bytes, sent to the loop's end */
    Pump *p = arg;
    char b[PUMP_CHUNK];

    while (!p->stop) {
        DWORD got = 0;

        if (p->kind == PUMP_CONSOLE) {
            int n = console_read(p, b, sizeof(b));

            if (n < 0) {
                break;
            }
            got = (DWORD)n;
        } else if (!ReadFile(p->in, b, sizeof(b), &got, NULL)) {
            break;   /* (a program ended: its pipe broken; a port unplugged) */
        } else if (got == 0 && p->kind == PUMP_PIPE) {
            break;
        }
        if (got > 0 && !send_all(p->s, b, got)) {
            break;
        }
    }
    shutdown(p->s, SD_SEND);   /* (the loop's end told: net-closed) */
    pump_release(p);
    return 0;
}

static DWORD WINAPI pump_writer(LPVOID arg) {   /* what the loop's end sends, written to the device */
    Pump *p = arg;
    char b[PUMP_CHUNK];

    for (;;) {
        int got = recv(p->s, b, sizeof(b), 0);
        DWORD put;
        char *at = b;

        if (got <= 0) {
            break;
        }
        while (got > 0 && WriteFile(p->out, at, (DWORD)got, &put, NULL) && put > 0) {
            at += put;
            got -= (int)put;
        }
    }
    if (p->kind == PUMP_PIPE) {   /* (the program's input ends: it reads its end - its output read on till its own
                                   * end, or its kill as the connection is let go: net-shut ends only its input) */
        CloseHandle(p->out);
        p->out = INVALID_HANDLE_VALUE;
    } else {
        InterlockedExchange(&p->stop, 1);   /* (a port's, the console's: the reader stops at its next look) */
    }
    pump_release(p);
    return 0;
}

/* the pump started on a device's handles: the loop's end of its pair (INVALID_SOCKET, and why, if it can't be) */
static intptr_t pump_start(int kind, HANDLE in, HANDLE out, char *why) {
    SOCKET s[2];
    Pump *p = calloc(1, sizeof(Pump));
    HANDLE r, w;

    if (p == NULL || loopback_pair(s) != 0) {   /* (the device's handles let go: it is not opened) */
        snprintf(why, WHY_BYTES, "no socket pair for it");
        free(p);
        CloseHandle(in);
        if (out != in) {
            CloseHandle(out);
        }
        return -1;
    }
    p->kind = kind;
    p->in = in;
    p->out = out;
    p->s = s[1];
    p->refs = 2;
    if (kind == PUMP_CONSOLE) {
        GetConsoleMode(in, &p->console_was);
        GetConsoleMode(out, &p->output_was);
        SetConsoleMode(in, ENABLE_VIRTUAL_TERMINAL_INPUT | ENABLE_WINDOW_INPUT);
        SetConsoleMode(out, p->output_was | ENABLE_PROCESSED_OUTPUT | ENABLE_VIRTUAL_TERMINAL_PROCESSING);
    }
    r = CreateThread(NULL, 0, pump_reader, p, 0, NULL);
    if (r == NULL) {
        p->refs = 1;
        closesocket(s[0]);
        pump_release(p);
        snprintf(why, WHY_BYTES, "no thread for it");
        return -1;
    }
    CloseHandle(r);
    w = CreateThread(NULL, 0, pump_writer, p, 0, NULL);
    if (w == NULL) {
        InterlockedExchange(&p->stop, 1);
        pump_release(p);
        closesocket(s[0]);   /* (the reader, its send failing, ends) */
        snprintf(why, WHY_BYTES, "no thread for it");
        return -1;
    }
    CloseHandle(w);
    return (intptr_t)s[0];
}

static void windows_why(char *why, const char *what) {
    snprintf(why, WHY_BYTES, "%s (error %lu)", what, (unsigned long)GetLastError());
}

intptr_t forth_serial_open(const char *path, long baud, int *plain, char *why) {
    char name[WHY_BYTES];
    HANDLE h;
    DCB dcb;
    COMMTIMEOUTS t;

    *plain = 0;
    snprintf(name, sizeof(name), "%s%s", strncmp(path, "\\\\.\\", 4) == 0 ? "" : "\\\\.\\", path);   /* (COM10 on) */
    h = CreateFileA(name, GENERIC_READ | GENERIC_WRITE, 0, NULL, OPEN_EXISTING, 0, NULL);
    if (h == INVALID_HANDLE_VALUE) {
        windows_why(why, "can't open it");
        return -1;
    }
    memset(&dcb, 0, sizeof(dcb));
    dcb.DCBlength = sizeof(dcb);
    if (!GetCommState(h, &dcb)) {
        windows_why(why, "not a serial port");
        CloseHandle(h);
        return -1;
    }
    dcb.BaudRate = (DWORD)baud;
    dcb.ByteSize = 8;
    dcb.Parity = NOPARITY;
    dcb.StopBits = ONESTOPBIT;
    dcb.fBinary = TRUE;
    dcb.fParity = FALSE;
    dcb.fOutxCtsFlow = dcb.fOutxDsrFlow = FALSE;
    dcb.fDtrControl = DTR_CONTROL_ENABLE;
    dcb.fRtsControl = RTS_CONTROL_ENABLE;
    dcb.fOutX = dcb.fInX = FALSE;
    memset(&t, 0, sizeof(t));
    t.ReadIntervalTimeout = MAXDWORD;   /* (a read: what has come, as soon as a byte has, or nothing in PUMP_LOOK_MS) */
    t.ReadTotalTimeoutMultiplier = MAXDWORD;
    t.ReadTotalTimeoutConstant = PUMP_LOOK_MS;
    if (!SetCommState(h, &dcb) || !SetCommTimeouts(h, &t)) {
        windows_why(why, "its speed not taken");
        CloseHandle(h);
        return -1;
    }
    return pump_start(PUMP_SERIAL, h, h, why);
}

/* ---- the terminal (the console) ---- */

static volatile LONG sTerminalOpen, sResized;
static void (*volatile sResizeWake)(void *ctx);
static void *volatile sResizeCtx;

static void terminal_note_resized(void) {
    void (*wake)(void *ctx) = sResizeWake;

    InterlockedExchange(&sResized, 1);
    if (wake != NULL) {
        wake(sResizeCtx);
    }
}

int forth_terminal_present(void) {
    HANDLE h = CreateFileA("CONIN$", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL,
                           OPEN_EXISTING, 0, NULL);
    DWORD mode;
    int there = h != INVALID_HANDLE_VALUE && GetConsoleMode(h, &mode);

    if (h != INVALID_HANDLE_VALUE) {
        CloseHandle(h);
    }
    return there;
}

intptr_t forth_terminal_open(int *plain, void (*wake)(void *ctx), void *ctx, char *why) {
    HANDLE in, out;
    intptr_t s;

    *plain = 0;
    if (InterlockedCompareExchange(&sTerminalOpen, 1, 0) != 0) {
        snprintf(why, WHY_BYTES, "the terminal is open already");
        return -1;
    }
    in = CreateFileA("CONIN$", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL, OPEN_EXISTING,
                     0, NULL);
    out = CreateFileA("CONOUT$", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL, OPEN_EXISTING,
                      0, NULL);
    if (in == INVALID_HANDLE_VALUE || out == INVALID_HANDLE_VALUE) {
        windows_why(why, "no console");
        if (in != INVALID_HANDLE_VALUE) {
            CloseHandle(in);
        }
        if (out != INVALID_HANDLE_VALUE) {
            CloseHandle(out);
        }
        InterlockedExchange(&sTerminalOpen, 0);
        return -1;
    }
    sResizeCtx = ctx;
    sResizeWake = wake;
    s = pump_start(PUMP_CONSOLE, in, out, why);
    if (s < 0) {
        sResizeWake = NULL;
        InterlockedExchange(&sTerminalOpen, 0);
    }
    return s;
}

void forth_terminal_closed(void) {   /* (its pump puts the console's modes back as it ends) */
    sResizeWake = NULL;
    InterlockedExchange(&sTerminalOpen, 0);
}

int forth_terminal_resized(void) { return InterlockedExchange(&sResized, 0) != 0; }

int forth_terminal_size(int *rows, int *cols) {
    CONSOLE_SCREEN_BUFFER_INFO info;
    HANDLE out = CreateFileA("CONOUT$", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL,
                             OPEN_EXISTING, 0, NULL);
    int ok = out != INVALID_HANDLE_VALUE && GetConsoleScreenBufferInfo(out, &info);

    if (out != INVALID_HANDLE_VALUE) {
        CloseHandle(out);
    }
    if (!ok) {
        return 0;
    }
    *rows = info.srWindow.Bottom - info.srWindow.Top + 1;
    *cols = info.srWindow.Right - info.srWindow.Left + 1;
    return 1;
}

/* ---- another program ---- */

static DWORD WINAPI program_reaper(LPVOID arg) {
    ForthProgram *p = arg;
    DWORD code = (DWORD)-1;

    WaitForSingleObject(p->process, INFINITE);
    GetExitCodeProcess(p->process, &code);
    program_ended(p, (int)code);
    program_release(p);
    return 0;
}

void forth_program_kill(ForthProgram *p) {
    pthread_mutex_lock(&p->lock);
    if (!p->ended) {
        TerminateJobObject(p->job, 1);
    }
    pthread_mutex_unlock(&p->lock);
}

intptr_t forth_program_open(const char *command, ForthProgram **out, void (*wake)(void *ctx), void *ctx, int *plain,
                            char *why) {
    SECURITY_ATTRIBUTES sa = {sizeof(sa), NULL, TRUE};
    HANDLE in_r = NULL, in_w = NULL, out_r = NULL, out_w = NULL, reaper, job = NULL;
    JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits;
    STARTUPINFOEXA si;
    PROCESS_INFORMATION pi;
    HANDLE inherited[2];
    SIZE_T list_bytes = 0;
    LPPROC_THREAD_ATTRIBUTE_LIST list = NULL;
    int listed = 0;
    size_t n = strlen(command);
    char *line = malloc(n + sizeof("cmd.exe /s /c \"\""));
    ForthProgram *p;
    intptr_t s;

    *plain = 0;
    *out = NULL;
    if (line == NULL || !CreatePipe(&in_r, &in_w, &sa, 0) || !CreatePipe(&out_r, &out_w, &sa, 0)) {
        windows_why(why, "no pipes for it");
        goto failed;
    }
    SetHandleInformation(in_w, HANDLE_FLAG_INHERIT, 0);   /* (the program's ends inherited, ours not) */
    SetHandleInformation(out_r, HANDLE_FLAG_INHERIT, 0);
    sprintf(line, "cmd.exe /s /c \"%s\"", command);   /* (as `shell` runs one: its quotes its own) */
    memset(&si, 0, sizeof(si));
    si.StartupInfo.cb = sizeof(si);
    si.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
    si.StartupInfo.hStdInput = in_r;
    si.StartupInfo.hStdOutput = out_w;
    si.StartupInfo.hStdError = out_w;
    /* (its two ends the only handles it inherits: not the sockets - a listener's port kept by it as long as it ran) */
    inherited[0] = in_r;
    inherited[1] = out_w;
    InitializeProcThreadAttributeList(NULL, 1, 0, &list_bytes);
    if ((list = malloc(list_bytes)) == NULL || !(listed = InitializeProcThreadAttributeList(list, 1, 0, &list_bytes)) ||
        !UpdateProcThreadAttribute(list, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, inherited, sizeof(inherited), NULL,
                                   NULL)) {
        windows_why(why, "its handles not listed");
        goto failed;
    }
    si.lpAttributeList = list;
    if ((job = CreateJobObjectA(NULL, NULL)) == NULL) {
        windows_why(why, "no job object for it");
        goto failed;
    }
    memset(&limits, 0, sizeof(limits));
    limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;   /* (this program gone: it too) */
    SetInformationJobObject(job, JobObjectExtendedLimitInformation, &limits, sizeof(limits));
    /* (started held, put in its job, then let go: nothing it starts is outside the job) */
    if (!CreateProcessA(NULL, line, NULL, NULL, TRUE, CREATE_NO_WINDOW | CREATE_SUSPENDED | EXTENDED_STARTUPINFO_PRESENT,
                        NULL, NULL, &si.StartupInfo, &pi)) {
        windows_why(why, "can't start it");
        goto failed;
    }
    AssignProcessToJobObject(job, pi.hProcess);
    ResumeThread(pi.hThread);
    DeleteProcThreadAttributeList(list);
    free(list);
    list = NULL;
    free(line);
    line = NULL;
    CloseHandle(pi.hThread);
    CloseHandle(in_r);
    CloseHandle(out_w);
    in_r = out_w = NULL;
    if ((p = program_new(wake, ctx)) == NULL) {
        TerminateJobObject(job, 1);
        CloseHandle(pi.hProcess);
        snprintf(why, WHY_BYTES, "out of memory");
        goto failed;
    }
    p->process = pi.hProcess;
    p->job = job;
    job = NULL;
    if ((s = pump_start(PUMP_PIPE, out_r, in_w, why)) < 0) {   /* (its handles let go, whatever comes) */
        TerminateJobObject(p->job, 1);
    }
    if ((reaper = CreateThread(NULL, 0, program_reaper, p, 0, NULL)) == NULL) {
        TerminateProcess(pi.hProcess, 1);
        WaitForSingleObject(pi.hProcess, INFINITE);
        program_ended(p, -1);
        program_release(p);
    } else {
        CloseHandle(reaper);
    }
    if (s < 0) {
        forth_program_let_go(p);
        return -1;
    }
    *out = p;
    return s;

failed:
    if (listed) {
        DeleteProcThreadAttributeList(list);
    }
    free(list);
    free(line);
    if (job != NULL) {
        CloseHandle(job);
    }
    if (in_r != NULL) {
        CloseHandle(in_r);
    }
    if (in_w != NULL) {
        CloseHandle(in_w);
    }
    if (out_r != NULL) {
        CloseHandle(out_r);
    }
    if (out_w != NULL) {
        CloseHandle(out_w);
    }
    return -1;
}

#else

/* ---- Linux: the descriptors themselves ---- */

static speed_t baud_speed(long baud) {   /* (0: none the system has) */
    static const struct {
        long baud;
        speed_t speed;
    } speeds[] = {
        {1200, B1200},     {2400, B2400},       {4800, B4800},       {9600, B9600},       {19200, B19200},
        {38400, B38400},   {57600, B57600},     {115200, B115200},   {230400, B230400},   {460800, B460800},
        {500000, B500000}, {576000, B576000},   {921600, B921600},   {1000000, B1000000}, {1152000, B1152000},
        {1500000, B1500000}, {2000000, B2000000}, {3000000, B3000000}, {4000000, B4000000},
    };
    size_t i;

    for (i = 0; i < sizeof(speeds) / sizeof(speeds[0]); i++) {
        if (speeds[i].baud == baud) {
            return speeds[i].speed;
        }
    }
    return 0;
}

/* raw: each byte as it comes, nothing done to it - and read() with nothing there says EAGAIN, not 0 (VMIN 1: 0 is an
 * end, as a socket's) */
static void raw_mode(struct termios *t) {
    cfmakeraw(t);
    t->c_cc[VMIN] = 1;
    t->c_cc[VTIME] = 0;
}

intptr_t forth_serial_open(const char *path, long baud, int *plain, char *why) {
    speed_t speed = baud_speed(baud);
    struct termios t;
    int fd;

    *plain = 1;
    if (speed == 0) {
        snprintf(why, WHY_BYTES, "no speed of %ld baud", baud);
        return -1;
    }
    if ((fd = open(path, O_RDWR | O_NOCTTY | O_NONBLOCK | O_CLOEXEC)) < 0) {
        snprintf(why, WHY_BYTES, "%s", strerror(errno));
        return -1;
    }
    if (tcgetattr(fd, &t) != 0) {
        snprintf(why, WHY_BYTES, "not a serial port (%s)", strerror(errno));
        close(fd);
        return -1;
    }
    raw_mode(&t);
    t.c_cflag |= CLOCAL | CREAD;   /* (no modem's lines to wait for; reading on) */
    t.c_cflag &= ~(tcflag_t)(CSTOPB | CRTSCTS);
    cfsetispeed(&t, speed);
    cfsetospeed(&t, speed);
    if (tcsetattr(fd, TCSANOW, &t) != 0) {
        snprintf(why, WHY_BYTES, "its settings not taken (%s)", strerror(errno));
        close(fd);
        return -1;
    }
    tcflush(fd, TCIFLUSH);   /* (what came before it was opened is no one's) */
    return fd;
}

/* ---- the terminal: /dev/tty, raw - put back as it is closed, and as the program ends ---- */

static pthread_mutex_t sTerminalLock = PTHREAD_MUTEX_INITIALIZER;
static int sTerminalFd = -1;
static struct termios sTerminalWas;
static struct sigaction sWinchWas;
static volatile sig_atomic_t sResized;
static void (*volatile sResizeWake)(void *ctx);   /* the loop's wake, as the size changes (a byte written: safe in
                                                    * a signal's handler) */
static void *volatile sResizeCtx;
static int sAtExit;

static void on_winch(int sig) {
    int was = errno;
    void (*wake)(void *ctx) = sResizeWake;

    (void)sig;
    sResized = 1;
    if (wake != NULL) {
        wake(sResizeCtx);
    }
    errno = was;
}

static void terminal_put_back(void) {
    pthread_mutex_lock(&sTerminalLock);
    if (sTerminalFd >= 0) {
        tcsetattr(sTerminalFd, TCSAFLUSH, &sTerminalWas);
        sigaction(SIGWINCH, &sWinchWas, NULL);
        sResizeWake = NULL;
        sTerminalFd = -1;   /* (the descriptor is the connection's: closed with it) */
    }
    pthread_mutex_unlock(&sTerminalLock);
}

int forth_terminal_present(void) {
    int fd = open("/dev/tty", O_RDWR | O_NOCTTY | O_CLOEXEC);

    if (fd < 0) {
        return 0;
    }
    close(fd);
    return 1;
}

intptr_t forth_terminal_open(int *plain, void (*wake)(void *ctx), void *ctx, char *why) {
    struct termios t;
    struct sigaction sa;
    int fd;

    *plain = 1;
    pthread_mutex_lock(&sTerminalLock);
    if (sTerminalFd >= 0) {
        pthread_mutex_unlock(&sTerminalLock);
        snprintf(why, WHY_BYTES, "the terminal is open already");
        return -1;
    }
    if ((fd = open("/dev/tty", O_RDWR | O_NOCTTY | O_NONBLOCK | O_CLOEXEC)) < 0 || tcgetattr(fd, &sTerminalWas) != 0) {
        snprintf(why, WHY_BYTES, "no terminal (%s)", strerror(errno));
        if (fd >= 0) {
            close(fd);
        }
        pthread_mutex_unlock(&sTerminalLock);
        return -1;
    }
    t = sTerminalWas;
    raw_mode(&t);
    t.c_oflag |= OPOST | ONLCR;   /* (a new line written is one: what other words print still lines up) */
    if (tcsetattr(fd, TCSANOW, &t) != 0) {
        snprintf(why, WHY_BYTES, "its settings not taken (%s)", strerror(errno));
        close(fd);
        pthread_mutex_unlock(&sTerminalLock);
        return -1;
    }
    sTerminalFd = fd;
    sResizeCtx = ctx;
    sResizeWake = wake;
    sResized = 0;
    memset(&sa, 0, sizeof(sa));
    sa.sa_handler = on_winch;
    sa.sa_flags = SA_RESTART;
    sigemptyset(&sa.sa_mask);
    sigaction(SIGWINCH, &sa, &sWinchWas);
    if (!sAtExit) {
        sAtExit = 1;
        atexit(terminal_put_back);   /* (a program that ends with it open leaves no raw terminal behind) */
    }
    pthread_mutex_unlock(&sTerminalLock);
    return fd;
}

void forth_terminal_closed(void) { terminal_put_back(); }

int forth_terminal_resized(void) { return __atomic_exchange_n(&sResized, 0, __ATOMIC_SEQ_CST) != 0; }   /* (one at
                                                                * once: a resize between a read and a clear not lost) */

int forth_terminal_size(int *rows, int *cols) {
    struct winsize ws;
    int fd = open("/dev/tty", O_RDWR | O_NOCTTY | O_CLOEXEC), ok;

    if (fd < 0) {
        return 0;
    }
    ok = ioctl(fd, TIOCGWINSZ, &ws) == 0 && ws.ws_row > 0 && ws.ws_col > 0;
    close(fd);
    if (ok) {
        *rows = ws.ws_row;
        *cols = ws.ws_col;
    }
    return ok;
}

/* ---- another program: a socket pair its input, output and errors ---- */

static void *program_reaper(void *arg) {
    ForthProgram *p = arg;
    siginfo_t info;
    int status = -1;

    memset(&info, 0, sizeof(info));
    /* waited for without reaping it first: till it is said ended (under the lock), a kill can't reach another program
     * given its number */
    while (waitid(P_PID, (id_t)p->pid, &info, WEXITED | WNOWAIT) != 0 && errno == EINTR) {
    }
    if (info.si_code == CLD_EXITED) {
        status = info.si_status;
    }
    program_ended(p, status);
    while (waitpid(p->pid, NULL, 0) < 0 && errno == EINTR) {
    }
    program_release(p);
    return NULL;
}

void forth_program_kill(ForthProgram *p) {
    pthread_mutex_lock(&p->lock);
    if (!p->ended) {
        kill(-p->pid, SIGTERM);   /* (its group: a shell's command, and what that started) */
    }
    pthread_mutex_unlock(&p->lock);
}

/* (the child's, between fork and exec: only what is safe there) */
static void child_start(int fd, char *const argv[]) {
    sigset_t none;
    int i;

    setpgid(0, 0);   /* (a group of its own: what it starts is ended with it, and the terminal's Ctrl-C isn't its) */
    dup2(fd, 0);
    dup2(fd, 1);
    dup2(fd, 2);
#ifdef SYS_close_range
    if (syscall(SYS_close_range, 3u, ~0u, 0u) != 0)
#endif
    {
        for (i = 3; i < CHILD_FDS_MAX; i++) {
            close(i);
        }
    }
    signal(SIGPIPE, SIG_DFL);   /* (the program's own signals, not what this one set) */
    signal(SIGINT, SIG_DFL);
    signal(SIGTERM, SIG_DFL);
    sigemptyset(&none);
    sigprocmask(SIG_SETMASK, &none, NULL);
    execv("/bin/sh", argv);
    _exit(CHILD_EXEC_FAILED);
}

intptr_t forth_program_open(const char *command, ForthProgram **out, void (*wake)(void *ctx), void *ctx, int *plain,
                            char *why) {
    char *argv[] = {"sh", "-c", (char *)command, NULL};
    int sv[2];
    pid_t pid;
    pthread_t reaper;
    ForthProgram *p;

    *plain = 0;
    *out = NULL;
    if ((p = program_new(wake, ctx)) == NULL) {
        snprintf(why, WHY_BYTES, "out of memory");
        return -1;
    }
    if (socketpair(AF_UNIX, SOCK_STREAM | SOCK_CLOEXEC, 0, sv) != 0) {
        snprintf(why, WHY_BYTES, "no socket pair for it (%s)", strerror(errno));
        p->refs = 1;
        program_release(p);
        return -1;
    }
    if ((pid = fork()) < 0) {
        snprintf(why, WHY_BYTES, "can't start it (%s)", strerror(errno));
        close(sv[0]);
        close(sv[1]);
        p->refs = 1;
        program_release(p);
        return -1;
    }
    if (pid == 0) {
        child_start(sv[1], argv);
    }
    close(sv[1]);
    setpgid(pid, pid);   /* (said here too: a kill before the child has said it reaches the group) */
    p->pid = pid;
    if (pthread_create(&reaper, NULL, program_reaper, p) != 0) {
        int status;

        kill(pid, SIGKILL);
        waitpid(pid, &status, 0);
        close(sv[0]);
        program_ended(p, -1);
        p->refs = 1;
        program_release(p);
        snprintf(why, WHY_BYTES, "no thread to wait for it");
        return -1;
    }
    pthread_detach(reaper);
    fcntl(sv[0], F_SETFL, fcntl(sv[0], F_GETFL, 0) | O_NONBLOCK);
    *out = p;
    return sv[0];
}

#endif

/* ESP-NOW is an ESP32's radio: the ESP-IDF component's espnow.c opens it */
intptr_t forth_espnow_open(long channel, int *plain, char *why) {
    (void)channel;
    (void)plain;
    snprintf(why, FORTH_DEVICE_WHY, "ESP-NOW is an ESP32's radio (ClankForth built for ESP-IDF)");
    return -1;
}

/* ---- the console's lines, for the tool's prompt: the terminal shows and edits what is typed ---- */
int forth_console_line(char *line, size_t n) { return fgets(line, (int)n, stdin) != NULL; }
int forth_console_session(void) { return 0; }   /* (bye ends the program: a desktop's console is its own) */
