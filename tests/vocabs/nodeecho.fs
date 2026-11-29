\ (test_nodes.fs) run in a node of its own by start-node: an actor that answers, registered as "echo"
IN: vocabs.nodeecho
USING: actors accessors vocabs.nodemsgs ;
behaviour echo
  on ping ( n -- )  1+ sender send pong ;
  on carry ( s l p -- )  {: s l p :}
      s string nip  l length +  p label>> string nip +  p weight>> +  sender send carried
      s dispose  l dispose  p label>> dispose  p dispose ;
  on carry-on ( s l p -- )  drop 2drop ;
  on carry-map ( m b -- )  {: m b :}
      s" n" m s-at drop  7 m at drop +  b b-length +  sender send carried ;
  on count-objects ( -- )  objects sender send carried ;
  on tell-object ( x -- )  object? sender send carried ;
  on bounce ( p -- )  sender send bounced ;
  on halt ( -- )  bye ;
end-behaviour
\ (objects of this node's own, in its table's first slots: a cell that names one of the test's there names one here,
\ by its slot - and must not by what else a reference has)
list rescue-all constant kept-here
: keep-some ( -- )  300 0 do  s" one of the echo node's own" >string drop rescue-all kept-here push  loop ;
keep-some
echo -1 s" echo" spawn  s" echo" rot register-name
