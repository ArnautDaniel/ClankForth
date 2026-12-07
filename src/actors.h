/* The actor kernel: actors with private state, a behaviour (a table of message handlers written in Forth) and
 * messages queued between them. C keeps the actors, their mailboxes and the schedule; Forth declares messages,
 * behaviours and state types and writes the handlers. Each actor's handlers run in a task of its own, so a handler
 * may wait (`wait`, `yield`, `await`): its actor is busy until it ends, its messages kept for it meanwhile.
 *
 * A frame: the busy actors whose waits are over go on; `tick` to its subscribers, deliver; `frame-end` to its
 * subscribers, deliver. Deliver runs in rounds - what a round sends waits for the next - until the queue is empty
 * (or a limit: the rest waits for the next frame). Everything is first in, first out, and broadcasts go in spawn
 * order, so a frame always runs the same way.
 *
 * A host gives each actor a body of its own (forth_actors' body_bytes: where it is, as the host has it) and its
 * own words for it. Docs: docs/actors.md. */
#ifndef CLANKFORTH_ACTORS_H
#define CLANKFORTH_ACTORS_H

#include "forth.h"

#define FORTH_ACTORS_MAX 256   /* actors alive at once unless the host says more (forth_set_actors_max) */
#define FORTH_ACTOR_SLOT_BITS 20   /* an id's low bits: its slot. So at most 2^20 actors alive at once, any limit */
#define FORTH_ACTOR_SLOTS_MAX (1 << FORTH_ACTOR_SLOT_BITS)
#define FORTH_MSG_ARGS 16      /* cells a message carries */
#define FORTH_KINDS_MAX 512    /* message kinds */
#define FORTH_ACTOR_NAME_MAX 31

/* the kernel's own message kinds */
enum {
    FORTH_KIND_TICK,          /* ( -- ) each frame, to its subscribers */
    FORTH_KIND_FRAME_END,     /* ( -- ) after the frame's deliveries */
    FORTH_KIND_SPAWNED,       /* ( -- ) an actor's first message */
    FORTH_KIND_KILLED,        /* ( -- ) its last words, run as it is killed */
    FORTH_KIND_HELD_TICK,     /* ( -- ) each frame the world is held (a menu up) */
    FORTH_KIND_ACTOR_FAILED,  /* ( record -- ) to the errors actor (errors-to): a handler's or a task's error */
    FORTH_KIND_START_OVER,    /* ( -- ) the errors actor's ask, to one that failed */
    FORTH_KIND_DIED,          /* ( id reason -- ) to those monitoring it: it is gone (reason: the failure's record
                               * it died of, 0 if it was killed, FORTH_NO_ACTOR if there was none or its node ended) */
    FORTH_KIND_PLACED,        /* ( addr -- ) to one that asked spawn-on / spawn-anywhere: the actor made there */
    FORTH_KIND_ACTOR_SLOW,    /* ( id kind ms -- ) to the errors actor: a handler held its node that long (slow:) */
    FORTH_KIND_ASK_RECEIPT,   /* ( -- ) answered by the kernel as its turn comes - what was sent before it handled */
    FORTH_KIND_RECEIPT,       /* ( addr -- ) that answer, to the one that asked: addr the actor that got there */
    FORTH_KERNEL_KINDS
};

#define FORTH_NO_ACTOR (-1)    /* a `died` reason: no such actor (on another node: gone already, or its node ended) */

/* the words (vocabulary `actors`); each actor with body_bytes of the host's, zeroed as it is spawned */
void forth_actors(Forth *f, size_t body_bytes);
void forth_actors_free(Forth *f);
/* how many actors may be alive at once (after forth_actors): FORTH_ACTORS_MAX unless the host says otherwise, up to
 * FORTH_ACTOR_SLOTS_MAX (never under the slots already made). The actors' tables grow as they are spawned, so a high
 * limit costs nothing until it is used. A host with a table by slot (forth_actor_slot) keeps the limit its size. */
void forth_set_actors_max(Forth *f, int n);
int forth_actors_max(Forth *f);

/* actor `id`'s body (NULL: no such actor); the actor being run (-1: none); its name ("" if none); a message kind by
 * name (-1 if there is none) */
void *forth_actor_body(Forth *f, int id);
int forth_actor_self(Forth *f);
/* an id's slot: the actor's place among the actors, 0 .. forth_actors_max - 1 (-1: nobody's). An id is its slot and,
 * over it, how many have had the slot before (so a stale id names nobody): a host's table with an entry for each
 * actor is indexed by the slot, never by the id - which is past FORTH_ACTOR_SLOTS_MAX once a slot is taken again */
int forth_actor_slot(int id);
int forth_actor_alive(Forth *f, int id);   /* (an actor of this node's has the id: alive?) */
const char *forth_actor_name(Forth *f, int id);
#define FORTH_PROMPT_ROOT "root"   /* the prompt's name where it is attached to no actor */
/* the actor a prompt's next line runs as: the one it is attached to, else its own - `root`, made when first asked
 * for (and again if it is gone): an actor with no handlers, what it is sent kept in its mail for the prompt's
 * `await`. Called before each line by a prompt that is one (the tool's, a repl session's); a host that only
 * evaluates text has none, and its lines run as nobody (-1), as ever. -1: no actors, or none could be made */
int forth_prompt_actor(Forth *f);
/* what a prompt says after a line: that actor and a task's stacks (the prompt's: forth_task) -
 * "room#42 <2> 1 2" attached, "root#3 <0>" not ("root": no actor could be made). In buf (n bytes, its 0 too) */
void forth_prompt_status(Forth *f, const Task *t, char *buf, size_t n);
int forth_actor_kind(Forth *f, const char *name);

/* the prompt's actor (`attach`): the lines given to forth_eval run as it (-1: none); set (a host's console keeping
 * one for each of its users), the one it was given back */
int forth_actor_attached(Forth *f);
int forth_actors_attach(Forth *f, int id);

/* one frame of the actors (the host calls it each tick, after forth_run_tasks) */
void forth_actors_frame(Forth *f);
/* between frames: the actors whose handlers gave way (their slice over: forth_set_slice) go on, and what came is
 * delivered - no tick, and the frame not counted (the waits counting frames don't run out sooner) */
void forth_actors_go_on(Forth *f);
/* an actor's handler is ready to go on now (one that gave way): a loop shouldn't sleep */
int forth_actors_runnable(Forth *f);
/* a frame while the world is held (a menu up): `held-tick` to its subscribers only, then deliver - messages still go
 * to everyone, busy actors still go on */
void forth_actors_held_frame(Forth *f);
/* forget every actor and queued message (behaviours, kinds and state types stay) */
void forth_actors_reset(Forth *f);
/* from C: queue a message (from -1: the engine) / to every subscriber */
void forth_actor_send(Forth *f, int from, int to, int kind, const Cell *args, int n);
void forth_actor_broadcast(Forth *f, int from, int kind, const Cell *args, int n);

/* nodes (nodes.c): Forths of one process, each on a thread of its own, whose actors message each other's. This one's
 * node number (one taken the first time); the host's words for a Forth that `start-node` makes (called on it before
 * its prelude, as the host's own were); wait up to ms for a message from another node (1: one came) - a host's loop
 * with nothing to do sleeps here */
int forth_node(Forth *f);
void forth_set_node_setup(Forth *f, void (*setup)(Forth *f));
int forth_node_wait(Forth *f, long ms);

#endif
