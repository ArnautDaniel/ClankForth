/* Nodes: many Forths in one process, each on a thread of its own - one to a core - their actors sending each other
 * messages as they send their own. Nothing is shared between them but this: a table of the nodes, each with an
 * inbox, and a table of names. A message to another node is copied there - its kind by name, its arguments, the
 * objects among them made again on the other side (forth_object_pack) - and the receiver takes what has come as its
 * actors deliver.
 *
 * An actor on another node is known by its address: the node's number over FORTH_NODE_SHIFT bits, the actor's id
 * under them. A plain id is an actor here, as ever. `sender` of a message from another node is its sender's address,
 * so a reply goes back with `sender send ...`. Supervision crosses too: `monitor`, `link` and `kill` of an address go
 * to its node as control packets (FORTH_NODE_*), and a node that ends tells those watching its actors, or linked to
 * them, that they are gone. See docs/actors.md, "Nodes". */
#include "forth_internal.h"
#include "actors.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>


#include <errno.h>
#include <pthread.h>
#ifdef _WIN32
#include <windows.h>
#else
#include <unistd.h>
#endif
#include <time.h>

#define NODES_MAX FORTH_NODES_MAX   /* nodes alive at once */
#define NODE_NAMES_MAX 256      /* names registered at once (register-name) */
#define NODE_GENERATIONS (INT32_MAX / NODES_MAX)   /* times a place in the table is taken before its numbers go round */
#define NS_PER_MS 1000000L
#define NS_PER_S 1000000000L
#define LOAD_MARGIN 100         /* least-busy-node: another node only if it is a tenth of its time less busy */

typedef struct Packet {
    struct Packet *next;
    int what;                   /* 0 a message; else what is asked or told (FORTH_NODE_*), bytes its extra */
    Cell reason;                /* (FORTH_NODE_EXIT, FORTH_NODE_DIED) why the actor is gone */
    Cell from;                  /* its sender's address (-1: no actor's) */
    int to;                     /* the actor's id, on the receiving node */
    char kind[FORTH_ACTOR_NAME_MAX + 1];
    int n;
    Cell a[FORTH_MSG_ARGS];
    uint32_t objects;           /* bit i: argument i an object, packed in bytes (in order) */
    size_t nbytes;
    uint8_t bytes[];
} Packet;

/* A node's number is its place in the table and, over that, how many have had the place before - as an actor's id is
 * (actors.c) - plus 1, so a node's address bits are never 0: an address kept after its node ended names no one. */
typedef struct Node {
    Forth *f;                   /* NULL: the place is free */
    int number;
    int generation;
    int ready;                  /* its lock and condition made */
    pthread_mutex_t lock;
    pthread_cond_t arrived;
    Packet *first, *last;       /* its inbox */
    long arrivals, seen;        /* packets come, and those its waits have seen */
    int stopping;               /* stop-node: its loop to end */
    void (*wake)(void *ctx);    /* (forth_node_set_wake) told as a packet comes, the node's lock held */
    void *wake_ctx;
    int started;                /* made by start-node (its loop reads `stopping`) */
    int parent;                 /* ... by this node's start-node (its number): stopped as that one ends */
    int draining;               /* it has on-shutdown words not yet run (the main loop waits for it) */
    int load;                   /* how busy its handlers keep it: thousandths of its time (forth_node_set_load) */
} Node;

static Node sNodes[NODES_MAX];
static struct NodeName { char name[FORTH_ACTOR_NAME_MAX + 1]; Cell address; } *sNames;   /* (NODE_NAMES_MAX of them, made
                                                                                         * at the first name registered) */
/* (the tables: taken, then a node's own lock - never the other way round) */
static pthread_mutex_t sTable = PTHREAD_MUTEX_INITIALIZER;
/* start-node's threads still running - each the number of the node that started it - the table's lock guarding them: a
 * node ending waits for those it started (forth_nodes_end). A process ended under them ran the C library's and
 * mimalloc's exit with a node still in its loop */
typedef struct Running {
    int parent;
    struct Running *next;
} Running;
static Running *sRunning;
static pthread_cond_t sThreadsDone = PTHREAD_COND_INITIALIZER;
static void running_remove(Running *me) {   /* (taken off the list - the table's lock held - and its end told) */
    for (Running **r = &sRunning; *r != NULL; r = &(*r)->next) {
        if (*r == me) {
            *r = me->next;
            break;
        }
    }
    pthread_cond_broadcast(&sThreadsDone);
}

