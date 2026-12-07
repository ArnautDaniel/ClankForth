/* The host's side, from C: what a test in Forth can't reach. A primitive that calls a word with forth_call (a
 * host's hook), the word failing: the word that ran the primitive goes on, its locals and its return as they were.
 * Then what a host asks of the system (forth.h's functions: its state is a handle), the limit on text that
 * runs too long, and messages sent from C that no actor could be handed. A word defined again at the prompt
 * (forth_eval): its callers get it; forth_reload. */
#include "actors.h"
#include "forth.h"

#include <stdio.h>
#include <string.h>

FORTH_SANITIZER_DEFAULTS

#define DICTIONARY_BYTES (1 << 20)
#define TURNS_TEXT "100 "   /* turns: a return stack left deeper each time would overflow well before this many */
#define EVAL_STEPS 100000L  /* the limit on one eval: far more than the checks here take, far fewer than for ever */
#define CALL_STEPS 1000L

static Word *sHook;

static void p_call_hook(Forth *f, Word *w) {   /* ( -- result ) the hook run: 0 it ran, -1 it failed */
    (void)w;
    forth_push(f, forth_call(f, sHook));
}

static void quiet(void *ctx, const char *s, size_t n) {   /* (the failures' messages: expected) */
    (void)ctx, (void)s, (void)n;
}

static int eval(Forth *f, const char *text) { return forth_eval(f, text, strlen(text), "host_call"); }

static int check(int ok, const char *what) {
    if (!ok) {
        fprintf(stderr, "host_call: FAILED: %s\n", what);
    }
    return !ok;
}

/* forth_printf's text is printed whole however long (it was cut at 511 bytes: `.handler-times` past its fifth
 * handler, a failure's long chain of words) */
#define LONG_TEXT_BYTES 3000
static size_t sHeard;
static char sLast;
static void heard(void *ctx, const char *s, size_t n) {
    (void)ctx;
    sHeard += n;
    sLast = n > 0 ? s[n - 1] : sLast;
}
static int the_long_text(Forth *f) {
    static char text[LONG_TEXT_BYTES + 1];
    OutputFn out;
    void *ctx;

    memset(text, 'x', LONG_TEXT_BYTES);
    forth_get_output(f, &out, &ctx);
    forth_set_output(f, heard, NULL);
    sHeard = 0;
    forth_printf(f, "[%s]", text);
    forth_set_output(f, out, ctx);
    return check(sHeard == LONG_TEXT_BYTES + 2 && sLast == ']', "forth_printf: a long text printed whole");
}

static Cell went(Forth *f) { return eval(f, "went @") == 0 ? forth_pop(f) : -1; }

/* Who drives decides when a handler that yielded goes on. A host whose loop is a frame at a time: at its next frame
 * (forth_run_tasks, forth_actors_frame) - not between frames (forth_actors_go_on). One that serves (forth_round,
 * nothing counting frames): at its next round. And a round says how long the loop may wait: not at all while
 * something can run. */
static int the_drivers(Forth *f) {
    int failed = 0;

    forth_set_actors_max(f, FORTH_ACTORS_MAX);
    failed += check(eval(f, "message go ( -- )  variable went\n"
                            "behaviour yielder  on go ( -- )  yield  1 went +!  yield  1 went +!  yield  1 went +! ;\n"
                            "end-behaviour\n"
                            "yielder -1 s\" yielder\" spawn constant y   y send go") == 0, "the drivers: its words");
    forth_actors_go_on(f);   /* (delivered: its handler begun, at its first yield) */
    forth_actors_go_on(f);
    forth_actors_go_on(f);
    failed += check(went(f) == 0, "forth_actors_go_on: between a host's frames, one that yielded waits for the frame");
    forth_run_tasks(f);
    forth_actors_frame(f);
    failed += check(went(f) == 1, "forth_actors_frame: a handler that yielded goes on at the host's frame");
    forth_actors_go_on(f);
    failed += check(went(f) == 1, "forth_actors_go_on: ... and waits again for the next");
    failed += check(forth_round(f) == 0 && went(f) == 2, "forth_round: one that yielded goes on at the round, and can again");
    failed += check(forth_round(f) > 0 && went(f) == 3, "forth_round: its handler over, nothing to run - the loop may wait");
    failed += check(eval(f, "y kill") == 0, "the drivers: done");
    return failed;
}

