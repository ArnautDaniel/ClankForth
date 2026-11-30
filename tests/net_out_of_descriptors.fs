\ Out of file descriptors, a listener's waiting connections are taken and closed - not left in its backlog, where
\ its listener was ready at every wait and the loop spun at a whole core till one was free (and no client was told).
\ Run under `ulimit -n 64` (CMakeLists.txt): dialled till no socket is left, every connection is accepted or closed.
IN: net-out-of-descriptors
USING: tester actors net ;

variable port   variable accepted   variable dialled   variable refused
message listen-here ( -- )
message dial ( n -- )
behaviour exhaust
  on listen-here ( -- )  0 listen-local listener-port port ! ;
  on net-accepted ( listener conn -- )  2drop  1 accepted +! ;   \ (kept open: they use the descriptors up)
  on dial ( n -- )
    0 ?do  [: s" 127.0.0.1" port @ connect drop ;] catch if  leave  then  1 dialled +!  loop ;
  on net-connected ( conn -- )  drop ;
  on net-closed ( conn -- )  drop  1 refused +! ;
end-behaviour
exhaust -1 s" exhaust" spawn constant ex
: pump ( n -- )  0 ?do  deliver  10 net-poll drop  loop ;
ex send listen-here  5 pump
100 ex send dial
: settled ( -- )  300 0 do  deliver  10 net-poll drop  accepted @ refused @ + dialled @ = if  leave  then  loop ;
settled

testing out of descriptors: each connection dialled accepted, or closed for want of one (some were)
T{ accepted @ refused @ + dialled @ = -> true }T
T{ refused @ 0> -> true }T
T{ dialled @ 10 > -> true }T
test-summary