static int place_of(int number) { return (number - 1) % NODES_MAX; }

/* the node of that number, its lock taken (the table's let go); NULL if it has ended */
static Node *node_locked(int number) {
    Node *n = NULL;

    if (number <= 0) {
        return NULL;
    }
    pthread_mutex_lock(&sTable);
    if (sNodes[place_of(number)].f != NULL && sNodes[place_of(number)].number == number) {
        n = &sNodes[place_of(number)];
        pthread_mutex_lock(&n->lock);
    }
    pthread_mutex_unlock(&sTable);
    return n;
}

/* this Forth's node number, a place in the table taken the first time; 0 if the table is full */
static int node_join(Forth *f) {
    int i;

    if (f->node != 0) {
        return f->node;
    }
    pthread_mutex_lock(&sTable);
    for (i = 0; i < NODES_MAX && sNodes[i].f != NULL; i++) {
    }
    if (forth_pool_supervised()) {   /* (a node of a pool of processes: the one Forth of this process, its place its
                                      *  index there, its generation its life - an address names one life of it) */
        i = sNodes[forth_pool_index() - 1].f == NULL ? forth_pool_index() - 1 : NODES_MAX;
    }
    if (i < NODES_MAX) {
        Node *n = &sNodes[i];

        if (!n->ready) {
            pthread_mutex_init(&n->lock, NULL);
            pthread_cond_init(&n->arrived, NULL);
            n->ready = 1;
        }
        n->generation = forth_pool_supervised() ? forth_pool_life() % NODE_GENERATIONS
                                                : (n->generation + 1) % NODE_GENERATIONS;
        n->number = n->generation * NODES_MAX + i + 1;
        n->f = f;
        n->first = n->last = NULL;
        n->arrivals = n->seen = 0;
        n->stopping = 0;
        n->started = 0;
        n->draining = 0;
        n->wake = NULL;
        n->wake_ctx = NULL;
        n->load = 0;
        f->node = n->number;
    }
    pthread_mutex_unlock(&sTable);
    return f->node;
}

int forth_node_of(Forth *f) {
    if (node_join(f) == 0) {
        forth_error(f, "nodes: %d already, no room for another", NODES_MAX);
    }
    return f->node;
}

int forth_node(Forth *f) { return forth_node_of(f); }

void forth_node_set_wake(Forth *f, void (*wake)(void *ctx), void *ctx) {
    Node *node = node_locked(forth_node_of(f));

    if (node != NULL) {
        node->wake = wake;
        node->wake_ctx = ctx;
        pthread_mutex_unlock(&node->lock);
    }
}
void forth_set_node_setup(Forth *f, void (*setup)(Forth *f)) { f->node_setup = setup; }

Cell forth_node_address(Forth *f, int id) {
    return id < 0 ? id : (Cell)((UCell)forth_node_of(f) << FORTH_NODE_SHIFT | (UCell)id);
}

/* into the inbox of to's node (p let go if it has ended: 0) - or, a node of another process (this one's a pool's),
 * sent there */
static int post(Packet *p, Cell to) {
    int number = (int)(to >> FORTH_NODE_SHIFT);
    Node *node = node_locked(number);

    if (node == NULL) {
        int sent = 0;

        if (number > 0 && forth_pool_number() != 0 && place_of(number) != place_of(forth_pool_number())) {
            p->next = NULL;
            sent = forth_pool_send(number, p, sizeof(Packet) + p->nbytes);
        }
        free(p);
        return sent;
    }
    if (node->last != NULL) {
        node->last->next = p;
    } else {
        node->first = p;
    }
    node->last = p;
    node->arrivals++;
    pthread_cond_signal(&node->arrived);
    if (node->wake != NULL) {
        node->wake(node->wake_ctx);
    }
    pthread_mutex_unlock(&node->lock);
    return 1;
}

