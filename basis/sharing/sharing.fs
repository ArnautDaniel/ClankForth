\ sharing.fs - what a node's actors share: one look for many askers, and a value replaced while others read it.
\
\   s" company:7" 2000 [: ... load-document ;] once-per ( -- v )   the first asker runs it; the rest, within 2 s
\                                                                    (or while it runs), take its answer
\   shared-variable lookups
\   v lookups shared-swap!          a value put in for every actor of the node (a copy of its own), the old let go
\   lookups shared@ ( -- v )        a copy, the caller's (its region's)
\   [: ... ;] lookups shared-with   xt ( v -- ) given the value itself, no copy - nothing may wait inside it
\
\ Values are JSON's (numbers, strings, maps, lists ...). The node's: each node has its own.
IN: sharing
USING: system json accessors ;

<PRIVATE
\ a key's look: when its value was made (ms), the value (the node's copy; a number as it is), whether one is making it
TUPLE: once-entry  made-at kept busy ;
<map> rescue-all constant looks
2 constant made-now   1 constant fresh   0 constant run-it   \ (what a look found)
10 constant wait-step-ms   \ (one waiting for another's look: how often it looks again)
: kept-copy ( v -- v' )  dup object? if  json-copy rescue-all  then ;   \ (the node's, till it is let go)
: let-go ( v -- )  dup object? if  json-free  else  drop  then ;
\ the key's entry looked at (atomically: no other actor between): fresh - a copy of its value; being made - wait;
\ else it is ours to make (marked so)
: look ( key n ms -- v fresh | made-now | run-it )
    {: ka kn ms :}
    ka kn looks s-at 0= if
        0 0 true <once-entry> rescue-all  ka kn looks s-at!  run-it exit
    then {: e :}
    e busy>> if  made-now exit  then
    ms-now e made-at>> - ms < if  e kept>> json-copy  fresh exit  then
    e true >>busy drop  run-it ;
: made ( v key n -- )   \ (atomically) the look's value kept, the one before let go
    {: v ka kn :}  ka kn looks s-at drop {: e :}
    e kept>> let-go  v kept-copy e swap >>kept drop  e ms-now >>made-at drop  e false >>busy drop ;
: failed ( key n -- )  looks s-at if  false >>busy drop  then ;   \ (atomically) the next asker makes it
PRIVATE>

\ xt ( -- v ) run once for many askers of the node: the first runs it; those that ask while it runs, or within ms
\ after, take its answer (a copy each, their own) - n pages open on one company, one look at it for a notice. One
\ that fails: thrown to its asker; the next asker runs it again.
: once-per ( key n ms xt -- v )
    {: ka kn ms xt | v state :}
    begin
        [: ka kn ms look  dup fresh = if  swap to v  then  to state ;] atomically
        state made-now =
    while  wait-step-ms sleep-ms  repeat
    state fresh = if  v exit  then
    xt catch ?dup if  [: ka kn failed ;] atomically  throw  then  to v
    [: v ka kn made ;] atomically
    v ;
\ the key's look forgotten (its value let go): the next asker makes it again - a write that makes it wrong
: once-forget ( key n -- )
    {: ka kn :}
    [:  ka kn looks s-at if  {: e :}  e busy>> 0= if  e kept>> let-go  ka kn looks s-delete-at  then  then ;] atomically ;

\ ---- a value replaced while others read it ----
\ v put in a shared-variable for the node's actors - a copy of its own, kept till it is replaced; the value before it
\ let go (no actor reads it then: shared@ takes copies, shared-with reads it with no other actor between)
: shared-swap! ( v var -- )
    {: v var :}  v kept-copy {: c :}  [: var @ {: old :}  c var !  old let-go ;] atomically ;
\ the value - a copy, the caller's (in its region, as a handler's things are); 0 if none was put in
: shared@ ( var -- v )  {: var | v :}  [: var @ json-copy to v ;] atomically  v ;
\ xt ( v -- ) given the value itself, no copy - no other actor runs meanwhile, so it can't be replaced while xt
\ reads it: keep xt short, and nothing that waits (a file, a message, a sleep) inside it
: shared-with ( xt var -- )  {: xt var :}  [: var @ xt execute ;] atomically ;
