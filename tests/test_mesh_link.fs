\ mesh.link (basis/mesh/link): a radio over a connection that carries packets as frames - here a socket to a server
\ that says back what it is sent, and one that sends a frame in pieces
IN: test-mesh-link
USING: tester actors net system mesh.radio mesh.link ;

list constant heard-packets
behaviour ear
    on radio-heard ( packet -- )  rescue-all heard-packets push ;
end-behaviour
ear -1 s" ear" spawn constant listener

\ a server that says back what comes
behaviour echoing
    on net-accepted ( listener conn -- )  2drop ;
    on net-received ( conn -- )  {: c :}  c net-input  c net-write  c net-input nip c net-consume ;
    on net-closed ( conn -- )  net-close ;
end-behaviour
\ a server that sends "hello" as a frame cut in two, an empty frame between, then "ok" - whatever comes
state: dribble-state  cell field to-whom  end-state
behaviour dribbling
    on net-accepted ( listener conn -- )  nip  to-whom !  s\" \x05he" to-whom @ net-write  30 after drop ;
    on timer-fired ( timer -- )  drop  s\" llo\x00\x02ok" to-whom @ net-write ;
    on net-received ( conn -- )  {: c :}  c net-input nip c net-consume ;
    on net-closed ( conn -- )  net-close ;
end-behaviour
: serving ( behaviour state -- port )
    {: b st :}  b st s" server" spawn {: s :}  s enter  0 listen  leave-actor  listener-port ;
: pump-ms ( ms -- )  ms-now + {: done :}  begin  2 net-poll drop  deliver  ms-now done >= until ;
: heard? ( a n -- flag )  {: a n :}  heard-packets [: string a n s= ;] any? ;
: forget ( -- )  heard-packets [: dispose ;] each  heard-packets clear ;
: long-packet ( n -- s )  {: n :}  <bytes> {: b :}  n 0 do  [char] x b b-push  loop  b b>string drop ;

testing a packet sent is a frame on the connection, and a frame come is a packet heard: one, several, the longest
echoing -1 serving constant echo-port
" 127.0.0.1" echo-port listener socket-link constant link1
50 pump-ms
T{ " hello" link1 send radio-send  100 pump-ms  s" hello" heard?  heard-packets length -> true 1 }T
T{ " a" link1 send radio-send  " bc" link1 send radio-send  100 pump-ms  s" a" heard?  s" bc" heard?  heard-packets length -> true true 3 }T
forget
T{ 250 long-packet link1 send radio-send  100 pump-ms  heard-packets length  0 heard-packets nth length -> 1 250 }T
forget
testing what is no packet is not sent: one too long, an empty one, a number
T{ 251 long-packet link1 send radio-send  " " link1 send radio-send  7 link1 send radio-send  100 pump-ms  heard-packets length -> 0 }T

testing a frame that comes in pieces is one packet when it is whole; an empty frame is none
dribbling dribble-state serving constant dribble-port
" 127.0.0.1" dribble-port listener socket-link constant link2
T{ 15 pump-ms  heard-packets length -> 0 }T
T{ 150 pump-ms  s" hello" heard?  s" ok" heard?  heard-packets length -> true true 2 }T
forget

testing another listener told from then on; a link whose connection is gone sends nothing, and says nothing of it
ear -1 s" ear2" spawn constant other
T{ other link1 send link-to  " still" link1 send radio-send  100 pump-ms  s" still" heard? -> true }T
forget
" 127.0.0.1" 1 listener socket-link constant link3        \ (port 1: nobody there)
T{ 100 pump-ms  " lost" link3 send radio-send  100 pump-ms  link3 alive?  heard-packets length -> true 0 }T

\ a server that keeps its connection until it is told to let it go
message let-go ( -- )
state: holding-state  cell field conn  end-state
behaviour holding
    on net-accepted ( listener conn -- )  nip conn ! ;
    on net-received ( conn -- )  {: c :}  c net-input nip c net-consume ;
    on net-closed ( conn -- )  net-close ;
    on let-go ( -- )  conn @ net-close ;
end-behaviour
: held-server ( -- id port )
    holding holding-state s" holder" spawn {: s :}  s enter  0 listen  leave-actor  s swap listener-port ;

testing a link whose connection is gone is given another, and works again
held-server constant held-port
constant holder
" 127.0.0.1" held-port listener socket-link constant link5
50 pump-ms
holder send let-go  100 pump-ms                              \ (its connection closed: net-closed, and conn 0)
T{ " 127.0.0.1" echo-port listener link5 send link-socket  50 pump-ms
   " again" link5 send radio-send  100 pump-ms  s" again" heard? -> true }T
forget

testing a connection gone before the link was told of it is not the newer one's end
" 127.0.0.1" held-port listener socket-link constant link6     \ (the older one, left open behind)
50 pump-ms
" 127.0.0.1" echo-port listener link6 send link-socket         \ (the newer one)
50 pump-ms
holder send let-go  100 pump-ms                               \ (the older one closes now: its net-closed comes late)
T{ " kept" link6 send radio-send  100 pump-ms  s" kept" heard? -> true }T
forget

testing ESP-NOW is a chip's: an error here, and of a channel that is none
T{ 6 ' espnow-open catch nip 0<> -> true }T
T{ 0 ' espnow-open catch nip 0<> -> true }T

test-summary
