\ mesh.air - the air made up: one actor that is every drone's radio, for tests and for a flock tried on a desk.
\   airing air-state s" air" spawn ( -- air )
\   a b air send air-join        a and b hear each other (a, b: the mesh actors)      a b air send air-part
\   n air send air-loss          n packets of a hundred are lost, by chance
\ What an actor sends it by `radio-send` is heard (`radio-heard`) by each actor joined to it, but those lost.
IN: mesh.air
USING: actors mesh.radio ;

message air-join ( a b -- )
message air-part ( a b -- )
message air-loss ( percent -- )

state: air-state
    cell field hearers      \ who hears each actor (a map: id -> a list of ids)
    cell field loss         \ packets lost of a hundred
    cell field said         \ packets sent, counted ...
    cell field said-bytes   \ ... and their bytes
end-state

<PRIVATE
: hearing ( id -- l )
    {: id :}  hearers @ 0= if  <map> rescue-actor hearers !  then
    id hearers @ at if  exit  then  list rescue-actor {: l :}  l id hearers @ at!  l ;
: joined ( a b -- )  {: a b :}  a b hearing contains? 0= if  a b hearing push  then ;
: parted ( a b -- )
    {: a b :}  b hearing [: a <> ;] filter rescue-actor  b hearers @ at! ;
: sent ( packet -- )
    {: p :}  1 said +!  p length said-bytes +!
    sender hearing [: {: id :}  100 random loss @ >= if  p id send radio-heard  then ;] each ;
PRIVATE>

behaviour airing
    on air-join ( a b -- )  2dup joined  swap joined ;
    on air-part ( a b -- )  2dup parted  swap parted ;
    on air-loss ( percent -- )  loss ! ;
    on radio-send ( packet -- )  sent ;
end-behaviour