int forth_node_send(Forth *f, Cell from, Cell to, const char *kind, const Cell *args, int n) {
    ForthBytes *packed;
    Packet *p;
    uint32_t objects = 0;
    Cell a[FORTH_MSG_ARGS];
    int i;

    if (f->packing == NULL && (f->packing = calloc(1, sizeof(ForthBytes))) == NULL) {
        forth_error(f, "send: out of memory for a message to another node");
    }
    packed = f->packing;   /* (kept in the Forth: an error packing - an object too deep - leaks nothing) */
    packed->n = 0;
    for (i = 0; i < n; i++) {   /* (here, where an error can be said: an object too deep, out of memory) */
        a[i] = args[i];
        if (forth_object_pack(f, args[i], packed)) {
            objects |= 1u << i;
            a[i] = 0;
        }
    }
    p = malloc(sizeof(Packet) + packed->n);
    if (p == NULL) {
        forth_error(f, "send: out of memory for a message to another node");
    }
    memset(p, 0, sizeof(Packet));
    p->from = from;
    p->to = (int)(to & FORTH_NODE_ID_MASK);
    snprintf(p->kind, sizeof(p->kind), "%s", kind);
    p->n = n;
    memcpy(p->a, a, (size_t)n * sizeof(Cell));
    p->objects = objects;
    p->nbytes = packed->n;
    if (packed->n > 0) {
        memcpy(p->bytes, packed->bytes, packed->n);
    }
    return post(p, to);
}

static int post_control(int what, Cell from, Cell to, Cell reason, const void *extra, size_t n) {
    Packet *p = calloc(1, sizeof(Packet) + n);

    if (p == NULL) {
        return 0;
    }
    p->what = what;
    p->from = from;
    p->to = (int)(to & FORTH_NODE_ID_MASK);
    p->reason = reason;
    p->nbytes = n;
    if (n > 0) {
        memcpy(p->bytes, extra, n);
    }
    return post(p, to);
}

/* `placed` ( address ) to the actor that asked for one made here (spawn-on awaits it), from C: no Forth to pack with
 * or say an error to - a node ending says nobody was made */
static void post_placed(Cell from, Cell to, Cell address) {
    Packet *p = calloc(1, sizeof(Packet));

    if (p != NULL) {
        p->from = from;
        p->to = (int)(to & FORTH_NODE_ID_MASK);
        snprintf(p->kind, sizeof(p->kind), "placed");
        p->n = 1;
        p->a[0] = address;
        post(p, to);
    }
}

int forth_node_control(Forth *f, int what, Cell from, Cell to, Cell reason, const void *extra, size_t n) {
    (void)f;
    return post_control(what, from, to, reason, extra, n);
}

/* a packet come from a node of another process, for this process's node `number` (supervisor.c's reading thread):
 * into its inbox, as another thread's node would have put it. One that isn't whole, or is for a life of this node
 * that is over, is no one's. */
void forth_node_from_link(int number, const void *packet, size_t n) {
    Packet head, *p;

    if (n < sizeof(Packet)) {
        return;
    }
    memcpy(&head, packet, sizeof(head));
    if (head.nbytes != n - sizeof(Packet) || head.n < 0 || head.n > FORTH_MSG_ARGS || number != forth_pool_number() ||
        (p = malloc(n)) == NULL) {
        return;
    }
    memcpy(p, packet, n);
    p->next = NULL;
    p->kind[sizeof(p->kind) - 1] = 0;
    post(p, (Cell)((UCell)number << FORTH_NODE_SHIFT));
}
/* a node of another process has joined, or ended: this process's node told (its own thread says its names to one
 * that joined, and tells its actors what they watched of one that ended is gone) */
void forth_node_joined(int number) {
    post_control(FORTH_NODE_JOINED, -1, (Cell)((UCell)forth_pool_number() << FORTH_NODE_SHIFT), number, NULL, 0);
}
void forth_node_gone(int number) {
    post_control(FORTH_NODE_GONE, -1, (Cell)((UCell)forth_pool_number() << FORTH_NODE_SHIFT), number, NULL, 0);
}

/* what has come for this node, handed to the actor kernel - each message's objects made here first */
/* what has come for this node, handed to the actor kernel - each message's objects made here first. The packets
 * taken from the inbox wait in f->node_pending, each taken off as it is handled: an error handling one (out of
 * memory) loses no other - they are handled at the next delivery, or answered as the node ends. */
