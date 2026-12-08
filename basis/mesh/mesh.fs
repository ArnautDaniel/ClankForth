\ mesh.fs - a small mesh for a flock: drones (255 at most) and a ground station that say events to each other over
\ slow radios (LoRa), every packet sealed with the flock's one key. A drone is an actor of this behaviour between
\ the program's own actor and a radio's:
\   kit boot app radio mesh-node ( -- node )            a drone's mesh actor (kit: mesh.keys')
\   body event group node send mesh-say                 an event to a group (0: everyone), from drone to drone
\   body event id sure node send mesh-tell              to one (sure: said again until it says it has it)
\   on mesh-event ( body event source -- )              the program's actor hears what was said
\ How it carries them (docs/mesh.md):
\ - **Flooding.** A packet heard for the first time is said again, after a short wait of chance length, unless a
\   neighbour was heard saying it first; each time one hop fewer is left to it. No routes are learnt or kept.
\ - **A packet** is 6 bytes of header (who, to whom, the sender's start and count - never the same twice under a
\   key - flags and hops left), then the event's byte and body sealed, and 4 bytes that prove it the flock's
\   (AES-128-CCM). An event with a place (`>place`: 8 bytes) is 19 bytes on the air.
\ - **A drone down** - it says so itself (`mesh-down`), or the ground station orders it (`mesh-revoke`) - is shut
\   out by every drone that hears of it: the key changes to one the drone can't work out (mesh.keys). The proof is
\   passed on to whoever lacks it: a beacon carries two bytes that say which drones its sender knows down, and
\   neighbours whose differ tell each other what they have.
\ A radio is an actor that takes `radio-send` and gives `radio-heard` (mesh.air: one made up, for tests).
IN: mesh
USING: actors system net crypto accessors mesh.keys ;

message mesh-start ( kit boot app radio -- )   \ boot: a count of this drone's starts, kept by its host (0 to 255)
message mesh-say ( body event group -- )       \ an event (16 to 255) with its body (a string) to a group
message mesh-tell ( body event id sure -- )    \ ... to one drone or the ground station; sure: until it is had
message mesh-here ( place -- )                 \ where this drone is (`>place`), for its beacons
message mesh-beacons ( ms -- )                 \ a beacon every ms (0: none)
message mesh-join ( group -- )                 \ a group (1 to 255) joined: its packets heard and passed on
message mesh-leave ( group -- )
message mesh-down ( -- )                       \ this drone says itself down, and says no more
message mesh-revoke ( id signature -- )        \ the ground station's order (mesh.keys' down-order)
message mesh-event ( body event source -- )    \ to the program's actor: what was said (event 0: a beacon's place)
message mesh-revoked ( id -- )                 \ ... a drone is down
message mesh-lost ( body event id -- )         \ ... a sure event given up (too many waiting)
message mesh-boot ( boot -- )                  \ ... the count of starts went up (the counter wrapped): keep it
message radio-send ( packet -- )               \ to a radio: these bytes on the air
message radio-heard ( packet -- )              \ from a radio: these were heard

0 constant beacon-event        \ the events the mesh keeps to itself: a beacon ...
1 constant got-event           \ ... a sure event had
16 constant first-event        \ the program's are from here

5 value mesh-hops              \ hops a packet is given (7 at most)
300 value relay-wait-ms        \ a packet is passed on after a wait of chance length up to this
2000 value sure-wait-ms        \ a sure event is said again after this, then twice it, and so on up to ...
60000 value sure-wait-most-ms
32 value sure-most             \ sure events waiting at once: past it the oldest is given up
5000 value ask-wait-ms         \ which drones are down is asked of neighbours no oftener than this

\ a place as 8 bytes: latitude and longitude in millionths of a degree (3 bytes each: 1.2 m and 2.4 m), metres
\ above the sea (2 bytes: -1000 to 64535)
: >place ( lat lon alt -- place )
    {: lat lon alt :}  <bytes> {: b :}
    lat 90000000 + $ffffff 180000000 */  lon 180000000 + $ffffff 360000000 */  {: la lo :}
    alt 1000 + 0 max $ffff min {: al :}
    la 16 rshift b b-push  la 8 rshift $ff and b b-push  la $ff and b b-push
    lo 16 rshift b b-push  lo 8 rshift $ff and b b-push  lo $ff and b b-push
    al 8 rshift b b-push  al $ff and b b-push
    b b>string drop ;
