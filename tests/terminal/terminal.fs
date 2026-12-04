\ the terminal's check (tests/terminal/check.py runs this under a pty of its own): what each key sends said back as
\ numbers, the size said as it changes, `q` the end - the terminal closed (put back), then the program's
USING: actors net ;

state: screen  cell field term  end-state
: say ( a n -- )  term @ net-write ;
: say-n ( n -- )  n>s say ;
behaviour keys
  on spawned ( -- )
      terminal? 0= abort" no terminal"
      terminal-open term !  s\" ready\n" say ;
  on net-received ( conn -- )
      {: c | quit :}
      c net-view  [: dup [char] q = if  true to quit  then  s" [" say  say-n  s" ]" say ;] each
      c net-input nip c net-consume
      quit if  c net-close  100 after drop  then ;   \ (closed once what was written has gone: said a moment after)
  on timer-fired ( timer -- )  drop  s\" closed\n" type  bye ;
  on terminal-resized ( conn -- )  drop  s" size " say  terminal-size swap say-n s"  " say say-n  s\" \n" say ;
end-behaviour
keys screen s" keys" spawn drop
serve
