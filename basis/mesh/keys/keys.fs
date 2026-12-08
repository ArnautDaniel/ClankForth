\ mesh.keys - what a flock's drones are given before they fly, so that a drone taken can be shut out with nothing
\ said of keys on the air. No drone has a key pair of its own: all of it is hashes and one shared key.
\   flock-seed ( -- seed )                 the flock's secret, the ground station's alone (32 random bytes)
\   seed public id kit ( -- kit )          drone id's kit (1 to 255; 0 is the ground station's): what is flashed
\   id private public down-order ( -- signature )   the ground station's order that a drone is down
\ A kit is 8289 bytes: the drone's id, the flock's first key, the drone's own secret, the ground station's public
\ key, and for every id an exclusion key and the hash of its secret.
\ - The key packets are sealed with is the first key hashed with the exclusion key of each drone down, in the order
\   of their ids - so two halves of a flock that learnt of them in different orders have the same key once they
\   know of the same drones. A drone's kit lacks its own exclusion key: once down, it can't follow.
\ - A drone says itself down by showing its secret: anyone checks it against the hash, nobody else can show it.
\ - The ground station says one down by its signature (ECDSA P-256), which every kit can check.
\ What it does not stop: a taken drone's key reads and writes as anyone until it is said down; two taken drones
\ have each other's exclusion keys. Flash encryption keeps a kit from being read out of a chip.
IN: mesh.keys
USING: crypto ;

16 constant key-bytes          \ a key's bytes (AES-128), a secret's and a hash's kept
64 constant public-bytes       \ a P-256 public key's: x then y
256 constant ids               \ ids are a byte: 0 the ground station, 1 to 255 the drones
0 constant ground              \ the ground station's id

<PRIVATE
1 constant at-first                                \ a kit's places: the flock's first key ...
at-first key-bytes + constant at-secret            \ ... its drone's secret ...
at-secret key-bytes + constant at-public           \ ... the ground station's public key ...
at-public public-bytes + constant at-exclusions    \ ... each id's exclusion key ...
at-exclusions ids key-bytes * + constant at-hashes \ ... each id's secret's hash
PRIVATE>
at-hashes ids key-bytes * + constant kit-bytes     \ a kit's length

<PRIVATE
\ a key made of another and some text: HMAC-SHA256's first 16 bytes (a new string)
: derived ( key n text n -- s )  hmac-sha256 {: h n :}  h key-bytes >string drop ;
\ the seed's key of this kind ("g" the first key, "x" an exclusion key, "s" a secret) for this id
: part ( seed kind id -- s )
    {: seed kind id :}  <bytes> {: b :}  kind b b-push  id b b-push  seed string  b b-data derived ;
: hashed ( secret -- s )  string sha256 {: h n :}  h key-bytes >string drop ;
: piece ( kit from -- s )  {: kit from :}  kit from  from key-bytes +  subseq ;
PRIVATE>

\ a new flock's secret: every key of it comes from this (the ground station keeps it, and nothing else has it)
: flock-seed ( -- seed )  32 random-bytes drop ;

\ the kit of drone id (0: the ground station's, which has every exclusion key): a new string of kit-bytes
: kit ( seed public id -- kit )
    {: seed public id | b k :}
    id 0 ids within 0= abort" mesh.keys: an id is 0 to 255"
    public length public-bytes <> abort" mesh.keys: a public key of 64 bytes"
    [: <bytes> to b
       id b b-push
       seed [char] g 0 part string b b-append
       seed [char] s id part string b b-append
       public string b b-append
       ids 0 do
           i id =  id ground <> and if  key-bytes 0 do  0 b b-push  loop   \ (its own: the one it lacks)
           else  seed [char] x i part string b b-append  then
       loop
       ids 0 do  seed [char] s i part hashed string b b-append  loop
       b b>string drop rescue to k ;] with-scratch  k ;

: kit-id ( kit -- id )  0 swap nth ;
: kit-first ( kit -- key )  at-first piece ;
: kit-secret ( kit -- secret )  at-secret piece ;
: kit-public ( kit -- public )  {: kit :}  kit at-public  at-public public-bytes +  subseq ;
: kit-exclusion ( id kit -- key )  {: id kit :}  kit  id key-bytes * at-exclusions +  piece ;
: kit-hash ( id kit -- hash )  {: id kit :}  kit  id key-bytes * at-hashes +  piece ;

\ a set of ids (the drones down, the groups a drone is of): 32 bytes, a bit each
: <id-set> ( -- set )  <bytes> {: b :}  ids 8 / b b-resize  b ;
: id? ( id set -- flag )  {: id set :}  id 3 rshift set nth  1 id 7 and lshift  and 0<> ;
: +id ( id set -- )  {: id set :}  id 3 rshift set nth  1 id 7 and lshift  or  id 3 rshift set nth! ;
: -id ( id set -- )  {: id set :}  id 3 rshift set nth  1 id 7 and lshift invert  and  id 3 rshift set nth! ;
\ each id of the set in turn, the least first: xt ( id -- )
: each-id ( set xt -- )  {: set xt :}  ids 0 do  i set id? if  i xt execute  then  loop ;

\ the key a flock with these drones down seals with (a new string)
: group-key ( down kit -- key )
    {: down kit | k :}  kit kit-first to k
    ids 0 do  i down id? if  k string  i kit kit-exclusion string  derived to k  then  loop  k ;
\ two bytes that say which drones are down, for those who can't read each other to see that they differ
: fingerprint ( down -- n )  b-data sha256 {: h n :}  h 0 2 be> ;

\ the secret shown is this id's? (what a drone that says itself down shows)
: secret-of? ( secret id kit -- flag )  {: secret id kit :}  secret hashed string  id kit kit-hash string  same-bytes? ;

<PRIVATE
: order-text ( id -- s )  {: id :}  <bytes> {: b :}  s" mesh: down " b b-append  id b b-push  b b>string drop ;
PRIVATE>
\ the ground station's order that a drone is down: its signature (64 bytes), and whether one is its
: down-order ( id private public -- signature )
    {: id private public :}  id order-text string  private string  public string  ecdsa-p256-sign drop ;
: down-order? ( signature id kit -- flag )
    {: signature id kit :}  id order-text string  signature string  kit kit-public string  ecdsa-p256-verify ;