void forth_node_receive(Forth *f) {
    Node *node;
    Packet *p, *last;

    if (f->node == 0 || (node = node_locked(f->node)) == NULL) {
        return;
    }
    if (node->first != NULL) {   /* (after any still pending: first in, first out) */
        for (last = f->node_pending; last != NULL && last->next != NULL; last = last->next) {
        }
        if (last != NULL) {
            last->next = node->first;
        } else {
            f->node_pending = node->first;
        }
        node->first = node->last = NULL;
    }
    pthread_mutex_unlock(&node->lock);
    while ((p = f->node_pending) != NULL) {
        const uint8_t *at = p->bytes, *end = p->bytes + p->nbytes;
        int kind, i, whole;

        f->node_pending = p->next;
        if (p->what == FORTH_NODE_JOINED) {
            forth_pool_greet((int)p->reason);
            free(p);
            continue;
        }
        if (p->what != 0) {
            forth_actors_control(f, p->what, p->from, p->to, p->reason, p->nbytes > 0 ? p->bytes : NULL, p->nbytes);
            free(p);
            continue;
        }
        kind = forth_actors_accepts(f, p->to, p->kind, p->n);
        whole = kind >= 0;
        for (i = 0; whole && i < p->n; i++) {   /* (every object first looked at: none made of one not taken whole) */
            if ((p->objects >> i) & 1u) {
                whole = forth_object_fits(f, &at, end);
            }
        }
        at = p->bytes;
        for (i = 0; whole && i < p->n; i++) {
            if ((p->objects >> i) & 1u) {
                whole = forth_object_unpack(f, &at, end, &p->a[i]);
            }
        }
        if (whole) {
            forth_actors_arrive(f, p->from, p->to, kind, p->a, p->n);
        } else {
            forth_actors_dead_letter(f);   /* (no such actor here, kind, or class: dropped and counted) */
        }
        free(p);
    }
}

int forth_node_wait(Forth *f, long ms) {
    Node *node;
    struct timespec until;
    int came;

    if (f->node == 0 || (node = node_locked(f->node)) == NULL) {
        return 0;
    }
    clock_gettime(CLOCK_REALTIME, &until);
    until.tv_sec += ms / 1000;
    until.tv_nsec += (ms % 1000) * NS_PER_MS;
    if (until.tv_nsec >= NS_PER_S) {
        until.tv_sec++;
        until.tv_nsec -= NS_PER_S;
    }
    while (node->arrivals == node->seen && !node->stopping) {
        if (pthread_cond_timedwait(&node->arrived, &node->lock, &until) == ETIMEDOUT) {
            break;
        }
    }
    came = node->arrivals != node->seen;
    node->seen = node->arrivals;
    pthread_mutex_unlock(&node->lock);
    return came;
}

/* a node ending: what is still in its inbox let go - an ask to watch or link to an actor here answered first, as if
 * the actor were gone (it is) */
void forth_node_leave(Forth *f) {
    Node *node;
    Packet *p, *next, *pending = f->node_pending;
    int i, number = f->node;

    if (f->packing != NULL) {
        free(f->packing->bytes);
        free(f->packing);
        f->packing = NULL;
    }
    f->node_pending = NULL;
    if (f->node == 0) {
        return;
    }
    pthread_mutex_lock(&sTable);
    node = &sNodes[place_of(f->node)];
    for (i = 0; sNames != NULL && i < NODE_NAMES_MAX; i++) {
        if (sNames[i].name[0] && (int)(sNames[i].address >> FORTH_NODE_SHIFT) == f->node) {
            sNames[i].name[0] = 0;
        }
    }
    pthread_mutex_lock(&node->lock);
    node->f = NULL;
    p = node->first;
    node->first = node->last = NULL;
    pthread_mutex_unlock(&node->lock);
    pthread_mutex_unlock(&sTable);
    if (pending != NULL) {   /* (taken from the inbox, not yet handled: answered first, as they came first) */
        for (next = pending; next->next != NULL; next = next->next) {
        }
        next->next = p;
        p = pending;
    }
    for (; p != NULL; p = next) {
        Cell me = (Cell)((UCell)number << FORTH_NODE_SHIFT | (UCell)p->to);

        next = p->next;
        if (p->what == FORTH_NODE_MONITOR) {
            post_control(FORTH_NODE_DIED, me, p->from, FORTH_NO_ACTOR, NULL, 0);
        } else if (p->what == FORTH_NODE_LINK) {
            post_control(FORTH_NODE_EXIT, me, p->from, FORTH_NO_ACTOR, NULL, 0);
        } else if (p->what == FORTH_NODE_SPAWN) {   /* (its asker awaits `placed`: nobody was) */
            post_placed(me, p->from, FORTH_NO_ACTOR);
        }
        free(p);
    }
    f->node = 0;
}