/* what a host asks of the system; the failures counted */
static int the_system(Forth *f) {
    OutputFn out;
    void *ctx;
    long errors = forth_errors(f), was;
    Vocab *was_current;
    int failed = 0;

    forth_get_output(f, &out, &ctx);
    failed += check(out == quiet && ctx == NULL, "forth_get_output: what forth_set_output set");
    failed += check(eval(f, ": half") == 0 && forth_compiling(f), "forth_compiling: inside a definition");
    failed += check(eval(f, "1 ;") == 0 && !forth_compiling(f), "forth_compiling: outside one");
    failed += check(strcmp(forth_latest(f)->name, "half") == 0, "forth_latest: the newest word");
    was_current = forth_current(f);
    failed += check(forth_find_vocab(f, "host-call") == NULL, "forth_find_vocab: none of that name yet, none made");
    forth_set_current(f, forth_vocab(f, "host-call"));
    failed += check(forth_find_vocab(f, "host-call") == forth_vocab(f, "host-call"), "forth_find_vocab: the one made");
    failed += check(forth_current(f) == forth_vocab(f, "host-call"), "forth_current: where definitions go");
    forth_set_current(f, was_current);
    failed += check(eval(f, "1 2 3") == 0 && forth_task(f)->sp == 3, "forth_task: the running task's stack");
    forth_task(f)->sp = 0;
    failed += check(eval(f, "0 @") != 0 && forth_errors(f) == errors + 1, "forth_errors: one more");
    failed += check(strcmp(forth_last_error(f), "null address") == 0, "forth_last_error: its message");
    failed += check(eval(f, "0 @") != 0 && forth_error_repeated(f), "forth_error_repeated: the same again");
    forth_forget_error(f);
    failed += check(eval(f, "0 @") != 0 && !forth_error_repeated(f), "forth_forget_error: said anew");
    failed += check(!forth_bye(f), "forth_bye: not yet");

    /* text that never ends: stopped, the limit off again after; a short one is untouched */
    failed += check(eval(f, ": for-ever ( -- ) begin again ;") == 0, "for-ever defined");
    forth_set_eval_budget(f, EVAL_STEPS);
    failed += check(eval(f, "for-ever") != 0, "forth_set_eval_budget: an endless eval stopped");
    failed += check(strstr(forth_last_error(f), "ran too long") != NULL, "its error says so");
    failed += check(eval(f, "1 2 + drop") == 0, "a short eval within the limit");
    forth_set_eval_budget(f, -1);

    /* one call limited by the host, the limit it had put back */
    failed += check(eval(f, "' for-ever") == 0, "for-ever found");
    was = forth_set_budget(f, CALL_STEPS);
    failed += check(was < 0, "forth_set_budget: no limit at first");
    failed += check(forth_call(f, (Word *)(uintptr_t)forth_pop(f)) != 0, "forth_set_budget: an endless call stopped");
    forth_set_budget(f, was);
    failed += check(eval(f, "bye") == 0 && forth_bye(f), "forth_bye: after bye");
    return failed;
}

/* messages from C: one of a kind there is goes; one of no kind, or with more arguments than a message carries, doesn't */
static int the_actors(Forth *f) {
    Cell args[FORTH_MSG_ARGS + 1] = {0};
    int failed = 0;

    forth_actors(f, 0);
    failed += check(forth_actor_kind(f, "tick") == FORTH_KIND_TICK, "forth_actor_kind: the kernel's own");
    failed += check(forth_actor_kind(f, "no-such-kind") == -1, "forth_actor_kind: none of that name");
    failed += check(forth_actor_slot(5) == 5 && forth_actor_slot(FORTH_ACTOR_SLOTS_MAX + 5) == 5 &&
                    forth_actor_slot(-1) == -1, "forth_actor_slot: an id's place among the actors, whoever had it before");
    failed += check(forth_actor_body(f, FORTH_ACTOR_SLOTS_MAX + 5) == NULL,
                    "forth_actor_body: nobody's for an id no actor has");
    failed += check(forth_actors_max(f) == FORTH_ACTORS_MAX, "forth_actors_max: FORTH_ACTORS_MAX unless the host says");
    forth_set_actors_max(f, 3);
    failed += check(eval(f, "actors:actors-max") == 0 && forth_pop(f) == 3, "forth_set_actors_max: the limit the words see");
    failed += check(eval(f, "USING: actors ; behaviour b end-behaviour  : sp  b -1 s\" a\" spawn drop ;  sp sp sp") == 0,
                    "forth_set_actors_max: as many as the limit");
    failed += check(eval(f, "sp") != 0, "forth_set_actors_max: one more, an error");
    forth_set_actors_max(f, 1);
    failed += check(forth_actors_max(f) == 3, "forth_set_actors_max: never under the slots made");
    forth_set_actors_max(f, FORTH_ACTOR_SLOTS_MAX + 1);
    failed += check(forth_actors_max(f) == FORTH_ACTOR_SLOTS_MAX, "forth_set_actors_max: at most FORTH_ACTOR_SLOTS_MAX");
    eval(f, "actors:actors-reset");
    forth_actor_send(f, -1, 0, FORTH_KINDS_MAX, args, 0);
    forth_actor_send(f, -1, 0, -1, args, 0);
    forth_actor_send(f, -1, 0, FORTH_KIND_DIED, args, FORTH_MSG_ARGS + 1);
    forth_actor_broadcast(f, -1, FORTH_KINDS_MAX, args, 0);
    failed += check(eval(f, "actors:queued") == 0 && forth_pop(f) == 0, "forth_actor_send: what can't be a message isn't sent");
    forth_actor_send(f, -1, 0, FORTH_KIND_DIED, args, 1);
    failed += check(eval(f, "actors:queued actors:deliver actors:queued") == 0 && forth_pop(f) == 0 && forth_pop(f) == 1,
                    "forth_actor_send: a message queued, and delivered (to nobody: a dead letter)");
    return failed;
}

