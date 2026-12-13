\ mesh (basis/mesh): a flock's packets over a made-up air - flooded, sealed, a drone down shut out
IN: test-mesh
USING: tester actors net system crypto mesh mesh.keys mesh.radio mesh.air ;

10 to relay-wait-ms  40 to sure-wait-ms  200 to sure-wait-most-ms  20 to ask-wait-ms

testing mesh.keys: a kit; the flock's key the same for all, another once a drone is down, not the down drone's
flock-seed constant seed
ecdsa-p256-keypair 2drop drop constant ground-private
ground-private string ecdsa-p256-public drop constant ground-public
: kit-of ( id -- kit )  {: id :}  seed ground-public id kit ;
0 kit-of constant kit0   1 kit-of constant kit1   2 kit-of constant kit2   3 kit-of constant kit3   4 kit-of constant kit4
T{ kit1 length  kit1 kit-id  kit0 kit-id -> kit-bytes 1 0 }T
: same-key? ( down kit kit' -- flag )  {: down a b :}  down a group-key  down b group-key  seq= ;
<id-set> constant none   <id-set> constant three   3 three +id
<id-set> constant both   3 both +id  1 both +id
T{ none kit1 kit2 same-key?  none kit0 kit4 same-key? -> true true }T
T{ three kit1 kit2 same-key?  three kit0 kit4 same-key? -> true true }T
T{ three kit1 group-key  none kit1 group-key  seq= -> false }T
T{ three kit1 kit3 same-key? -> false }T                       \ (the drone down can't follow)
T{ both kit2 kit4 same-key?  both kit2 kit1 same-key?  both kit2 kit3 same-key? -> true false false }T
T{ none fingerprint three fingerprint = -> false }T
T{ 3 three id?  4 three id?  3 three -id  3 three id?  3 three +id -> true false false }T
T{ kit3 kit-secret 3 kit1 secret-of?  kit3 kit-secret 2 kit1 secret-of? -> true false }T
T{ 3 ground-private ground-public down-order 3 kit1 down-order? -> true }T
T{ 3 ground-private ground-public down-order 2 kit1 down-order? -> false }T
T{ 256 ' kit-of catch nip -> -1 }T

testing a place: 8 bytes, there and back within 3 m (30 millionths of a degree)
: near? ( a b -- flag )  - abs 30 < ;
: there-and-back? ( lat lon alt -- flag )
    {: lat lon alt :}  lat lon alt >place {: p :}  p place> {: la lo al :}
    p length 8 =  la lat near? and  lo lon near? and  al alt = and ;
T{ 44977753 -93265011 256 there-and-back? -> true }T
T{ -90000000 -180000000 -1000 there-and-back?  90000000 180000000 64535 there-and-back? -> true true }T
T{ 0 0 0 there-and-back? -> true }T
T{ 0 0 -5000 >place place> nip nip -> -1000 }T                 \ (below the lowest: the lowest)

\ a program's actor for each drone: what it hears goes on one list, as text - "who event source body"
list constant told
state: app-state  cell field who  end-state
message i-am ( id -- )
: note ( s -- )  rescue-all told push ;
behaviour app
    on i-am ( id -- )  who ! ;
    on mesh-event ( body event source -- )
        {: body event source :}  [: who @ %n  s"  " %s  event %n  s"  " %s  source %n  s"  " %s  body string %s ;] build note ;
    on mesh-revoked ( id -- )  {: id :}  [: who @ %n  s"  down " %s  id %n ;] build note ;
    on mesh-lost ( body event id -- )  {: body event id :}  [: who @ %n  s"  lost " %s  event %n ;] build note ;
    on mesh-boot ( boot -- )  drop ;
end-behaviour
airing air-state s" air" spawn constant air
: drone ( kit -- node )
    {: k :}  app app-state s" app" spawn {: a :}  k kit-id a send i-am
    k 1 a air mesh-node ;
kit0 drone constant n0   kit1 drone constant n1   kit2 drone constant n2   kit3 drone constant n3   kit4 drone constant n4
: pump-ms ( ms -- )  ms-now + {: done :}  begin  2 net-poll drop  deliver  ms-now done >= until ;
: forget ( -- )  told [: dispose ;] each  told clear ;
: told? ( a n -- flag )  {: a n :}  told [: string a n s= ;] any? ;
: told-times ( a n -- count )  {: a n :}  told [: string a n s= ;] count ;
: line ( -- )   \ 1 - 2 - 3 - 4, and the ground station by 1
    n0 n1 air send air-join  n1 n2 air send air-join  n2 n3 air send air-join  n3 n4 air send air-join ;
: apart ( -- )
    n1 n3 air send air-part  n1 n4 air send air-part  n2 n4 air send air-part  n0 n2 air send air-part
    n0 n3 air send air-part  n0 n4 air send air-part ;
: together ( -- )   \ every one hears every other
    line  n1 n3 air send air-join  n1 n4 air send air-join  n2 n4 air send air-join  n0 n2 air send air-join
    n0 n3 air send air-join  n0 n4 air send air-join ;
: air-said ( -- n )  air enter  said @  leave-actor ;
line  deliver

testing flooding: what one says, each of a line hears once, hop by hop; in a crowd too, with fewer packets than drones
T{ " rock" 20 0 n1 send mesh-say  150 pump-ms
   s" 2 20 1 rock" told-times  s" 3 20 1 rock" told-times  s" 4 20 1 rock" told-times  s" 0 20 1 rock" told-times
   told length -> 1 1 1 1 4 }T
T{ air-said 5 <= -> true }T
forget  together  deliver
variable before  air-said before !
T{ " tree" 21 0 n3 send mesh-say  150 pump-ms
   s" 0 21 3 tree" told?  s" 1 21 3 tree" told?  s" 2 21 3 tree" told?  s" 4 21 3 tree" told?  told length
   -> true true true true 4 }T
T{ air-said before @ - 5 <= -> true }T
forget  apart  deliver

testing hops: a packet given one hop goes one drone further and no more
1 to mesh-hops
T{ " near" 22 0 n1 send mesh-say  150 pump-ms  s" 2 22 1 near" told?  s" 3 22 1 near" told?  s" 4 22 1 near" told? -> true true false }T
5 to mesh-hops  forget

testing a group: its drones hear and pass on, the others neither
7 n2 send mesh-join  7 n3 send mesh-join
T{ " flock" 23 7 n1 send mesh-say  150 pump-ms  s" 2 23 1 flock" told?  s" 3 23 1 flock" told?  told length -> true true 2 }T
7 n3 send mesh-leave  forget
T{ " flock" 23 7 n1 send mesh-say  150 pump-ms  s" 2 23 1 flock" told?  told length -> true 1 }T
forget

testing one told: only it hears, through the others; sure - had once, and said again until it is
T{ " you" 24 4 false n1 send mesh-tell  150 pump-ms  s" 4 24 1 you" told?  told length -> true 1 }T
forget
: waiting-of ( node -- n )  enter  sure-waiting  leave-actor ;
T{ " sure" 25 0 true n4 send mesh-tell  200 pump-ms  s" 0 25 4 sure" told-times  told length  n4 waiting-of -> 1 1 0 }T
forget
n3 n4 air send air-part  deliver
T{ " late" 26 0 true n4 send mesh-tell  150 pump-ms  told length  n4 waiting-of -> 0 1 }T
n3 n4 air send air-join
T{ 500 pump-ms  s" 0 26 4 late" told-times  told length  n4 waiting-of -> 1 1 0 }T
forget

testing a packet not the flock's, or heard before, is nobody's: one changed, one said again by a stranger
state: tap-state  cell field caught  end-state
behaviour tap
    on radio-heard ( packet -- )  rescue-actor caught ! ;
end-behaviour
tap tap-state s" tap" spawn constant ear
ear n1 air send air-join  n1 n2 air send air-part  n0 n1 air send air-part  deliver
T{ " once" 27 0 n1 send mesh-say  50 pump-ms  told length -> 0 }T      \ (nobody but the tap hears 1 now)
: caught-packet ( -- packet )  ear enter  caught @ clone  leave-actor ;
: bent ( packet -- packet' )  {: p :}  p <bytes> like {: b :}  7 b nth 1 xor 7 b nth!  b b>string drop ;
T{ caught-packet bent n2 send radio-heard  150 pump-ms  told length -> 0 }T
T{ caught-packet n2 send radio-heard  150 pump-ms  s" 2 27 1 once" told-times  s" 4 27 1 once" told-times -> 1 1 }T
T{ caught-packet n2 send radio-heard  caught-packet n3 send radio-heard  150 pump-ms  s" 2 27 1 once" told-times  told length -> 1 3 }T
T{ " short" n2 send radio-heard  " " n2 send radio-heard  77 n2 send radio-heard  50 pump-ms  told length -> 3 }T
ear n1 air send air-part  n1 n2 air send air-join  n0 n1 air send air-join  forget  deliver

testing a drone that says itself down: the others shut it out, and hear each other still; it hears nothing more
together  deliver
T{ n3 send mesh-down  150 pump-ms  s" 1 down 3" told-times  s" 2 down 3" told-times  s" 4 down 3" told-times  s" 0 down 3" told-times -> 1 1 1 1 }T
forget
T{ " after" 28 0 n1 send mesh-say  150 pump-ms  s" 2 28 1 after" told?  s" 4 28 1 after" told?  s" 3 28 1 after" told?  told length -> true true false 3 }T
forget
T{ " ghost" 29 0 n3 send mesh-say  150 pump-ms  told length -> 0 }T    \ (and it says nothing)

testing the ground station's order: its signature shuts a drone out; another's signature, or of another id, does not
ecdsa-p256-keypair 2drop drop constant stranger-private
: order ( id private -- signature )  {: id private :}  id private  private string ecdsa-p256-public drop  down-order ;
T{ 2 2 stranger-private order n0 send mesh-revoke  150 pump-ms  told length -> 0 }T
T{ 2 4 ground-private order n0 send mesh-revoke  150 pump-ms  told length -> 0 }T
T{ 0 0 ground-private order n1 send mesh-revoke  150 pump-ms  told length -> 0 }T   \ (the ground station is never down)
apart  line  deliver
T{ 2 2 ground-private order n0 send mesh-revoke  200 pump-ms  s" 0 down 2" told?  s" 1 down 2" told?  told length -> true true 3 }T
forget

testing catching up: a drone out of hearing when another went down learns of it from a neighbour's beacon, and hears again
\ (2 was the line's middle: 3 is down and 4, beyond 2, heard none of it)
T{ " lost" 30 0 n1 send mesh-say  150 pump-ms  s" 0 30 1 lost" told?  told length -> true 1 }T
forget  n1 n4 air send air-join  deliver
T{ 30 n1 send mesh-beacons  400 pump-ms  0 n1 send mesh-beacons  30 pump-ms  s" 4 down 2" told-times  s" 1 down 2" told-times -> 1 0 }T
forget
T{ " found" 31 0 n4 send mesh-say  150 pump-ms  s" 1 31 4 found" told?  s" 0 31 4 found" told? -> true true }T
forget

testing a beacon: its place heard by the neighbours, no further
T{ 44977753 -93265011 300 >place n4 send mesh-here  50 n4 send mesh-beacons  120 pump-ms  0 n4 send mesh-beacons  30 pump-ms
   told [: string s" 1 0 4 " s-starts? ;] any?  told [: string s" 0 0 4 " s-starts? ;] any? -> true false }T
: beacon-place ( -- lat lon alt )   \ (the body is the place's bytes, after "1 0 4 ")
    told [: string s" 1 0 4 " s-starts? ;] find drop  string 6 8 s-slice >string drop place> ;
: placed? ( -- flag )  beacon-place {: la lo al :}  la 44977753 near?  lo -93265011 near? and  al 300 = and ;
T{ placed? -> true }T
forget

testing a lossy air: a sure event gets there, once; and a drone keeps no more for all it has heard
together  40 air send air-loss  deliver
T{ " through" 32 0 true n4 send mesh-tell  1500 pump-ms  s" 0 32 4 through" told-times  n4 waiting-of -> 1 0 }T
0 air send air-loss  forget  deliver
: chatter ( n -- )  0 ?do  " again" 33 0 n1 send mesh-say  15 pump-ms  loop  100 pump-ms ;
20 chatter  forget
variable kept  n4 actor-objects kept !
T{ 60 chatter  s" 4 33 1 again" told-times  n4 actor-objects kept @ - 8 < -> 60 true }T
forget

test-summary
