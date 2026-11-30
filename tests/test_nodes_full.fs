\ nodes: the table full - start-node an error to catch, not the process aborted (the new node's setup asked for its
\ place before it had one); the nodes started before it untouched by the failed one's end
IN: test-nodes-full
USING: tester actors ;

: found ( addr len -- addr )  {: a n :}  nobody  300 0 do  drop  a n whereis  dup nobody <> if leave then  10 node-wait drop  loop ;
s" vocabs.nodeidle" start-node drop
T{ s" idler" found nobody <> -> true }T
variable started-ok
: fill-table ( -- )  begin  [: s" vocabs.nodekeeper" start-node drop ;] catch 0=  while  1 started-ok +!  repeat ;
testing start-node with the table full: an error caught, saying so; the idler still there after
T{ fill-table  error-message s" no room for another" s-find 0>=  started-ok @ 0> -> true true }T
T{ 300 node-wait drop  s" idler" whereis nobody <> -> true }T

test-summary