/* a host's words, and what they take and give: text from the stack (a string's reference, an address), text given
 * back, the scripts' memory, bytes a message from C carries (the receiver's own, freed as its handler ends) */
static void p_shout(Forth *f, Word *w) {   /* shout ( a n -- s len ) the text in capitals, a new string */
    size_t n, i;
    const char *s = forth_pop_text(f, &n, "shout");
    char b[64];

    (void)w;
    for (i = 0; i < n && i < sizeof(b); i++) {
        b[i] = (char)(s[i] >= 'a' && s[i] <= 'z' ? s[i] - 'a' + 'A' : s[i]);
    }
    forth_push_text(f, b, i);
}
static void p_zero(Forth *f, Word *w) {   /* zero ( addr n -- ) n bytes of the scripts' memory zeroed */
    Cell n = forth_pop(f), a = forth_pop(f);

    (void)w;
    memset(forth_memory(f, a, (size_t)n), 0, (size_t)n);
}
static int the_host_words(Forth *f) {
    static const ForthHostWord words[] = {
        {"shout", p_shout, "( a n -- s len )"},
        {"zero", p_zero, "( addr n -- )"},
    };
    static const unsigned char bytes[] = {0x94, 0xC3, 0x00, 0x02};
    Cell args[1];
    int failed = 0, kind, id;

    forth_host_words(f, "host-words", words, sizeof(words) / sizeof(words[0]));
    failed += check(eval(f, "USING: host-words ;  s\" quiet\" shout  over >r  s\" QUIET\" s=  r> dispose") == 0 &&
                        forth_pop(f) == -1, "forth_host_words, forth_pop_text: an address's text; forth_push_text");
    failed += check(eval(f, "\" loud\" string shout  over >r  s\" LOUD\" s=  r> dispose") == 0 && forth_pop(f) == -1,
                    "forth_pop_text: a string's reference");
    failed += check(eval(f, "1 2 shout") != 0, "forth_pop_text: what is no text, an error");
    failed += check(eval(f, "create pad3 3 allot  -1 pad3 !  pad3 3 zero  pad3 c@  pad3 2 + c@ +") == 0 &&
                        forth_pop(f) == 0, "forth_memory: the scripts' memory");
    failed += check(eval(f, "variable heard-b  objects constant before-b\n"
                            "message heard ( b -- )\n"
                            "behaviour hearer  on heard ( b -- )  b-data  over c@ $94 =  swap 4 = and  heard-b ! ;\n"
                            "end-behaviour\n"
                            "hearer -1 s\" hearer\" spawn") == 0, "forth_message_bytes: its words");
    id = (int)forth_pop(f);
    kind = forth_actor_kind(f, "heard");
    args[0] = forth_message_bytes(f, bytes, sizeof(bytes));
    forth_actor_send(f, -1, id, kind, args, 1);
    failed += check(eval(f, "deliver deliver  heard-b @  objects before-b -") == 0 && forth_pop(f) == 0 &&
                        forth_pop(f) == -1, "forth_message_bytes: the receiver's, freed as its handler ends");
    return failed;
}