/* ---- start-node: a vocabulary loaded in a new Forth, on a thread of its own ---- */

typedef struct Starting {
    Forth *f;
    Running *running;           /* its record among the running threads (taken off as the thread ends) */
    char vocab[VOCAB_NAME_MAX + 1];
} Starting;

/* its loop: a round (what can run, runs), then a wait for what comes, till `bye` or stop-node */
static void *node_main(void *arg) {
    Starting *s = arg;
    Forth *f = s->f;
    Running *me = s->running;
    char line[VOCAB_NAME_MAX + 16];
    Node *node;
    int stopping = 0;

    snprintf(line, sizeof(line), "USING: %s ;", s->vocab);
    free(s);
    forth_report_crashes(f);   /* (this thread's Forth: a crash here names its words) */
    if (forth_eval(f, line, strlen(line), "start-node") != 0) {
        stopping = 1;   /* (its vocabulary didn't load - the error said: nothing to run, it ends) */
    }
    while (!forth_bye(f) && !stopping) {
        long ms;

        if (forth_shutdown_signalled()) {
            forth_nodes_shutdown_seen();   /* (this one saw it: the others are asleep, perhaps) */
            if (forth_shutdown_hooked(f)) {   /* (told to stop: its words, then it ends) */
                forth_shutdown_run(f);
                break;
            }
        }
        ms = forth_round(f);   /* (no wait while something can run) */
        if (f->event_wait != NULL) {   /* (net.c's: its sockets, its timers, and the inbox) */
            f->event_wait(f, ms);
        } else {
            forth_node_wait(f, ms);
        }
        if ((node = node_locked(f->node)) != NULL) {
            stopping = node->stopping;
            pthread_mutex_unlock(&node->lock);
        }
    }
    forth_free(f);
    pthread_mutex_lock(&sTable);
    running_remove(me);
    pthread_mutex_unlock(&sTable);
    free(me);
    return NULL;
}

static int children_running(int parent) {   /* (the table's lock held) */
    for (const Running *r = sRunning; r != NULL; r = r->next) {
        if (r->parent == parent) {
            return 1;
        }
    }
    return 0;
}

/* a Forth ending: the nodes its start-node made told to stop (as stop-node does) and waited for - at most ms - so
 * none is in its loop as the process ends under it (each of those, ending, does the same for its own) */
void forth_nodes_end(Forth *f, long ms) {
    struct timespec until;
    int i;

    if (f->node == 0) {
        return;   /* (no node: none started) */
    }

    clock_gettime(CLOCK_REALTIME, &until);
    until.tv_sec += ms / 1000;
    until.tv_nsec += (ms % 1000) * 1000000L;
    if (until.tv_nsec >= 1000000000L) {
        until.tv_sec++;
        until.tv_nsec -= 1000000000L;
    }
    pthread_mutex_lock(&sTable);
    for (i = 0; i < NODES_MAX; i++) {   /* (the table's lock, then each node's: the order every taker keeps) */
        Node *n = &sNodes[i];

        if (n->f != NULL && n->started && n->parent == f->node) {
            pthread_mutex_lock(&n->lock);
            n->stopping = 1;
            pthread_cond_signal(&n->arrived);
            if (n->wake != NULL) {
                n->wake(n->wake_ctx);
            }
            pthread_mutex_unlock(&n->lock);
        }
    }
    while (children_running(f->node) && pthread_cond_timedwait(&sThreadsDone, &sTable, &until) == 0) {
    }
    pthread_mutex_unlock(&sTable);
}

static void started(int number, int parent) {   /* (its loop is start-node's: stop-node may end it) */
    Node *node = node_locked(number);

    if (node != NULL) {
        node->started = 1;
        node->parent = parent;
        pthread_mutex_unlock(&node->lock);
    }
}

