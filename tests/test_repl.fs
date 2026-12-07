\ the repl (net's repl-listen): a session's lines run as the prompt's, each answered with what it printed and a last
\ line - ok, the actor the session is and its stack (ok root#3 <0>: the prompt's own actor; ok name#id <2> 1 2
\ attached), compiling, error (and the same after it). Here the session's other end is a client actor of this system.
IN: test-repl
USING: tester actors net ;

<bytes> constant heard        \ what the session has said since the last line was sent
variable conn
behaviour repl-client
  on net-connected ( conn -- )  drop ;
  on net-received ( conn -- )  {: c :}  c net-input heard b-append  c net-input nip c net-consume ;
  on net-closed ( conn -- )  drop ;
end-behaviour
repl-client -1 s" client" spawn constant client
deliver

\ the last whole line heard (its newline left off)
: last-line ( -- a n )
    heard b-data {: a n | i :}
    n 2 < if  a 0 exit  then
    n 2 - to i
    begin  i 0>  a i + c@ 10 <>  and  while  i 1- to i  repeat
    i 0> if  i 1+ to i  then
    a i +  n 1- i - ;
: answered? ( -- flag )   \ the session's last line has come: how its line went
    heard b-length 0= if  false exit  then
    heard b-data + 1- c@ 10 <> if  false exit  then
    last-line {: a n :}
    a n s" ok" s-starts?  a n s" error" s-starts? or  a n s" compiling" s-starts? or  a n s" bye" s-starts? or ;
: answer ( -- )  300 0 do  10 net-poll drop  deliver  answered? if leave then  loop ;
: ask ( a n -- )  heard b-clear  conn @ net-write  s\" \n" conn @ net-write  answer ;
: heard? ( a n -- flag )  heard b-data 2swap s-find 0>= ;   \ said, somewhere in the answer
: ended? ( a n -- flag )  last-line s= ;                     \ the last line
\ the last line is the prompt's own actor's - "ok root#<id> " - and then this, its stack
: root-says? ( a n how-a how-n -- flag )
    {: a n ha hn | la ln at :}  last-line to ln to la
    la ln ha hn s-starts? 0= if  false exit  then
    la ln s" root#" s-find 0< if  false exit  then
    la ln s"  <" s-find to at
    at 0< if  false exit  then
    la at + 1+  ln at - 1-  a n s= ;
: ok-with? ( a n -- flag )  s" ok root#" root-says? ;

testing a session: greeted, then each line answered as the prompt's
0 repl-listen constant listener
client enter  s" 127.0.0.1" listener listener-port connect  leave-actor  conn !
answer
T{ s" repl" heard?  s" <0>" ok-with? -> true true }T
T{ s" 1 2 + ." ask  s" 3 " heard?  s" <0>" ok-with? -> true true }T

testing the session's stack is its own, kept between lines, said in each answer's last line as .s has it; an error
testing  empties it
T{ s" 5 6" ask  s" <2> 5 6" ok-with? -> true }T
T{ s" 1.5e0" ask  s" <2> 5 6 F: 1.5" ok-with?  s" fdrop" ask  s" <2> 5 6" ok-with? -> true true }T
T{ s" .s" ask  s" <2> 5 6" heard? -> true }T
T{ s" 0 @" ask  s" <0>" s" error root#" root-says? -> true }T
T{ s" .s" ask  s" <0>" heard?  s" <0>" ok-with? -> true true }T

testing loud-repl false: the last line says the actor alone; true again, the stack too
T{ s" false loud-repl !  7" ask  last-line s" ok root#" s-starts?  last-line s"  <" s-find -> true -1 }T
T{ s" true loud-repl !" ask  s" <1> 7" ok-with?  s" drop" ask  s" <0>" ok-with? -> true true }T

testing a deep stack: its topmost sixteen said, the rest as ...
T{ s" : twenty ( -- )  20 0 do i loop ;  twenty" ask  s" <20> ... 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19" ok-with? -> true }T
T{ s" : untwenty ( -- )  20 0 do drop loop ;  untwenty" ask  s" <0>" ok-with? -> true }T

testing a definition over two lines: compiling, then done
T{ s" : seven ( -- n )" ask  s" compiling" ended? -> true }T
T{ s" 7 ;" ask  s" seven ." ask  s" 7 " heard? -> true }T

testing a word defined again in the session: what was compiled for the old one runs it
: greet ( -- n )  1 ;
: use-greet ( -- n )  greet ;
T{ s" IN: test-repl  : greet ( -- n )  2 ;" ask  s" <0>" ok-with?  use-greet -> true 2 }T

testing attach: the session's lines run as that actor (its fields), the last line naming it; detach
message bump ( n -- )
state: counted  cell field total  end-state
behaviour counting  on bump ( n -- )  total +! ;  end-behaviour
counting counted s" counter" spawn constant counter
5 counter send bump  deliver
T{ counter s" {} attach" format ask  s" ok counter#" heard? -> true }T
T{ s" total @ ." ask  s" 5 " heard?  s" ok counter#" heard? -> true true }T
T{ s" self" ask  counter counter s" ok counter#{} <1> {}" format ended? -> true }T
T{ s" drop detach" ask  s" <0>" ok-with? -> true }T
T{ s" counting bump see-handler" ask  s" total +!" heard? -> true }T
T{ s" counter .actor" ask  s" name: counter" heard?  s" handles: bump" heard? -> true true }T

testing the prompt is an actor, root: self is its id, what it is sent is kept for its await - the rounds run for it
message question ( -- )   message reply ( n -- )
behaviour oracle  on question ( -- )  42 sender send reply ;  end-behaviour
oracle -1 s" oracle" spawn constant the-oracle
T{ s" self alive?  self actor-name type" ask  s" root" heard?  s" <1> -1" ok-with? -> true true }T
T{ the-oracle s" drop {} send question  await reply" format ask  s" <1> 42" ok-with? -> true }T
T{ s" drop await reply" ask  s" no reply has come" heard?  last-line s" error root#" s-starts? -> true true }T
T{ s" 50 await-within-ms reply" ask  s" <1> 0" ok-with? -> true }T
T{ the-oracle s" drop {} send question  deliver  self .mail" format ask  s" reply 42" heard? -> true }T
T{ s" 50 await-within-ms reply" ask  s" <2> 42 -1" ok-with? -> true }T
T{ s" 2drop  self kill  deliver" ask  s" <0>" ok-with? -> true }T   \ (gone: another made for the next line)
T{ s" self alive?" ask  s" <1> -1" ok-with? -> true }T
T{ s" drop" ask  s" <0>" ok-with? -> true }T

testing no waiting in a session's line; bye ends the session, not the system
T{ s" 5 wait" ask  last-line s" error" s-starts? -> true }T
T{ s" bye" ask  s" bye" ended? -> true }T
T{ s" still here" nip -> 10 }T

testing a session sending HTTP (a web page's POST to the repl's port): ended before a line runs - its body too
variable reached
client enter  s" 127.0.0.1" listener listener-port connect  leave-actor  conn !
answer
heard b-clear
s\" POST / HTTP/1.1\nHost: 127.0.0.1\nContent-Type: text/plain\n\ntrue reached !\n" conn @ net-write
: settle ( -- )  50 0 do  10 net-poll drop  deliver  loop ;
settle
T{ reached @  s" error" heard? -> false false }T
: host-only ( -- )   \ (a Host header first, any case, is HTTP as well)
    client enter  s" 127.0.0.1" listener listener-port connect  leave-actor  conn !  answer
    s\" hOsT: x\ntrue reached !\n" conn @ net-write  settle ;
host-only
T{ reached @ -> false }T

listener net-close
test-summary