/* a word defined again in text the host evaluates: what was compiled for the old one runs the new */
static int the_prompt(Forth *f) {
    int failed = 0;

    failed += check(eval(f, ": greeting ( -- n )  1 ;  : user ( -- n )  greeting 10 * ;") == 0, "the prompt's words");
    failed += check(eval(f, ": greeting ( -- n )  2 ;") == 0 && eval(f, "user") == 0 && forth_pop(f) == 20,
                    "a word defined again at the prompt: its callers get it");
    /* (machine code has a small word's words written into its callers, and theirs into theirs: each is made again) */
    failed += check(eval(f, ": step ( n -- m )  1+ ;  : two-steps ( n -- m )  step step ;  "
                            ": four-steps ( n -- m )  two-steps two-steps ;") == 0 &&
                        eval(f, "1 four-steps") == 0 && forth_pop(f) == 5, "words written into their callers");
    failed += check(eval(f, ": step ( n -- m )  10 + ;") == 0 && eval(f, "1 four-steps  1 two-steps") == 0 &&
                        forth_pop(f) == 21 && forth_pop(f) == 41,
                    "a word written into its callers, and they into theirs, defined again: each has the new one");
    failed += check(eval(f, ": step ( n -- m )  100 + ;") == 0 && eval(f, "1 four-steps") == 0 && forth_pop(f) == 401,
                    "... and again");
    /* (a constant's and a value's cell, a variable's address, are read in line by their callers' machine code, as a
     *  small word's words are written into them: defined again, the callers are made again too) */
    failed += check(eval(f, "10 constant size  5 value level  variable spot  : sized ( -- n )  size level + ;  "
                            ": spotted ( -- a )  spot ;") == 0 &&
                        eval(f, "sized") == 0 && forth_pop(f) == 15, "a constant and a value read in a word");
    failed += check(eval(f, "20 constant size") == 0 && eval(f, "7 value level") == 0 && eval(f, "variable spot") == 0 &&
                        eval(f, "sized  spotted spot =") == 0 && forth_pop(f) == -1 && forth_pop(f) == 27,
                    "a constant, a value, a variable defined again at the prompt: their callers get them");
    failed += check(eval(f, "9 to level  sized") == 0 && forth_pop(f) == 29, "... and the value's new cell, set");
    failed += check(eval(f, ": greeting ( -- n )") == 0 && eval(f, "3 ;") == 0 && eval(f, "user") == 0 &&
                        forth_pop(f) == 30,
                    "a definition over two lines, its callers get it once it is finished");
    failed += check(eval(f, ": greeting ( -- n )  greeting 1+ ;") == 0 && eval(f, "user greeting") == 0 &&
                        forth_pop(f) == 4 && forth_pop(f) == 30,
                    "one that calls the word it replaces: the old callers keep the old one");
    failed += check(forth_reload(f, "base64") == 0 && forth_find_vocab(f, "base64") != NULL,
                    "forth_reload: a vocabulary not loaded yet is loaded");
    failed += check(forth_reload(f, "no-such-vocabulary") == -1, "forth_reload: no such vocabulary, an error");
    return failed;
}

/* attach: the prompt's lines run as an actor, each line - and only while it runs (a frame between sees nobody) */
static int the_attached(Forth *f) {
    int failed = 0, id;

    failed += check(eval(f, "behaviour prompted end-behaviour  prompted -1 s\" prompted\" spawn") == 0, "an actor");
    id = (int)forth_pop(f);
    forth_push(f, id);
    failed += check(eval(f, "attach") == 0 && forth_actor_attached(f) == id, "attach: the prompt's actor");
    failed += check(forth_actor_self(f) == -1, "attach: between lines, nobody's");
    failed += check(eval(f, "self") == 0 && forth_pop(f) == id, "attach: a line runs as it");
    failed += check(forth_actors_attach(f, -1) == id && eval(f, "self") == 0 && forth_pop(f) == -1,
                    "forth_actors_attach: a host's console sets the prompt's actor (none)");
    failed += check(forth_actors_attach(f, id) == -1 && eval(f, "detach  self") == 0 && forth_pop(f) == -1 &&
                        forth_actor_attached(f) == -1,
                    "detach");
    return failed;
}

int main(void) {
    static const char kWords[] =
        ": failing ( -- )  {: | x :}  [: x drop  0 @ drop ;] with-scratch ;\n"   /* (fails in a region, with locals) */
        ": caller ( a b -- result sum )  {: a b :}  call-hook  a b + ;\n"   /* (its locals read after the hook) */
        ": turns ( -- ok? )  true  " TURNS_TEXT "0 do  1 2 caller  3 =  swap -1 =  and  and  loop ;\n";
    Forth *f = forth_new(DICTIONARY_BYTES);
    int failed = 0;

    forth_prim(f, "call-hook", p_call_hook);
    if (forth_prelude(f) != 0 || eval(f, kWords) != 0) {
        fprintf(stderr, "host_call: the words didn't load\n");
        return 1;
    }
    if (eval(f, "' failing") != 0) {
        return 1;
    }
    sHook = (Word *)(uintptr_t)forth_pop(f);
    forth_set_output(f, quiet, NULL);
    if (eval(f, "turns") != 0) {
        failed = 1;
    } else if (forth_pop(f) != -1) {
        failed = 1;
    }
    failed += check(!failed, "a word's frame lost to a failing hook");
    failed += the_actors(f);
    failed += the_drivers(f);
    failed += the_host_words(f);
    failed += the_system(f);
    failed += the_prompt(f);
    failed += the_attached(f);
    failed += the_long_text(f);
    forth_free(f);
    printf("host_call: %s\n", failed ? "FAILED" : "ok");
    return failed != 0;
}