static void p_start_node(Forth *f, Word *w) {   /* start-node ( addr len -- node ) */
    Cell n = forth_pop(f), a = forth_pop(f);
    size_t len;
    const char *vocab = forth_string_arg(f, a, n, "start-node", &len);
    Starting *s;
    Forth *g;
    pthread_t thread;
    int i, number;

    if (len == 0 || len > VOCAB_NAME_MAX) {
        forth_error(f, "start-node: a vocabulary's name, not \"%.*s\"", (int)len, vocab);
    }
    if (forth_pool_supervised()) {
        forth_error(f, "start-node: this program's nodes are processes (as-nodes) - each is the one Forth of its own");
    }
    if ((g = forth_new((size_t)(f->end - f->mem))) == NULL || (s = calloc(1, sizeof(Starting))) == NULL) {
        if (g != NULL) {
            forth_free(g);
        }
        forth_error(f, "start-node: out of memory");
    }
    if ((number = node_join(g)) == 0) {   /* (first: the host's setup asks for g's node - an error of g's would have
                                           *  no catch: said as this one's) */
        forth_free(g);
        free(s);
        forth_error(f, "start-node: %d nodes already, no room for another", NODES_MAX);
    }
    g->node_setup = f->node_setup;
    if (g->node_setup != NULL) {
        g->node_setup(g);
    }
    if (g->actors == NULL) {   /* (the host's setup may have turned them on: the tool's does) */
        forth_actors(g, forth_actors_body_bytes(f));
    }
    forth_set_actors_max(g, forth_actors_max(f));   /* (as many actors as this node may have) */
    forth_set_slice(g, f->slice);                   /* (its handlers sliced as this node's are) */
    if (forth_prelude(g) != 0) {
        forth_free(g);
        free(s);
        forth_error(f, "start-node: the new node's prelude failed");
    }
    for (i = 0; i < f->nroots; i++) {
        forth_add_root(g, f->roots[i]);
    }
    g->args = f->args;   /* (the program's arguments: the process's, not to be changed - every node's) */
    g->nargs = f->nargs;
    started(number, forth_node_of(f));
    s->f = g;
    snprintf(s->vocab, sizeof(s->vocab), "%.*s", (int)len, vocab);
    if ((s->running = calloc(1, sizeof(Running))) == NULL) {
        forth_free(g);
        free(s);
        forth_error(f, "start-node: out of memory");
    }
    s->running->parent = forth_node_of(f);
    pthread_mutex_lock(&sTable);
    s->running->next = sRunning;
    sRunning = s->running;
    pthread_mutex_unlock(&sTable);
    if (pthread_create(&thread, NULL, node_main, s) != 0) {
        pthread_mutex_lock(&sTable);
        running_remove(s->running);
        pthread_mutex_unlock(&sTable);
        free(s->running);
        forth_free(g);
        free(s);
        forth_error(f, "start-node: no thread for it");
    }
    pthread_detach(thread);
    forth_push(f, number);   /* (not g->node: g may have ended and been freed already) */
}

/* stop-node ( node -- ) its loop ends after its frame - one start-node made (a host's runs its own loop: an error) */
static void p_stop_node(Forth *f, Word *w) {
    Cell number = forth_pop(f);
    Node *node = number > 0 && number <= INT32_MAX ? node_locked((int)number) : NULL;
    int refused = node != NULL && !node->started;

    if (node != NULL) {
        node->stopping = !refused;
        pthread_cond_signal(&node->arrived);
        if (!refused && node->wake != NULL) {   /* (its loop may be asleep on its sockets: woken to see it) */
            node->wake(node->wake_ctx);
        }
        pthread_mutex_unlock(&node->lock);
    }
    if (refused) {
        forth_error(f, "stop-node: node %ld wasn't made by start-node (its host's loop is its own to end)",
                    (long)number);
    }
}

static void p_node(Forth *f, Word *w) { forth_push(f, forth_node_of(f)); }   /* node ( -- n ) this one's */

static void p_address(Forth *f, Word *w) {   /* address ( id -- addr ) an actor's here, as other nodes reach it */
    Cell id = forth_pop(f);

    forth_push(f, id >= 0 && id <= INT32_MAX ? forth_node_address(f, (int)id) : id);
}

