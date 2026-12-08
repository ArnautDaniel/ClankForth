# mesh: a flock's radio mesh

`mesh` carries events between drones (255 at most) and a ground station over slow radios - LoRa in mind, where a
packet of twenty bytes is tens of milliseconds of a shared air. It is small on purpose: every packet is flooded, one
key seals them all, and nothing is said on the air to change that key.

**Status.** Written and tested on a desk, over an air made up (`mesh.air`). No radio's actor yet (a BLE or LoRa one
gives `radio-heard` and takes `radio-send`), and not in an ESP32's build, which has no `crypto` yet. How its pieces
are put together has not been looked over by anyone whose trade is cryptography: have it done before lives or
aircraft depend on it.

```forth
USING: actors mesh mesh.keys ;
behaviour scout
    on mesh-event ( body event source -- )  ... ;    \ what another said (event 0: a beacon, its body a place)
    on mesh-revoked ( id -- )  ... ;                 \ a drone is down
end-behaviour
scout scout-state s" scout" spawn constant me
my-kit boots me radio mesh-node constant node         \ kit: mesh.keys'; boots: a count of starts the host keeps
44977753 -93265011 256 >place node send mesh-here     \ millionths of a degree, metres
5000 node send mesh-beacons                           \ a beacon every 5 s
" fire" 20 0 node send mesh-say                       \ event 20 to everyone (group 0)
" report" 21 ground true node send mesh-tell          \ to the ground station, said again until it has it
```

## What a program's actor says and hears

| to the mesh actor | |
|---|---|
| `mesh-say ( body event group -- )` | an event (16 to 255; the body a string) to a group: 0 is everyone |
| `mesh-tell ( body event id sure -- )` | to one drone, or `ground`. `sure`: said again (after `sure-wait-ms`, then twice that, up to `sure-wait-most-ms`) until the other end answers; at most `sure-most` wait at once - past it the oldest is given up (`mesh-lost`) |
| `mesh-here ( place -- )`, `mesh-beacons ( ms -- )` | where the drone is, and a beacon of it every ms (0: none) |
| `mesh-join ( group -- )`, `mesh-leave ( group -- )` | a group's packets heard and passed on |
| `mesh-down ( -- )` | the drone says itself down, and says nothing after |
| `mesh-revoke ( id signature -- )` | the ground station's order that a drone is down (`down-order`) |

| from it | |
|---|---|
| `mesh-event ( body event source -- )` | what was said to this drone or a group it is of, once |
| `mesh-revoked ( id -- )` | a drone is down (itself, perhaps) |
| `mesh-lost ( body event id -- )` | a sure event given up |
| `mesh-boot ( boot -- )` | the count of starts went up by itself (65536 packets sent): keep it |

`>place ( lat lon alt -- place )` and `place> ( place -- lat lon alt )`: a place as 8 bytes - latitude and longitude in
millionths of a degree (3 bytes each: 1.2 m and 2.4 m), metres above the sea in 2 (-1000 to 64535).

## A packet

| bytes | |
|---|---|
| 1 | who says it |
| 1 | to whom: a group (0: everyone), or an id (a flag says which) |
| 1 | its sender's count of starts |
| 2 | its sender's count of packets since |
| 1 | flags (5 bits) and hops left (3) |
| 2 | a beacon only: which drones its sender knows down, as a fingerprint |
| 1 + n | sealed: the event, and its body (a sure one: a count between them) |
| 4 | the tag |

An event with a place is 6 + 1 + 8 + 4 = 19 bytes; a beacon 21. Sealed with AES-128-CCM: the nonce is the sender, its
start and its count, so **a drone's host keeps a count of its starts and gives one more each time** (`mesh-node`'s
boot) - the same start twice is the same nonce twice, and its packets are taken for ones already heard. The header is
checked with the tag (but the hops, which change on the way). 256 starts or a key's change, whichever is first.

## Flooding

A packet heard for the first time is passed on after a wait of chance length (up to `relay-wait-ms`), one hop
fewer left to it (`mesh-hops` at first: 5; 7 at most) - unless the same packet is heard from a neighbour meanwhile.
A group's packet is passed on by its drones only; one to a single drone by all but that drone. No routes are learnt:
a drone keeps each sender's highest count and 32 bits for those before it, which is also what makes a packet said
again by a stranger nobody's (one more than 32 behind is taken as heard).

## A drone down

No drone has a key pair. A kit (`mesh.keys`: `seed public id kit`, 8289 bytes, made by the ground station from the
flock's seed) has the flock's first key, the drone's own secret, the ground station's public key, and for every id
an **exclusion key** - but its own - and the hash of that id's secret.

- A drone says itself down by showing its secret (24 bytes on the air); the ground station by its signature
  (`id private public down-order`: ECDSA P-256, 72 bytes). Either proves itself, to anyone, whatever key they have:
  such packets are not sealed, and every drone that learns of one passes it on once.
- The key is then the first key hashed with the exclusion key of each drone down, in the order of their ids: the
  same for all who know of the same drones, in whatever order they learnt, and not to be worked out by a drone that
  is down.
- A drone that was out of hearing catches up: a beacon's fingerprint that differs from its own - or a packet it
  can't open - makes it tell its neighbours which drones it knows down (39 bytes, no oftener than `ask-wait-ms`), and
  they send the proofs it lacks.

What this does not stop: until it is said down, a taken drone's kit reads everything and can say anything as anyone;
two taken drones have each other's exclusion keys, and can follow the key together; anyone can make the drones ask
each other (at `ask-wait-ms`'s pace) by sending noise. The ground station is never down. Flash encryption and secure
boot keep a kit from being read out of a chip.

## An air made up

`mesh.air`: `airing air-state s" air" spawn` is every drone's radio at once. `a b air send air-join` lets two mesh
actors hear each other (`air-part` not), `n air send air-loss` loses n packets of a hundred by chance; its state
counts what was sent (`said`, `said-bytes`). tests/test_mesh.fs flies five on it.
