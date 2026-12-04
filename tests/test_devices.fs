\ devices on the loop (net's): another program (program-open), a serial port (serial-open) - each a connection of the
\ actor that opens it, its bytes net-received, written by net-write, its end net-closed; a program's own end told
\ (program-ended), and ended as its connection is let go. The terminal's own check is tests/terminal_check.py.
IN: test-devices
USING: tester actors net system ;

objects constant objects-before
: windows? ( -- flag )  s" OS" getenv if  s" Windows_NT" s=  else  false  then ;
\ its input echoed, then - a moment after that input's end - one line more
: cat-command ( -- a n )
    windows? if  s\" findstr \"^\" & ping -n 2 127.0.0.1 >nul & echo after"  else  s" cat; sleep 1; echo after"  then ;
: long-command ( -- a n )  windows? if  s" ping -n 30 127.0.0.1"  else  s" sleep 30"  then ;
: killed-status ( -- n )  windows? if  1  else  -1  then ;

message run ( command n -- )
variable out   variable closed   variable ended   variable status   variable conn
<bytes> constant heard   heard rescue-all drop

behaviour runner
  on run ( command n -- )  program-open conn ! ;
  on net-received ( conn -- )  {: c :}  c net-input heard b-append  c net-input nip c net-consume  1 out ! ;
  on net-closed ( conn -- )  drop  1 closed ! ;
  on program-ended ( conn status -- )  status !  conn @ = ended ! ;
end-behaviour
state: nothing end-state
runner nothing s" runner" spawn constant running

: pump ( var -- )  {: v :}  500 0 do  10 net-poll drop  deliver  v @ if leave then  loop ;
: fresh ( -- )  heard b-clear  0 out !  0 closed !  0 ended !  -99 status ! ;
: heard? ( a n -- flag )  heard b-data 2swap s-find 0>= ;
: start ( command n -- )  fresh  running send run  deliver ;

testing a program's output read; its end told - its output's (net-closed), its own (program-ended, its status)
s" echo hello" start
T{ ended pump  closed pump  s" hello" heard? -> true }T
T{ closed @  ended @  status @ -> 1 true 0 }T
testing its status, as the shell gives it
s" exit 3" start
T{ ended pump  ended @ status @ -> true 3 }T
testing what is written its input; net-shut its input's end (cat ends with it) - its output read on after
cat-command start
running enter  s" ping" conn @ net-write  conn @ net-shut  leave-actor
T{ ended pump  s" ping" heard?  s" after" heard?  ended @ -> true true true }T
testing program-kill: a program that would run on ended now (a signal: status -1; Windows: its job's code, 1)
long-command start
running enter  conn @ program-kill  leave-actor
T{ ended pump  ended @  status @ killed-status = -> true true }T
testing its connection closed (net-close): the program ended too
long-command start
running enter  conn @ net-close  leave-actor
T{ ended pump  ended @ -> true }T
testing outside an actor: an error (what happens is told to an actor); a program-kill of no program's: an error
T{ s" echo" ' program-open catch nip nip -> -1 }T
running enter
T{ s" /nonexistent-device" 115200 ' serial-open catch nip nip nip -> -1 }T
T{ error-message s" /nonexistent-device" s-find 0>= -> true }T
leave-actor

\ a serial port: a pty's other end, which a small program (Python's) makes, says the name of, and answers on - each
\ byte that comes sent back in capitals
: no-pty? ( -- flag )  windows? if  true exit  then  s" command -v python3 >/dev/null" shell 0<> ;
: skip-without-pty ( -- )
    no-pty? if  ." (no pty to be a serial port here: the rest skipped)" cr  running kill  deliver  test-summary skip-file  then ;
skip-without-pty

message open-port ( path n -- )
message say ( a n -- )
variable port
behaviour on-serial
  on open-port ( path n -- )  115200 serial-open port ! ;
  on say ( a n -- )  port @ net-write ;
  on net-received ( conn -- )  {: c :}  c net-input heard b-append  c net-input nip c net-consume  1 out ! ;
  on net-closed ( conn -- )  drop  1 closed ! ;
end-behaviour
on-serial nothing s" serial" spawn constant serial

: pty-answerer ( -- a n )
    s\" python3 -c \"import os,pty,tty,sys\nm,s=pty.openpty()\ntty.setraw(s)\nprint(os.ttyname(s),flush=True)\nwhile True:\n d=os.read(m,1024)\n os.write(m,d.upper())\"" ;
pty-answerer start
T{ out pump  out @ -> 1 }T
: pty-name ( -- s n )  heard b-data {: a n :}  a n s\" \n" s-find {: at :}  at 0< abort" no pty's name"  a at >string ;
pty-name over >r  fresh  serial send open-port  deliver  r> dispose
testing serial-open: a pty's other end at 115200 baud - what is written goes, what comes is told
s" ping" serial send say  deliver
T{ out pump  s" PING" heard? -> true }T
T{ port @ conn-peer  over >r  s" /dev/" s-starts?  r> dispose -> true }T
testing the device gone (the program, with its pty, ended): net-closed
fresh  running enter  conn @ program-kill  leave-actor
T{ closed pump  closed @ -> 1 }T
testing a speed the system hasn't: an error saying so
serial enter
T{ s" /dev/null" 12345 ' serial-open catch nip nip nip -> -1 }T
T{ error-message s" no speed of 12345" s-find 0>= -> true }T
leave-actor

serial kill  running kill  deliver  heard dispose
T{ objects objects-before - -> 0 }T
test-summary