static void p_node_of(Forth *f, Word *w) {   /* node-of ( addr -- n ) the node an address is on (this one's: a plain id) */
    Cell a = forth_pop(f);

    forth_push(f, a < 0 ? 0 : a >> FORTH_NODE_SHIFT ? a >> FORTH_NODE_SHIFT : forth_node_of(f));
}

static void p_register_name(Forth *f, Word *w) {   /* register-name ( addr len id -- ) any node's whereis finds it */
    Cell id = forth_pop(f), n = forth_pop(f), a = forth_pop(f);
    size_t len;
    const char *name = forth_string_arg(f, a, n, "register-name", &len);
    Cell address = id >= 0 && id <= INT32_MAX ? forth_node_address(f, (int)id) : id;
    int i, free_at = -1;

    if (len == 0 || len > FORTH_ACTOR_NAME_MAX) {
        forth_error(f, "register-name: a name of 1 to %d characters", FORTH_ACTOR_NAME_MAX);
    }
    pthread_mutex_lock(&sTable);
    if (sNames == NULL) {
        sNames = calloc(NODE_NAMES_MAX, sizeof(*sNames));
    }
    for (i = 0; sNames != NULL && i < NODE_NAMES_MAX; i++) {
        if (sNames[i].name[0] == 0) {
            free_at = free_at < 0 ? i : free_at;
        } else if (strlen(sNames[i].name) == len && memcmp(sNames[i].name, name, len) == 0) {
            free_at = i;   /* (registered again: the newer) */
            break;
        }
    }
    if (free_at >= 0) {
        snprintf(sNames[free_at].name, sizeof(sNames[free_at].name), "%.*s", (int)len, name);
        sNames[free_at].address = address;
    }
    pthread_mutex_unlock(&sTable);
    if (free_at < 0) {
        forth_error(f, "register-name: %d names already", NODE_NAMES_MAX);
    }
    forth_pool_named(name, len, address);   /* (a node of a pool of processes: the other nodes told) */
}

static void p_whereis(Forth *f, Word *w) {   /* whereis ( addr len -- addr | nobody ) */
    Cell n = forth_pop(f), a = forth_pop(f), found = -1;
    size_t len;
    const char *name = forth_string_arg(f, a, n, "whereis", &len);
    int i;

    pthread_mutex_lock(&sTable);
    for (i = 0; sNames != NULL && i < NODE_NAMES_MAX; i++) {
        if (sNames[i].name[0] && strlen(sNames[i].name) == len && memcmp(sNames[i].name, name, len) == 0) {
            found = sNames[i].address;
        }
    }
    pthread_mutex_unlock(&sTable);
    if (found == -1) {   /* (not this node's: another's of its pool - a name a node has itself is its own first) */
        found = forth_pool_whereis(name, len);
    }
    forth_push(f, found);
}

/* cores ( -- n ) the cores this machine has (the processors the system says are on): a node each, for a server */
int forth_cores(Forth *f) {
    long n;

    (void)f;
#ifdef _WIN32
    SYSTEM_INFO si;

    GetSystemInfo(&si);
    n = (long)si.dwNumberOfProcessors;
#else
    n = sysconf(_SC_NPROCESSORS_ONLN);
#endif
    return n > 0 ? (int)n : 1;
}
static void p_cores(Forth *f, Word *w) { (void)w; forth_push(f, forth_cores(f)); }

/* how busy this node's handlers keep it, thousandths of its time - for least-busy-node to read */
void forth_node_set_load(Forth *f, int load) {
    Node *node = f->node != 0 ? node_locked(f->node) : NULL;

    if (node != NULL) {
        node->load = load;
        pthread_mutex_unlock(&node->lock);
    }
}
int forth_node_load(int number) {   /* (-1: no such node) */
    Node *node = node_locked(number);
    int load;

    if (node == NULL) {
        return -1;
    }
    load = node->load;
    pthread_mutex_unlock(&node->lock);
    return load;
}
/* the node whose handlers are least busy: this one, unless another is margin thousandths less busy (an actor there
 * costs a copy each message - not worth it for a little) */