: place> ( place -- lat lon alt )
    {: p :}  p length 8 <> abort" mesh: a place is 8 bytes"
    p 0 3 be> 180000000 $ffffff */ 90000000 -   p 3 6 be> 360000000 $ffffff */ 180000000 -   p 6 8 be> 1000 - ;

<PRIVATE
6 constant header-bytes        \ source, destination, start, count (2), flags and hops
2 constant print-bytes         \ a beacon's fingerprint, after its header
4 constant tag-bytes           \ the tag that proves a packet the flock's
13 constant nonce-bytes
5 constant at-flags
$07 constant hops-mask         \ the header's last byte: hops left ...
$08 constant to-one            \ ... the destination is an id (else a group) ...
$10 constant sure-flag         \ ... to be answered (a count of the sender's follows the event's byte) ...
$20 constant beacon-flag       \ ... a beacon (its sender's fingerprint follows the header, unsealed) ...
$40 constant plain-flag        \ ... not sealed: what proves itself (a drone down), read whatever key one has
1 constant plain-secret        \ a plain packet's kinds: a drone's own secret shown (id, 16 bytes) ...
2 constant plain-order         \ ... the ground station's order (id, 64 bytes) ...
3 constant plain-have          \ ... the drones the sender knows down (32 bytes)
32 constant window             \ counts behind a sender's highest still told apart (older: taken as heard)
8 constant got-kept            \ sure events of each sender remembered as had

TUPLE: relay  timer packet ;               \ a packet to pass on when its timer fires
TUPLE: waiting  body event id wait timer ; \ a sure event not yet had
0 constant due-relay           \ what a timer is for: a relay (of this packet's key) ...
1 constant due-sure            \ ... a sure event said again (its count) ...
2 constant due-once            \ ... a packet said once (itself)
TUPLE: due  kind what ;

state: mesh-state
    cell field kit          \ this drone's kit (mesh.keys)
    cell field me           \ its id
    cell field boot         \ its count of starts ...
    cell field count        \ ... and of packets since: the two never the same twice under one key
    cell field app          \ the program's actor
    cell field radio
    cell field key          \ the flock's key now
    cell field down         \ the drones down (an id set) ...
    cell field proofs       \ ... and what proves each (a map: id -> a plain packet's content)
    cell field gone         \ this drone is down itself
    cell field groups       \ the groups it is of (an id set)
    cell field highest      \ each sender's highest count heard (a map: id -> start and count) ...
    cell field heard        \ ... and which of the window counts before it were (a map: id -> bits)
    cell field relays       \ packets waiting to be passed on (a map: packet key -> relay)
    cell field sures        \ sure events not yet had (a map: count -> waiting) ...
    cell field sure-count   \ ... the last one's count
    cell field gots         \ sure events had of each sender (a map: id -> a list of counts)
    cell field timers       \ what each timer is for (a map: timer -> due)
    cell field place        \ where it is (8 bytes), for its beacons
    cell field beacon       \ the beacons' timer (0: none)
    cell field asked        \ when the neighbours were last asked which drones are down
end-state

: keep ( obj -- obj )  rescue-actor ;
: say ( packet -- )  gone @ if  drop exit  then  radio @ send radio-send ;
: later ( kind what ms -- timer )  {: kind what ms :}  ms after {: t :}  kind what <due> keep  t timers @ at!  t ;
: soon ( -- ms )  relay-wait-ms 1 max random 1+ ;   \ a wait of chance length: neighbours don't all speak at once

\ ---- packets ----
: flags ( packet -- flags )  at-flags swap nth ;
: flag? ( packet flag -- flag )  swap flags and 0<> ;
: head-bytes ( packet -- n )  beacon-flag flag? if  header-bytes print-bytes +  else  header-bytes  then ;
: source ( packet -- id )  0 swap nth ;
: destination ( packet -- id )  1 swap nth ;
: stamp ( packet -- n )  2 5 be> ;                  \ its sender's start and count, as one number
: packet-key ( packet -- n )  0 5 be> ;             \ what tells it from every other: source, destination, stamp
\ what is sealed with a packet but not hidden: its head, the hops left out (they change on the way)
: checked ( packet -- b )
    {: p :}  p 0 p head-bytes subseq <bytes> like {: b :}  at-flags b nth hops-mask invert and  at-flags b nth!  b ;
: nonce ( packet -- b )
    {: p :}  <bytes> {: b :}  0 p nth b b-push  p 2 5 b b-append-seq  nonce-bytes b b-resize  b ;
\ a packet's head as bytes to go on with: flags without hops, hops given
: head ( flags destination hops -- b )
    {: flags destination hops :}  <bytes> {: b :}
    count @ 1+ $ffff and count !
    count @ 0= if  boot @ 1+ $ff and boot !  boot @ app @ send mesh-boot  then   \ (wrapped: as a new start)
    me @ b b-push  destination b b-push  boot @ b b-push  count @ 8 rshift b b-push  count @ $ff and b b-push
    flags hops or b b-push  b ;
\ the content sealed after a head (the print between them, a beacon's): the packet, a new string
: sealed ( content b -- packet )
    {: content b :}  b b>string drop {: h :}
    key @ string  h nonce b-data  h checked b-data  content string  tag-bytes aes-ccm-seal {: s n :}
    s string b b-append  b b>string drop ;
\ a packet's content, if it is the flock's
: opened ( packet -- content true | false )
    {: p :}  p length  p head-bytes tag-bytes +  < if  false exit  then
    key @ string  p nonce b-data  p checked b-data  p string  p head-bytes  over over -  s-slice
    tag-bytes aes-ccm-open  if  drop true  else  false  then ;
: plain ( content -- packet )   \ what proves itself, unsealed, for the neighbours
    {: content :}  plain-flag ground 0 head {: b :}  content string b b-append  b b>string drop ;
: with-hops ( packet hops -- packet' )
    {: p hops :}  p <bytes> like {: b :}  p flags hops-mask invert and hops or  at-flags b nth!  b b>string drop ;

\ ---- which packets were heard: each sender's highest count, and a window of bits before it ----
: heard? ( packet -- flag )
    {: p | high :}  p source highest @ at 0= if  false exit  then  to high
    p stamp high > if  false exit  then
    high p stamp - {: back :}  back window >= if  true exit  then
    p source heard @ at drop  1 back lshift and 0<> ;
: heard! ( packet -- )
    {: p | high bits :}  p source highest @ at if  to high  p source heard @ at drop to bits  else  -1 to high  then
    p stamp high > if
        p stamp high - {: on :}  on window < if  bits on lshift $ffffffff and  else  0  then  1 or
        p source heard @ at!  p stamp p source highest @ at!  exit
    then
    bits  1 high p stamp - lshift  or  p source heard @ at! ;

\ ---- drones down ----
: rekey ( -- )  down @ kit @ group-key keep key ! ;
: ask ( -- )   \ the neighbours told which drones this one knows down, so they say what it lacks (not too often)
    ms-now asked @ - ask-wait-ms <  asked @ 0<> and if  exit  then  ms-now 1 max asked !
    <bytes> {: b :}  plain-have b b-push  down @ b-data b b-append  due-once  b b>string drop plain keep  soon later drop ;
\ a proof's content checked: the id it says down, or -1
: proven ( content -- id )
    {: c | id :}  c length 2 < if  -1 exit  then  1 c nth to id
    id ground = if  -1 exit  then
    0 c nth plain-secret =  c length 2 key-bytes + =  and if
        c 2 c length subseq  id kit @ secret-of? if  id  else  -1  then  exit  then
    0 c nth plain-order =  c length 2 public-bytes + =  and if
        c 2 c length subseq  id kit @ down-order? if  id  else  -1  then  exit  then
    -1 ;
\ a proof that a drone is down, heard or made here: if it holds and is news, the drone is shut out and the proof
\ passed on
: shut-out ( content -- )
    {: c :}  c proven {: id :}  id 0< if  exit  then  id down @ id? if  exit  then
    id down @ +id  c keep id proofs @ at!  rekey
    due-once  c plain keep  soon later drop
    id app @ send mesh-revoked
    id me @ = if  true gone !  then ;
: have-heard ( content -- )   \ a neighbour's drones down: it is sent what it lacks, asked for what this one does
    {: c | theirs lacks :}  c length 1 ids 8 / + <> if  exit  then
    c 1 c length subseq <bytes> like to theirs
    ids 0 do
        i down @ id?  i theirs id? 0= and if  due-once  i proofs @ at drop plain keep  soon later drop  then
        i theirs id?  i down @ id? 0= and if  true to lacks  then
    loop
    lacks if  ask  then ;
: plain-heard ( packet -- )
    {: p :}  p header-bytes p length subseq {: c :}  c length 0= if  exit  then
    0 c nth plain-have = if  c have-heard  else  c shut-out  then ;

\ ---- sure events ----
: sure-packet ( w n -- packet )   \ a waiting event's packet, with a count of its own each time it is said
    {: w n :}  <bytes> {: c :}  w event>> c b-push  n c b-push  w body>> string c b-append
    c b>string drop  to-one sure-flag or  w id>>  mesh-hops head  sealed ;
: say-sure ( n -- )
    {: n :}  n sures @ at 0= if  exit  then {: w :}
    w n sure-packet say
    due-sure n w wait>> later  w swap >>timer
    wait>> 2* sure-wait-most-ms min  w swap >>wait drop ;
: give-up-oldest ( -- )   \ (the count furthest behind the last given)
    {: | oldest far :}  sures @ keys [: {: n :}  sure-count @ n - $ff and  dup far >= if  to far  n to oldest  else  drop  then ;] each
    oldest sures @ at drop {: w :}  w timer>> cancel-timer  w timer>> timers @ delete-at  oldest sures @ delete-at
    w body>> w event>> w id>> app @ send mesh-lost ;
: tell-sure ( body event id -- )
    {: body event id :}  sures @ map-size sure-most >= if  give-up-oldest  then
    sure-count @ 1+ $ff and dup sure-count ! {: n :}
    body keep event id sure-wait-ms 0 <waiting> keep  n sures @ at!  n say-sure ;
: got ( n -- )   \ the other end has it
    {: n :}  n sures @ at 0= if  exit  then {: w :}
    w timer>> cancel-timer  w timer>> timers @ delete-at  n sures @ delete-at ;
: got-before? ( n source -- flag )   \ had already? (remembered as had, the oldest forgotten)
    {: n source | l :}  source gots @ at if  to l  else  list keep to l  l source gots @ at!  then
    n l contains? if  true exit  then
    n l push  l length got-kept > if  l 1 l length subseq keep  source gots @ at!  then  false ;
: answer ( n source -- )   \ "had", to the one who said it
    {: n source :}  <bytes> {: c :}  got-event c b-push  n c b-push
    c b>string drop  to-one source mesh-hops head  sealed say ;

\ ---- hearing ----
: pass-on ( packet -- )   \ said again in a while, one hop fewer left - unless a neighbour is heard first
    {: p :}  p flags hops-mask and {: hops :}  hops 0= if  exit  then
    p hops 1- with-hops keep {: q :}
    due-relay p packet-key soon later  q <relay> keep  p packet-key relays @ at! ;
: heard-again ( packet -- )   \ a neighbour passed it on: no need to
    {: p :}  p packet-key relays @ at 0= if  exit  then {: r :}
    p 0 with-hops  r packet>> 0 with-hops  seq= 0= if  exit  then   \ (the same but for its hops: not a stranger's)
    r timer>> cancel-timer  r timer>> timers @ delete-at  p packet-key relays @ delete-at ;
: mine ( content packet -- )   \ to this drone, or to a group it is of: the program's actor told
    {: c p | event :}  c length 0= if  exit  then  0 c nth to event
    p sure-flag flag? if
        c length 2 < if  exit  then
        1 c nth p source answer
        1 c nth p source got-before? if  exit  then
        c 2 c length subseq  event  p source  app @ send mesh-event  exit
    then
    event got-event = if  c length 2 = if  1 c nth got  then  exit  then
    c 1 c length subseq  event  p source  app @ send mesh-event ;
: sealed-heard ( packet -- )
    {: p :}
    p source down @ id? if  exit  then
    p beacon-flag flag? if  p header-bytes p head-bytes be>  down @ fingerprint <> if  ask  then  then
    p heard? if  p heard-again exit  then
    p opened 0= if  ask exit  then {: c :}
    p heard!
    p to-one flag? if
        p destination me @ = if  c p mine  else  p pass-on  then  exit
    then
    p destination 0=  p destination groups @ id?  or if  c p mine  p pass-on  then ;
: radio-said ( packet -- )
    {: p :}  gone @ if  exit  then
    p string? 0= if  exit  then  p length header-bytes <= if  exit  then
    p source me @ = if  exit  then                \ (its own, come back)
    p plain-flag flag? if  p plain-heard  else  p sealed-heard  then ;

\ ---- timers ----
: beacon-now ( -- )
    <bytes> {: c :}  beacon-event c b-push  place @ string c b-append
    beacon-flag 0 0 head {: b :}  down @ fingerprint  dup 8 rshift b b-push  $ff and b b-push
    c b>string drop b sealed say ;
: fired ( timer -- )
    {: t :}  t beacon @ = if  beacon-now exit  then
    t timers @ at 0= if  exit  then {: d :}  t timers @ delete-at
    d kind>> due-once = if  d what>> say exit  then
    d kind>> due-sure = if  d what>> say-sure exit  then
    d what>> relays @ at if  packet>> say  d what>> relays @ delete-at  then ;

: start ( kit boot app radio -- )
    {: k b a r :}  k length kit-bytes <> abort" mesh: a kit of mesh.keys' making"
    k keep kit !  k kit-id me !  b $ff and boot !  0 count !  a app !  r radio !  false gone !
    <id-set> keep down !  <map> keep proofs !  <id-set> keep groups !
    <map> keep highest !  <map> keep heard !  <map> keep relays !  <map> keep sures !  <map> keep gots !
    <map> keep timers !  0 0 0 >place keep place !  0 beacon !  0 asked !  0 sure-count !
    rekey ;
: an-event ( event -- )  first-event 256 within 0= abort" mesh: an event is 16 to 255" ;
: say-to ( body event group -- )
    {: body event group :}  event an-event
    <bytes> {: c :}  event c b-push  body string c b-append
    c b>string drop  0 group mesh-hops head  sealed say ;
: tell ( body event id sure -- )
    {: body event id sure :}  event an-event
    sure if  body event id tell-sure exit  then
    <bytes> {: c :}  event c b-push  body string c b-append
    c b>string drop  to-one id mesh-hops head  sealed say ;
: beacons ( ms -- )
    {: ms :}  beacon @ if  beacon @ cancel-timer  0 beacon !  then  ms 0> if  ms every beacon !  then ;
: down-myself ( -- )
    <bytes> {: c :}  plain-secret c b-push  me @ c b-push  kit @ kit-secret string c b-append
    c b>string drop {: proof :}
    proof plain radio @ send radio-send   \ (at once: after this it says nothing)
    proof shut-out ;
: revoke ( id signature -- )
    {: id signature :}  <bytes> {: c :}  plain-order c b-push  id c b-push  signature string c b-append
    c b>string drop shut-out ;
PRIVATE>

behaviour meshing
    on mesh-start ( kit boot app radio -- )  start ;
    on mesh-say ( body event group -- )  say-to ;
    on mesh-tell ( body event id sure -- )  tell ;
    on mesh-here ( place -- )  dup length 8 <> abort" mesh: a place is 8 bytes"  keep place ! ;
    on mesh-beacons ( ms -- )  beacons ;
    on mesh-join ( group -- )  groups @ +id ;
    on mesh-leave ( group -- )  groups @ -id ;
    on mesh-down ( -- )  down-myself ;
    on mesh-revoke ( id signature -- )  revoke ;
    on radio-heard ( packet -- )  radio-said ;
    on timer-fired ( timer -- )  fired ;
end-behaviour

\ a drone's mesh actor, started: kit its kit, boot the count of its starts (its host keeps it: one more each start),
\ app the program's actor, radio its radio's
: mesh-node ( kit boot app radio -- node )
    {: k b a r :}  meshing mesh-state s" mesh" spawn {: n :}  k b a r n send mesh-start  n ;
\ sure events this drone has not yet heard were had (asked in its actor: `node enter sure-waiting leave-actor`)
: sure-waiting ( -- n )  sures @ map-size ;
