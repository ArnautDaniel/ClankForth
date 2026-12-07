\ the actor kernel: messages, behaviours, state, delivery order, safety
IN: test-actors
USING: tester actors frames ;

message ping ( n -- )
message pong ( n -- )
message hello ( -- )

state: counter-state
  cell field count
  cell field last
  1 floats field level
end-state

variable log  list log !
: note ( n -- )  log @ push ;

behaviour counting
  on ping ( n -- )  dup last !  1 count +!  note ;
  on hello ( -- )  100 note ;
end-behaviour

behaviour echoing  extends counting
  on ping ( n -- )  dup note  1+ sender send pong ;
end-behaviour

behaviour answering
  on pong ( n -- )  1000 + note ;
end-behaviour

testing no failure yet (their records are made at the first): a number names none, .failures says nothing
T{ 12 failure-error nip  12 failure-chain nip  12 failure-actor  [: .failures ;] with-output string nip -> 0 0 -1 0 }T

testing spawning and sending
actors-reset
counting counter-state s" a" spawn constant a
T{ a alive? -> -1 }T
T{ 7 a send ping  deliver  log @ length -> 1 }T
T{ a enter  count @  last @  leave-actor -> 1 7 }T

testing behaviours: inherited handlers, become
actors-reset  list log !
echoing counter-state s" e" spawn constant e
answering counter-state s" q" spawn constant q
: ask-e ( -- )  q enter  5 e send ping  leave-actor ;
T{ ask-e deliver  log @ 0 swap nth  log @ 1 swap nth -> 5 1006 }T   \ e answered q's ping
T{ e send hello deliver  log @ 2 swap nth -> 100 }T               \ (from counting)
T{ e enter  counting become  leave-actor  3 e send ping  deliver  e enter count @ leave-actor -> 1 }T

testing delivery rounds and order
actors-reset  list log !
behaviour relay
  on ping ( n -- )  dup note  dup 3 < if  1+ self send ping  else  drop  then ;
end-behaviour
relay counter-state s" r" spawn constant r
T{ 0 r send ping  1 r send ping  deliver  log @ length -> 7 }T
T{ log @ 0 swap nth  log @ 1 swap nth  log @ 2 swap nth -> 0 1 1 }T   \ round by round

testing tick and frame-end subscriptions
actors-reset  list log !
behaviour ticker
  on tick ( -- )  1 note ;
  on frame-end ( -- )  2 note ;
end-behaviour
ticker counter-state s" t" spawn constant t
t subscribe tick  t subscribe frame-end
T{ actors-frame  log @ length  log @ 0 swap nth  log @ 1 swap nth -> 2 1 2 }T
t unsubscribe tick
T{ actors-frame  log @ length -> 3 }T
testing who subscribes is counted (none: a broadcast asks nobody) - a subscriber twice over counts once, one gone
testing  or unsubscribed twice takes only itself off: the others still hear
actors-reset  list log !
ticker counter-state s" t1" spawn constant t1   ticker counter-state s" t2" spawn constant t2
ticker counter-state s" t3" spawn constant t3
t1 subscribe tick  t1 subscribe tick  t2 subscribe tick  t3 subscribe tick
T{ actors-frame  log @ length -> 3 }T
T{ t1 unsubscribe tick  t1 unsubscribe tick  actors-frame  log @ length -> 5 }T
T{ t2 kill  deliver  actors-frame  log @ length -> 6 }T
T{ t3 unsubscribe tick  actors-frame  log @ length -> 6 }T
T{ t1 subscribe tick  actors-frame  log @ length -> 7 }T

testing floats travel as cells
T{ 2.5e f>cell cell>f 2.5e f= -> -1 }T