int forth_node_least_busy(Forth *f, int margin) {
    int here = forth_node_of(f), best = here, here_load = forth_node_load(here), best_load = here_load, i;

    pthread_mutex_lock(&sTable);
    for (i = 0; i < NODES_MAX; i++) {
        Node *n = &sNodes[i];
        int load, other;

        if (n->f == NULL || !n->ready) {
            continue;
        }
        pthread_mutex_lock(&n->lock);   /* (its load is written under its lock: read under it) */
        other = n->number != here && !n->stopping;
        load = n->load;
        pthread_mutex_unlock(&n->lock);
        if (other && load + margin < here_load && load < best_load) {   /* (clearly less busy than here, and the least) */
            best = n->number;
            best_load = load;
        }
    }
    pthread_mutex_unlock(&sTable);
    return best;
}
static void p_node_load(Forth *f, Word *w) { (void)w; forth_push(f, forth_node_load((int)forth_pop(f))); }
static void p_least_busy(Forth *f, Word *w) { (void)w; forth_push(f, forth_node_least_busy(f, LOAD_MARGIN)); }

/* the node's loop woken (a job of its done: jobs.c), from any thread - as a message's coming does */
void forth_node_poke(int number) {
    Node *node = node_locked(number);

    if (node == NULL) {
        return;
    }
    node->arrivals++;
    pthread_cond_signal(&node->arrived);
    if (node->wake != NULL) {
        node->wake(node->wake_ctx);
    }
    pthread_mutex_unlock(&node->lock);
}

static void p_node_wait(Forth *f, Word *w) {   /* node-wait ( ms -- flag ) wait that long at most for a message */
    Cell ms = forth_pop(f);

    forth_node_of(f);
    forth_push(f, forth_node_wait(f, ms > 0 ? (long)ms : 0) ? -1 : 0);
}

void forth_nodes_words(Forth *f, Vocab *actors) {
    static const struct { const char *name; Code code; const char *effect; } words[] = {
        {"start-node", p_start_node, "( addr len -- node )"}, {"stop-node", p_stop_node, "( node -- )"},
        {"node", p_node, "( -- n )"}, {"address", p_address, "( id -- addr )"}, {"node-of", p_node_of, "( addr -- n )"},
        {"register-name", p_register_name, "( addr len id -- )"}, {"whereis", p_whereis, "( addr len -- addr )"},
        {"node-wait", p_node_wait, "( ms -- flag )"}, {"cores", p_cores, "( -- n )"},
        {"node-load", p_node_load, "( node -- n )"}, {"least-busy-node", p_least_busy, "( -- node )"},
    };
    Vocab *was = forth_current(f);
    size_t i;

    forth_set_current(f, actors);
    for (i = 0; i < sizeof(words) / sizeof(words[0]); i++) {
        forth_set_effect(f, forth_prim(f, words[i].name, words[i].code), words[i].effect);
    }
    forth_set_current(f, was);
}

void forth_node_draining(Forth *f, int draining) {
    Node *node = node_join(f) != 0 ? node_locked(f->node) : NULL;   /* (a place taken, if it has none yet) */

    if (node != NULL) {
        node->draining = draining;
        pthread_mutex_unlock(&node->lock);
    }
}
/* The process is told to stop: every node's loop woken to see it, once. A signal interrupts one thread's wait at
 * most; a node asleep with nothing to do would look up only when its wait ran out - a second on, and after the
 * main loop had stopped waiting for its words if it was given less. Not from a signal's handler (it locks). */
void forth_nodes_shutdown_seen(void) {
    static int told;
    int numbers[NODES_MAX], n = 0, i;

    pthread_mutex_lock(&sTable);
    for (i = 0; !told && i < NODES_MAX; i++) {
        if (sNodes[i].f != NULL) {
            numbers[n++] = sNodes[i].number;
        }
    }
    told = 1;
    pthread_mutex_unlock(&sTable);
    for (i = 0; i < n; i++) {
        forth_node_poke(numbers[i]);
    }
}
int forth_nodes_draining(Forth *self) {
    int i, n = 0;

    pthread_mutex_lock(&sTable);
    for (i = 0; i < NODES_MAX; i++) {
        n += sNodes[i].f != NULL && sNodes[i].f != self && sNodes[i].draining;
    }
    pthread_mutex_unlock(&sTable);
    return n;
}