testing safety: a field with no actor, a handler's errors don't spoil the stacks
actors-reset
T{ ' count catch -> -1 }T   \ (an error: no actor being run)
behaviour sloppy
  on ping ( n -- )  drop 1 2 3 ;            \ leaves three cells
  on hello ( -- )  5 12345 send ping ;      \ an error: no actor 12345
end-behaviour
sloppy counter-state s" s" spawn constant s
: depth-after ( -- n )  depth >r  4 s send ping  s send hello  deliver  depth r> - ;
T{ depth-after -> 0 }T
T{ s alive? -> false }T   \ (its `hello` failed with no errors actor to tell: it died of it - below, Failures)

testing last words: kill runs the actor's killed handler first; killing itself, it goes after the handler
actors-reset  list log !
behaviour mortal
  on killed ( -- )  7 note ;
  on ping ( n -- )  drop  self kill  8 note ;   \ (its fields are still there for the rest of the handler)
end-behaviour
mortal counter-state s" m" spawn constant m1
mortal counter-state s" m" spawn constant m2
T{ m1 kill  m1 alive?  log @ length  log @ 0 swap nth -> 0 1 7 }T
T{ 0 m2 send ping  deliver  m2 alive?  log @ 1 swap nth  log @ 2 swap nth -> 0 7 8 }T
testing the slots go round: one just freed isn't the next one's
actors-reset  list log !
mortal counter-state s" m" spawn constant m3
0 m3 send ping   m3 kill
mortal counter-state s" m" spawn constant m4
T{ m4 actor-slot  m3 actor-slot = -> false }T
testing an id is its actor's alone: the next to have its slot, once round, has another id
behaviour quiet  on ping ( n -- )  drop  9 note ;  end-behaviour   \ (no last words; a ping noted)
: round-to ( slot -- id )   \ (quiet ones spawned and killed till one has that slot)
    {: slot :}  actors-max 1+ 0 do  quiet counter-state s" r" spawn  dup actor-slot slot = if  unloop exit  then  kill  loop  nobody ;
m4 kill  deliver  list log !   \ (its and m3's last words, cleared)
mortal counter-state s" m" spawn constant m5
0 m5 send ping   m5 kill
m5 actor-slot round-to constant m6
T{ m6 actor-slot m5 actor-slot =  m6 m5 =  m6 alive?  m5 alive? -> true false true false }T
T{ m6 actors-max <  m5 actors-max < -> false true }T   \ (the first to have a slot has it for its id)
T{ deliver  log @ length -> 1 }T   \ (only m5's last words: its ping was not m6's)
: to-the-dead ( -- )  1 m5 send ping ;
T{ ' to-the-dead catch -> -1 }T   \ (an id whose actor is gone names nobody: an error where it is sent)
T{ 2 m6 send ping  deliver  log @ length  log @ 1 swap nth -> 2 9 }T
T{ nobody actor-slot  m6 actor-slot actors-max < -> -1 true }T
testing the table grows as actors are spawned: as many alive at once as the host allows (the tool: every slot)
: many ( n -- )  0 ?do  quiet counter-state s" many" spawn drop  loop ;
: kill-many ( -- )  begin  s" many" actor-named  dup nobody <>  while  kill  repeat  drop ;
actors-alive constant alive-before
T{ actors-max 1000 >  2000 many  actors-alive alive-before - -> true 2000 }T
T{ kill-many  actors-alive -> alive-before }T
T{ 2000 many  actors-alive alive-before -  kill-many -> 2000 }T   \ (the slots let go, taken again)

testing a handler sees only its arguments: taking more is an error, the deliverer's stack untouched
actors-reset
behaviour greedy
  on ping ( n -- )  2drop ;   \ (one too many)
end-behaviour
greedy counter-state s" g" spawn constant g
T{ 11 22  3 g send ping  deliver -> 11 22 }T

testing a failure told to the errors-to actor: who, the message, the error, the words running
actors-reset
variable told
behaviour catcher
  on actor-failed ( r -- )  told ! ;
end-behaviour
behaviour faulty
  on ping ( n -- )  drop  0 @ drop ;   \ (an error: a null address)
end-behaviour
catcher counter-state s" catcher" spawn constant ct   ct errors-to
faulty counter-state s" faulty" spawn constant fy
T{ 0 fy send ping  deliver  told @ failure-actor  told @ failure-who s" faulty" s=  told @ failure-what s" ping" s= -> fy true true }T
T{ told @ failure-error s" null address" s=  told @ failure-chain s" faulty:on ping" s= -> true true }T
T{ fy alive? -> true }T   \ (the errors actor told: what becomes of it is that one's to say)
testing the errors actor's own failure isn't told to it (it would fail again and again)
behaviour clumsy-catcher
  on actor-failed ( r -- )  drop  1 told +!  0 @ drop ;
end-behaviour
clumsy-catcher counter-state s" clumsy" spawn constant cc   cc errors-to   0 told !
T{ 0 fy send ping  deliver  deliver  told @ -> 1 }T
testing nobody to tell: the actor dies of its failure - its last words, those monitoring it told why, those linked gone
behaviour mourning
  on spawned ( -- )  ;
  on died ( id reason -- )  note note ;
end-behaviour
behaviour faulty-with-words  extends faulty
  on killed ( -- )  77 note ;
end-behaviour
nobody errors-to   0 told !   list log !
faulty-with-words counter-state s" fw" spawn constant fw
quiet counter-state s" tied" spawn constant tied
mourning counter-state s" mourner" spawn constant mo
: tie ( -- )  mo enter  fw monitor  tied monitor  leave-actor   tied enter  fw link  leave-actor ;
T{ tie  0 fw send ping  deliver  told @  fw alive?  tied alive?  mo alive? -> 0 false false true }T
T{ log @ 0 swap nth  log @ length -> 77 5 }T   \ (its last words, then two `died`s: an id and a reason each)
T{ log @ 1 swap nth  failure-error s" null address" s=  log @ 2 swap nth -> true fw }T
T{ log @ 3 swap nth  log @ 1 swap nth =  log @ 4 swap nth -> true tied }T   \ (the one linked died of the same)
testing killed, not failed: the reason is 0
quiet counter-state s" plain" spawn constant plain   list log !
: watch-plain ( -- )  mo enter  plain monitor  leave-actor ;
T{ watch-plain  plain kill  deliver  log @ 0 swap nth  log @ 1 swap nth -> 0 plain }T

testing a handler that waits: its actor busy, its messages kept for it and handled in order once it is done
actors-reset  list log !
behaviour patient
  on ping ( n -- )  dup note  2 wait  10 + note ;
  on pong ( n -- )  note ;
end-behaviour
patient counter-state s" p" spawn constant pa
T{ 1 pa send ping  2 pa send pong  deliver  log @ length  pa actor-busy?  pa actor-mail -> 1 true 1 }T
T{ 2 tick-tasks actors-frame  log @ length  pa actor-busy? -> 3 false }T   \ (its wait over: 11, then the kept 2)
T{ log @ 1 swap nth  log @ 2 swap nth -> 11 2 }T
testing the frame's own messages are missed while busy, not kept
behaviour busy-ticker
  on ping ( n -- )  drop  3 wait  1 note ;
  on tick ( -- )  5 note ;
end-behaviour
actors-reset  list log !
busy-ticker counter-state s" bt" spawn constant bt   bt subscribe tick
T{ 0 bt send ping deliver  actors-frame  1 tick-tasks actors-frame  bt actor-mail  log @ length -> 0 0 }T
T{ 2 tick-tasks actors-frame  log @ length  log @ 0 swap nth  log @ 1 swap nth -> 2 1 5 }T
testing await: the handler goes on with what it awaits; others kept for after
behaviour asking
  on hello ( -- )  1 note  await pong  note  3 note ;
  on ping ( n -- )  note ;
end-behaviour
actors-reset  list log !
asking counter-state s" ask" spawn constant ak
T{ ak send hello  deliver  ak actor-busy?  7 ak send ping  deliver  ak actor-mail -> true 1 }T
T{ 42 ak send pong  deliver  ak actor-busy?  log @ length -> false 4 }T   \ 1, 42, 3, then the kept 7
T{ log @ 1 swap nth  log @ 3 swap nth -> 42 7 }T
testing await inside catch: the handler goes on inside it; an error after it caught there
behaviour asking-safely
  on hello ( -- )  [: await pong  dup 0= abort" zero"  note ;] catch  note ;
end-behaviour
actors-reset  list log !
asking-safely counter-state s" safe" spawn constant sa
T{ sa send hello  deliver  sa actor-busy?  5 sa send pong  deliver  sa actor-busy? -> true false }T
T{ log @ length  log @ 0 swap nth  log @ 1 swap nth -> 2 5 0 }T
T{ sa send hello  deliver  0 sa send pong  deliver  log @ length  log @ 2 swap nth -> 3 -1 }T
testing await-within: it gives up after so many frames (false), or has it (true)
behaviour impatient
  on hello ( -- )  2 await-within pong  if  note  else  -1 note  then ;
end-behaviour
actors-reset  list log !
impatient counter-state s" imp" spawn constant im
T{ im send hello deliver  1 tick-tasks actors-frame  2 tick-tasks actors-frame  log @ 0 swap nth  im actor-busy? -> -1 false }T
T{ im send hello deliver  9 im send pong deliver  log @ 1 swap nth -> 9 }T
testing kill while a handler waits: its last words run, the waiting one let go
behaviour waits-long
  on ping ( n -- )  drop  100 wait  99 note ;
  on killed ( -- )  7 note ;
end-behaviour
actors-reset  list log !
waits-long counter-state s" wl" spawn constant wl
T{ 0 wl send ping deliver  wl kill  wl alive?  200 tick-tasks actors-frame  log @ length  log @ 0 swap nth -> 0 1 7 }T

testing monitor: told `died` with its id when it is gone; link: killed with it
behaviour watcher
  on spawned ( -- )  ;
  on died ( id reason -- )  drop note ;
end-behaviour
actors-reset  list log !
quiet counter-state s" w1" spawn constant watched
watcher counter-state s" w2" spawn constant watching
: watch ( -- )  watching enter  watched monitor  leave-actor ;
T{ watch  watched kill  deliver  log @ length  log @ 0 swap nth  watched = -> 1 true }T
quiet counter-state s" l1" spawn constant leader
quiet counter-state s" l2" spawn constant follower
: follow ( -- )  follower enter  leader link  leave-actor ;
T{ follow  leader kill  leader alive?  follower alive? -> 0 0 }T
quiet counter-state s" l3" spawn constant left
quiet counter-state s" l4" spawn constant stays
: follow-left ( -- )  stays enter  left link  left unlink  leave-actor ;
T{ follow-left  left kill  stays alive? -> true }T

testing a message to nobody is a dead letter, not its subscribers'
actors-reset  list log !
counting counter-state s" sub" spawn constant sb   sb subscribe ping
T{ 5 nobody send ping  deliver  log @ length -> 0 }T
T{ 5 s" not-there" actor-named send ping  deliver  log @ length -> 0 }T
T{ 6 broadcast ping  deliver  log @ length -> 1 }T

testing a number where an actor's name belongs: an error
: named-number ( -- id )  5 3 actor-named ;
T{ ' named-number catch -> -1 }T
: spawn-number ( -- id )  counting counter-state 5 3 spawn ;
T{ ' spawn-number catch -> -1 }T
T{ s" sub" actor-named  s" su" actor-named -> sb nobody }T

testing a state larger than a field's cell can say: an error where the field is declared
: far-field ( -- )  s" state: huge  70000 field far  end-state" evaluate ;
T{ ' far-field catch -> -1 }T

testing what a handler awaits with no room for it on its stack: the handler's failure, told as any other
message sixteen ( a b c d e f g h i j k l m n o p -- )
behaviour hoarding
  on hello ( -- )  250 0 do  i  loop  await sixteen ;
  on ping ( n -- )  note ;
end-behaviour
actors-reset  list log !   0 told !
catcher counter-state s" catcher" spawn constant ct2   ct2 errors-to
hoarding counter-state s" hoard" spawn constant hd
: sixteen-to ( id -- )  {: id :}  16 0 do  i  loop  id send sixteen ;
T{ hd send hello deliver  hd actor-busy?  hd sixteen-to deliver  hd actor-busy?  hd alive? -> true false true }T
T{ told @ failure-actor  told @ failure-what s" hello" s= -> hd true }T
T{ 8 hd send ping deliver  log @ length -> 1 }T   \ (and it handles the next as ever)

testing a wait far longer than there are frames
behaviour waits-for-ever
  on hello ( -- )  -1 1 rshift await-within pong  if  note  else  -1 note  then ;
end-behaviour
actors-reset  list log !
waits-for-ever counter-state s" wfe" spawn constant wf
T{ wf send hello deliver  3 tick-tasks actors-frame  wf actor-busy?  log @ length -> true 0 }T
T{ 4 wf send pong deliver  log @ 0 swap nth -> 4 }T

testing last words run while a handler waits see their own floats only (fdepth, as depth)
behaviour holds-a-float
  on hello ( -- )  1.5e  100 wait  fdrop ;
  on killed ( -- )  depth note  fdepth note ;
end-behaviour
actors-reset  list log !
holds-a-float counter-state s" hf" spawn constant hf
T{ hf send hello deliver  hf kill  log @ 0 swap nth  log @ 1 swap nth -> 0 0 }T

testing a behaviour and a state of the same name in another vocabulary are its own (a mod's), the first untouched
s" IN: test-actors-other  behaviour counting  end-behaviour  state: counter-state  cell field other-f  end-state  IN: test-actors" evaluate
T{ test-actors-other:counting counting =  test-actors-other:counter-state counter-state = -> 0 0 }T
counting counter-state s" a2" spawn constant a2
T{ 3 a2 send ping  deliver  a2 enter  count @ last @  leave-actor -> 1 3 }T


testing a handler's effect is its message's: a comment that doesn't say so is a warning
: warns ( addr len -- n )  warnings {: before :}  evaluate  warnings before - ;
T{ s" behaviour b1 on ping ( a b -- ) 2drop ; end-behaviour" warns -> 1 }T
T{ s" behaviour b2 on ping ( n -- ) 1+ ; end-behaviour" warns -> 1 }T
T{ s" behaviour b3 on ping ( n -- ) drop ; end-behaviour" warns -> 0 }T
T{ s" behaviour b4 on ping drop ; end-behaviour" warns -> 0 }T
testing sends checked as their messages have them
T{ s" : sends-ok ( id -- ) 5 swap send ping ;" warns -> 0 }T
T{ s" : sends-off ( id -- ) send ping ;" warns -> 1 }T
T{ s" : broadcasts ( -- ) broadcast hello ;" warns -> 0 }T

testing a handler that keeps its work in a variable every actor on the node shares - written, then read: another's
testing  handler may run between - is warned of; not one that only counts in it, has the others kept out, or says
testing  the variable is meant to be shared; nor one whose work is in a local or a task-variable
variable scratch   variable tally   shared-variable noted   task-variable mine   0 value setting   0 shared-value known
T{ s" behaviour k1 on ping ( n -- ) scratch !  scratch @ drop ; end-behaviour" warns -> 1 }T
: by-scratch ( n -- m )  scratch !  scratch @ 1+ ;
T{ s" behaviour k2 on ping ( n -- ) by-scratch drop ; end-behaviour" warns -> 1 }T          \ (in a word it calls)
T{ s" behaviour k3 on ping ( n -- ) [: scratch ! ;] execute  scratch @ drop ; end-behaviour" warns -> 1 }T   \ (a quotation it has)
T{ s" behaviour k4 on ping ( n -- ) to setting  setting drop ; end-behaviour" warns -> 1 }T  \ (a value, with to)
T{ s" behaviour k5 on ping ( n -- ) tally +! ; end-behaviour" warns -> 0 }T                  \ (a count: one word)
T{ s" behaviour k6 on ping ( n -- ) scratch ! ; end-behaviour" warns -> 0 }T                 \ (written only: a result left)
T{ s" behaviour k7 on ping ( n -- ) scratch @ + drop ; end-behaviour" warns -> 0 }T          \ (read only: a setting)
T{ s" behaviour k8 on ping ( n -- ) [: scratch !  scratch @ drop ;] atomically ; end-behaviour" warns -> 0 }T
T{ s" behaviour k9 on ping ( n -- ) dup noted !  noted @ drop  to known  known drop ; end-behaviour" warns -> 0 }T
T{ s" behaviour k10 on ping ( n -- ) mine !  mine @ drop ; end-behaviour" warns -> 0 }T
T{ s" behaviour k11 on ping ( n -- ) {: n | m :}  n to m  m drop ; end-behaviour" warns -> 0 }T
testing ... and a word a library runs in a handler (in-handler: a route's word, a view's): checked as one, once
: routed ( n -- )  by-scratch drop ;      : routed-well ( n -- )  1+ drop ;
T{ s" ' routed in-handler drop" warns  s" ' routed in-handler drop" warns  s" ' routed-well in-handler drop" warns -> 1 0 0 }T

testing ... however many of the node's cells the words it calls read first (a library's settings: jsondb's words,
testing  respond-file - eight were kept of a definition, and one that had them saw nothing of its own after)
variable v1  variable v2  variable v3  variable v4  variable v5  variable v6  variable v7  variable v8  variable v9
: reads-many ( -- n )  v1 @ v2 @ + v3 @ + v4 @ + v5 @ + v6 @ + v7 @ + v8 @ + v9 @ + ;
T{ s" behaviour k12 on ping ( n -- ) reads-many drop  scratch !  scratch @ drop ; end-behaviour" warns -> 1 }T
: reads-then-works ( n -- )  reads-many drop  scratch !  scratch @ drop ;
T{ s" ' reads-then-works in-handler drop" warns -> 1 }T
testing ... a definition dropped (an error in it) and the note of a quotation it had with it: a word made after has
testing  its own, and those there before are found still
T{ s" : dropped ( n -- ) [: scratch !  scratch @ drop ;] execute  no-such-word ;" ' evaluate catch nip nip 0<> -> true }T
: by-scratch-after ( n -- m )  scratch !  scratch @ 1+ ;
T{ s" behaviour k18 on ping ( n -- ) by-scratch-after drop ; end-behaviour" warns -> 1 }T
T{ s" behaviour k19 on ping ( n -- ) by-scratch drop ; end-behaviour" warns -> 1 }T
T{ s" behaviour k20 on ping ( n -- ) drop  reads-many drop ; end-behaviour" warns -> 0 }T
testing ... a byte kept and read back (c! c@): work kept there too
variable flagged
T{ s" behaviour k13 on ping ( n -- ) flagged c!  flagged c@ drop ; end-behaviour" warns -> 1 }T
testing in-handler with nothing on the stack: a stack underflow (it read the cell under the stack)
T{ [: in-handler ;] catch 0<>  error-message s" underflow" s-find 0>= -> true true }T
testing a warning that is an error (strict!): the behaviour whole all the same - every handler of it there, none
testing  left out, the next behaviour's definition not inside this one's
message pong ( n -- )
variable ponged
: strictly ( a n -- failed? )  true strict!  ['] evaluate catch  false strict!  dup if  nip nip  then  0<> ;
T{ s" behaviour k16 on pong ( n -- ) ponged ! ;  on ping ( n -- ) scratch !  scratch @ ponged ! ;  end-behaviour" strictly -> true }T
k16 -1 s" k16" spawn constant a16
T{ 5 a16 send pong  deliver  ponged @ -> 5 }T   \ (the handler defined before the one warned of: there)
T{ s" behaviour k17 on ping ( n -- ) drop ; end-behaviour" warns -> 0 }T

testing last words run as their actor: self, its state's fields
state: last-words-state  cell field said-last  end-state
variable last-self
behaviour last-worder
  on killed ( -- )  self last-self !  7 said-last ! ;
end-behaviour
last-worder last-words-state s" lw" spawn constant lw
T{ 0 last-self !  lw kill  last-self @ lw = -> true }T

testing actors-reset in an actor's last words: an error, not the kernel freed under it
actors-reset
behaviour resets-dying  on killed ( -- )  actors-reset ;  end-behaviour
resets-dying -1 s" rd" spawn constant rd
T{ rd kill  rd alive? -> false }T
testing a state defined again, larger: its live actors' states grow (zeroed)
state: growing  cell field g1  end-state
quiet growing s" grows" spawn constant grows
state: growing  cell field g1  1000 field g2  end-state
T{ grows enter  g2 999 + c@  42 g2 !  g2 @  leave-actor -> 0 42 }T
testing extends: a behaviour can't extend itself, nor one that extends it
T{ s" behaviour loops-back extends loops-back end-behaviour" ' evaluate catch nip nip -> -1 }T
testing a long chain of links: killed in a loop, not by recursion
behaviour chained  end-behaviour
: chain-of ( n -- first )  {: n | first prev :}
    chained -1 s" c" spawn dup to first to prev
    n 1 ?do  chained -1 s" c" spawn {: a :}  a enter  prev link  leave-actor  a to prev  loop  first ;
variable chain-first
T{ 5000 chain-of chain-first !  actors-alive  chain-first @ kill  actors-alive - -> 5000 }T
testing errors-to: an actor here (another node's address is an error)
T{ $700000000 ' errors-to catch nip -> -1 }T

testing a handler's objects: freed as it ends, but those it rescues - kept by its actor (with what they hold) till it dies
message made ( -- )
message keep-one ( -- )
message tell ( s -- )
message tell-kept ( s -- )
state: holder-state  cell field held  end-state
variable seen
behaviour holding
  on made ( -- )  { 1 2 3 } drop  s" scratch" >string 2drop ;
  on keep-one ( -- )  { s" a" >string drop  s" b" >string drop } rescue held ! ;
  on tell ( s -- )  string nip seen ! ;
  on tell-kept ( s -- )  rescue held ! ;
end-behaviour
actors-reset
holding holder-state s" h" spawn constant h1
T{ objects  h1 send made  deliver  objects - -> 0 }T
T{ objects  h1 send keep-one  deliver  objects swap -  h1 actor-objects -> 3 3 }T
T{ h1 enter  held @ 1 swap nth string  leave-actor  s" b" s= -> true }T
T{ objects  h1 kill  objects - -> 3 }T

testing a message takes the objects it carries from a scratch region: the receiving handler's (freed after it, or rescued)
variable target
behaviour sending
  on made ( -- )  s" hello" >string drop  target @ send tell ;
  on keep-one ( -- )  s" kept" >string drop  target @ send tell-kept ;
end-behaviour
actors-reset
holding holder-state s" h" spawn  target !
sending holder-state s" s" spawn constant s1
T{ objects  s1 send made  deliver  objects -  seen @ -> 0 5 }T
T{ objects  s1 send keep-one  deliver  objects swap -  target @ actor-objects  s1 actor-objects -> 1 1 0 }T
T{ target @ enter  held @ string  leave-actor  s" kept" s= -> true }T

testing a broadcast's object: each subscriber sees it, freed after the last
message shout ( s -- )
variable heard
behaviour listening
  on shout ( s -- )  string nip heard +! ;
end-behaviour
behaviour shouting
  on made ( -- )  s" hey" >string drop  broadcast shout ;
end-behaviour
actors-reset  0 heard !
listening holder-state s" l1" spawn  subscribe shout
listening holder-state s" l2" spawn  subscribe shout
shouting holder-state s" sh" spawn constant sh
T{ objects  sh send made  deliver  objects -  heard @ -> 0 6 }T

testing a message's objects never delivered are let go: a dead letter, mail of an actor killed
behaviour sending-to-the-dead
  on made ( -- )  s" lost" >string drop  target @ send tell  target @ kill ;
end-behaviour
behaviour slow-holding
  on made ( -- )  2 wait ;
  on tell ( s -- )  string nip seen ! ;
end-behaviour
actors-reset
holding holder-state s" h" spawn  target !
sending-to-the-dead holder-state s" sd" spawn constant sd
T{ objects  sd send made  deliver  objects - -> 0 }T
slow-holding holder-state s" slow" spawn  target !
sending holder-state s" s" spawn constant s2
T{ objects  target @ send made  s2 send made  deliver  objects swap -  target @ actor-mail -> 1 1 }T
T{ objects  target @ kill  objects - -> 1 }T

testing a message kept while its receiver is busy: its objects kept with it, the handler's once delivered
slow-holding holder-state s" slow" spawn  target !
0 seen !
T{ objects  target @ send made  s2 send made  deliver  objects swap - -> 1 }T
T{ objects  2 tick-tasks actors-frame  objects -  seen @ -> 1 5 }T

testing a handler that waits keeps what it made till it ends
behaviour waiting-maker
  on made ( -- )  { 1 2 } drop  2 wait ;
end-behaviour
waiting-maker holder-state s" wm" spawn constant wm
T{ objects  wm send made  deliver  objects swap -  wm actor-objects -> 1 1 }T
T{ objects  2 tick-tasks actors-frame  objects -  wm actor-objects -> 1 0 }T

testing rescue-actor: kept by the actor through its handler's failure - its last words see it
message fail ( -- )
behaviour failing
  on fail ( -- )  s" last" >string drop  rescue-actor held !  0 @ drop ;
  on killed ( -- )  held @ string nip seen ! ;
end-behaviour
failing holder-state s" fa" spawn constant fa
T{ 0 seen !  objects  fa send fail  deliver  objects -  seen @  fa alive? -> 0 4 0 }T
T{ s" outside" >string drop rescue-actor dup object? swap dispose -> true }T   \ (no actor: kept till dispose)
testing rescue-handler: out of a with-scratch, as far as the handler's own region - there after the scratch ends,
testing  gone with the handler (not the actor's to keep)
message scratched ( -- )
variable still-there
behaviour scratcher
  on scratched ( -- )
      0 {: s :}  [: s" kept a while" >string drop rescue-handler to s  { 1 2 } drop ;] with-scratch
      s object?  s string s" kept a while" s=  and still-there ! ;
end-behaviour
scratcher -1 s" scratcher" spawn constant scratching
: scratched-kept ( -- there? by-actor in-all )   \ what the handler saw, and what is left of it after
    objects  scratching actor-objects {: all its :}
    scratching send scratched  deliver
    still-there @  scratching actor-objects its -  objects all - ;
T{ scratched-kept -> true 0 0 }T
scratching kill

testing a map's key rescued by an actor, or sent: the map's still - the actor gone, the key stays (freed with its map)
message take-key ( k -- )
behaviour key-taker
  on take-key ( k -- )  rescue-actor drop ;
end-behaviour
variable key-map  <map> key-map !   1 s" alpha" key-map @ s-at!
: the-key ( -- s )  key-map @ keys 0 swap nth ;
key-taker holder-state s" kt" spawn constant kt
T{ the-key kt send take-key  deliver  kt kill deliver  the-key object?  s" alpha" key-map @ s-at -> true 1 true }T
key-map @ dispose

testing one object in two messages: the first delivered or dropped with what holds it, the second still has it
message carry ( x -- )
variable carried
behaviour carrier
  on carry ( x -- )  object? carried ! ;
end-behaviour
carrier holder-state s" ca" spawn constant ca
carrier holder-state s" cb" spawn constant cb
: two-messages ( -- )  [: " shared" {: s :}  { s } ca send carry  s cb send carry ;] with-scratch ;
T{ 0 carried !  two-messages  ca kill  deliver  carried @ -> true }T

testing await: a message of its kind that came while the handler ran (kept in the mail) is taken, not waited for
message q-ask ( -- )
message q-start ( id -- )
message q-one ( n -- )
message q-two ( n -- )
variable q-got
behaviour q-answering  on q-ask ( -- )  2 sender send q-two  1 sender send q-one ;  end-behaviour
behaviour q-asking
  on q-start ( id -- )  send q-ask  await q-one  await q-two  10 * +  q-got ! ;   \ (q-two first: kept)
end-behaviour
q-answering holder-state s" qa" spawn constant qa
q-asking holder-state s" qk" spawn constant qk
: q-frames ( -- )  5 0 do  actors-frame  loop ;
T{ 0 q-got !  qa qk send q-start  q-frames  q-got @  qk actor-busy?  qk actor-mail -> 21 false 0 }T

testing a field compiled before its state was defined again without it: an error, not past the state
state: shrinking  cell field sh-a  cell field sh-b  end-state
: poke-sh-b ( -- )  99 sh-b ! ;
behaviour sh-nothing  end-behaviour
sh-nothing shrinking s" sh" spawn constant sh
state: shrinking  cell field sh-a  end-state
: poke-old-b ( -- )  sh enter  ['] poke-sh-b catch  leave-actor ;
T{ poke-old-b -> -1 }T

testing a monitor its watcher's death takes off the watched one's list (else, the id given again, a stranger told)
behaviour still  end-behaviour
behaviour watching-one  on died ( id reason -- )  2drop ;  end-behaviour
still holder-state s" st" spawn constant watched
watching-one holder-state s" w1" spawn constant first-watcher
first-watcher enter  watched monitor  leave-actor
: watchers-line ( -- s )  [: watched .actor ;] with-output ;
: has? ( s a n -- flag )  rot string 2swap s-find 0>= ;
: listed? ( -- flag )  watchers-line  first-watcher s" watchers: {}" format has? ;
T{ listed? -> true }T
first-watcher kill
T{ listed? -> false }T
watched kill

testing looking at a running actor: .actor, .mail, .behaviour, see-handler, .failures - one fact a line
message poke ( s -- )
state: looked-state  cell field looked  end-state
behaviour lookable
  on poke ( s -- )  string >string drop  rescue looked ! ;   \ (its own copy, kept)
  on ping ( n -- )  drop  3 wait ;
end-behaviour
actors-reset
lookable looked-state s" looked-at" spawn constant la
s" hello" >string drop la send poke  deliver
: says? ( s a n -- flag )  {: s a n :}  s string a n s-find 0>=  s dispose ;
T{ [: la .actor ;] with-output s" name: looked-at" says? -> true }T
T{ [: la .actor ;] with-output s" handles: ping poke" says? -> true }T
T{ [: la .actor ;] with-output s" objects: 1" says? -> true }T
T{ [: la .state ;] with-output s\" looked \"hello\"" says? -> true }T   \ (an object shown as what it is)
1 la send ping  2 la send ping  deliver
T{ [: la .actor ;] with-output s" busy: in `on ping`" says? -> true }T
T{ [: la .mail ;] with-output s" kept: ping 2" says? -> true }T
T{ [: lookable .behaviour ;] with-output s" on poke ( 1 )" says? -> true }T
T{ [: lookable poke see-handler ;] with-output s" rescue looked !" says? -> true }T
failing holder-state s" fails" spawn constant fl
fl send fail  deliver
T{ [: .failures ;] with-output s" fails (" says? -> true }T
T{ [: .failures ;] with-output s" in `on fail`: null address" says? -> true }T

testing a handler that holds its node: said (slow-handler-ms!), naming the actor and its handler; under it, nothing
message grind ( -- )
behaviour grinding  on grind ( -- )  [: 0  3000000 0 do  1+  loop  drop ;] atomically ;  end-behaviour   \ (atomically: no slice ends in it)
grinding -1 s" grinder" spawn constant grinder
: ground ( -- s )  [: grinder send grind  deliver ;] with-output ;
: has? ( s a n -- flag )  rot string 2swap s-find 0>= ;
1 slow-handler-ms!
T{ ground s" slow: grinder's `on grind` held its node" has? -> true }T
1000000 slow-handler-ms!
T{ ground s" slow:" has? -> false }T
200 slow-handler-ms!
grinder kill

testing .handler-times: each handler that has run, with its runs and time; timed: a word's time and objects left
message tick-tock ( -- )
behaviour timed-one  on tick-tock ( -- ) ;  end-behaviour
handler-times-reset
timed-one -1 s" timed-one" spawn constant timed-a
timed-a send tick-tock  timed-a send tick-tock  deliver
: times-said ( -- s )  ['] .handler-times with-output ;
: said-in? ( s a n -- flag )  rot string 2swap s-find 0>= ;
T{ times-said s" timed-one" said-in?  times-said s" tick-tock" said-in? -> true true }T
: makes-one ( -- )  s" kept" >string 2drop ;
: timed-said ( -- s )  [: ['] makes-one timed ;] with-output ;
T{ timed-said s" ms, +1 objects" said-in? -> true }T
timed-a kill

testing .handler-times keeps as many handlers as have run (its table grows): twenty of one behaviour, each said
message tt00 ( -- )
message tt01 ( -- )
message tt02 ( -- )
message tt03 ( -- )
message tt04 ( -- )
message tt05 ( -- )
message tt06 ( -- )
message tt07 ( -- )
message tt08 ( -- )
message tt09 ( -- )
message tt10 ( -- )
message tt11 ( -- )
message tt12 ( -- )
message tt13 ( -- )
message tt14 ( -- )
message tt15 ( -- )
message tt16 ( -- )
message tt17 ( -- )
message tt18 ( -- )
message tt19 ( -- )
behaviour timed-many
  on tt00 ( -- ) ;
  on tt01 ( -- ) ;
  on tt02 ( -- ) ;
  on tt03 ( -- ) ;
  on tt04 ( -- ) ;
  on tt05 ( -- ) ;
  on tt06 ( -- ) ;
  on tt07 ( -- ) ;
  on tt08 ( -- ) ;
  on tt09 ( -- ) ;
  on tt10 ( -- ) ;
  on tt11 ( -- ) ;
  on tt12 ( -- ) ;
  on tt13 ( -- ) ;
  on tt14 ( -- ) ;
  on tt15 ( -- ) ;
  on tt16 ( -- ) ;
  on tt17 ( -- ) ;
  on tt18 ( -- ) ;
  on tt19 ( -- ) ;
end-behaviour
handler-times-reset
timed-many -1 s" timed-many" spawn constant timed-m
timed-m send tt00  timed-m send tt01  timed-m send tt02  timed-m send tt03  timed-m send tt04  timed-m send tt05  timed-m send tt06  timed-m send tt07  timed-m send tt08  timed-m send tt09  timed-m send tt10  timed-m send tt11  timed-m send tt12  timed-m send tt13  timed-m send tt14  timed-m send tt15  timed-m send tt16  timed-m send tt17  timed-m send tt18  timed-m send tt19  deliver
T{ times-said s" tt00" said-in?  times-said s" tt16" said-in?  times-said s" tt19" said-in? -> true true true }T
timed-m kill

testing sender after an await answered from the mail kept (the reply came before the await): who sent the reply
message sw-reply ( n -- )
message sw-ask ( yields -- )
message sw-poke ( dst -- )
shared-variable sw-sender
behaviour sw-asker
    on sw-ask ( yields -- )  0 ?do  yield  loop  await sw-reply drop  sender sw-sender ! ;
end-behaviour
behaviour sw-replier
    on sw-poke ( dst -- )  7 swap send sw-reply ;
end-behaviour
sw-asker -1 s" sw-asker" spawn constant sw-a
sw-replier -1 s" sw-replier" spawn constant sw-c
: sender-seen ( yields -- id )  -1 sw-sender !  sw-a send sw-ask  deliver  sw-a sw-c send sw-poke  8 0 do  deliver  loop  sw-sender @ ;
T{ 0 sender-seen sw-c =  2 sender-seen sw-c = -> true true }T
sw-a kill  sw-c kill

testing actor-type of an address on another node: no actor of this node's (not the one with its id here)
: far-type ( -- type )  sw-asker -1 s" near" spawn {: a :}  7 32 lshift a or actor-type  a kill  deliver ;
T{ far-type  nobody actor-type -> -2 -2 }T

testing self kill: what follows it in the handler runs to its end, however many of its slices that is
message sw-leave ( n -- )
shared-variable sw-counted
behaviour sw-leaving
    on sw-leave ( n -- )  {: n :}  self kill  n 0 ?do  1 sw-counted +!  loop ;
end-behaviour
: counted-after-kill ( n -- counted alive? )
    0 sw-counted !  sw-leaving -1 s" sw-leaving" spawn {: n a :}  n a send sw-leave  200 0 do  deliver  loop
    sw-counted @  a alive? ;
T{ slice-steps 10 * counted-after-kill -> slice-steps 10 * false }T

testing restart in a handler: what the word it starts over in makes is the actor's still (it was the program's, for ever)
message sw-again ( -- )
: sw-makes ( -- )  50 0 do  s" made after restart" >string 2drop  loop ;
behaviour sw-restarter
    on sw-again ( -- )  ['] sw-makes restart ;
end-behaviour
: restart-leaves ( -- n )
    objects {: before | a :}  sw-restarter -1 s" sw-restarter" spawn to a
    a send sw-again  20 0 do  deliver  loop  a kill  deliver  objects before - ;
T{ restart-leaves -> 0 }T

testing a message declared again with another number of arguments: a warning (one name is one message everywhere)
message sw-twice ( a -- )
: warned ( a n -- warnings )  {: a n :}  warnings  [: a n evaluate ;] with-output dispose  warnings swap - ;
T{ s" message sw-twice ( a -- )" warned -> 1 }T        \ (its name defined again: said, as any word's)
T{ s" message sw-twice ( a b -- )" warned -> 2 }T      \ (... and its arguments another number)

testing .actors: each actor's objects and what is queued for it, as before (now one walk of the objects for them all)
state: sw-holding  cell field sw-held  end-state
message sw-idle ( -- )
behaviour sw-holder
    on spawned ( -- )  list rescue sw-held !  3 0 do  s" kept" >string drop rescue sw-held @ push  loop ;
    on sw-idle ( -- ) ;
end-behaviour
: actors-said ( -- s )  sw-holder sw-holding s" sw-holder" spawn {: a :}  deliver  a send sw-idle
    [: .actors ;] with-output  deliver  a kill  deliver ;
T{ actors-said s" sw-holder        sw-holding       1 handled, 1 queued, 4 objects (1 KB)" said-in? -> true }T

testing a receipt: ask-receipt answered by the kernel as its turn comes - what was sent before it handled - on any
testing  behaviour (none handles it), the answer `receipt ( addr -- )` naming who got there
message rc-job ( -- )   message rc-go ( target -- )
variable rc-done   variable rc-seen-done   variable rc-from
behaviour rc-slow  on rc-job ( -- )  3 0 do  yield  loop  1 rc-done +! ;  end-behaviour
behaviour rc-asker
    on rc-go ( target -- )
        {: t :}  t send rc-job  t send rc-job  t send rc-job  t send ask-receipt
        await receipt rc-from !  rc-done @ rc-seen-done ! ;
end-behaviour
rc-slow -1 s" rc-slow" spawn constant rc-target
rc-asker -1 s" rc-asker" spawn constant rc-asking
: rc-run ( -- )  0 rc-done !  -1 rc-seen-done !  rc-target rc-asking send rc-go  200 0 do  round drop  loop ;
T{ rc-run  rc-seen-done @  rc-from @ rc-target address = -> 3 true }T

testing a long walk of C's gives way in its middle: map-each of a big map, sort-by and sort of a long list - another
testing  actor's message handled in the same round, the walker still busy (it was one turn, its node held, before).
testing  Threaded (no machine code: ARM64, CLANKFORTH_THREADED) a word of C's can't stop in its middle: one turn still
: native-here? ( -- flag )  [: ;] native? ;
<map> rescue-all constant big-map   : fill-map ( -- )  200000 0 do  i i big-map at!  loop ;   fill-map
list rescue-all constant big-list   : fill-list ( -- )  300000 0 do  300000 i - big-list push  loop ;   fill-list
variable walk-sum   shared-variable pinged
message walk-map ( -- )   message sort-big ( -- )   message sort-plain ( -- )   message tap ( -- )
behaviour walker
    on walk-map ( -- )  0 walk-sum !  big-map [: + walk-sum +! ;] map-each ;
    on sort-big ( -- )  big-list [: > ;] sort-by ;
    on sort-plain ( -- )  big-list sort ;
end-behaviour
behaviour tapped  on tap ( -- )  1 pinged +! ;  end-behaviour
walker -1 s" walker" spawn constant wk   tapped -1 s" tapped" spawn constant tp
: settled ( -- )  begin  wk actor-busy?  while  deliver  repeat ;
: walk-gives-way? ( xt -- busy? pinged )   \ (the walk's message, then a tap: after one round, is the walker still at it?)
    {: xt :}  0 pinged !  xt execute  tp send tap  deliver  wk actor-busy?  pinged @  settled ;
T{ [: wk send walk-map ;] walk-gives-way?  walk-sum @ -> native-here? 1 200000 199999 * }T
T{ [: wk send sort-big ;] walk-gives-way?  0 big-list nth  big-list length 1- big-list nth -> native-here? 1 300000 1 }T
: unsorted ( -- )  big-list [: > ;] sort-by  big-list [: drop 0 ;] map drop  big-list [: > ;] sort-by ;   \ (back to 300000 ... 1)
unsorted
T{ [: wk send sort-plain ;] walk-gives-way?  0 big-list nth -> native-here? 1 1 }T

test-summary
