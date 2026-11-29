\ sharing (basis/sharing): once-per - one look for the node's many askers, its answer theirs for ms; a value
\ replaced for the node's actors while they read it (shared-swap!, shared@, shared-with) - and nothing kept but it
IN: test-sharing
USING: tester actors system json sharing ;

shared-variable looked    \ how many times a look was made
shared-variable answers   \ the askers' answers, added up ...
shared-variable answered  \ ... and how many have answered
: look-up ( -- v )  1 looked +!  30 sleep-ms  <map> {: m :}  looked @ 10 * s" n" m s-at!  m ;
: ask ( -- n )  s" company:7" 1000 ['] look-up once-per {: v :}  s" n" v json-int ;
message asked ( -- )
behaviour asker  on asked ( -- )  ask answers +!  1 answered +! ;  end-behaviour
: settle ( n -- )   \ till n have answered (the clock's waits run meanwhile)
    {: n :}  2000 0 do  answered @ n >= if  leave  then  deliver  1 sleep-ms  loop ;
: ask-three ( -- )  0 answered !  0 answers !  3 0 do  asker -1 s" asker" spawn send asked  loop  3 settle ;

testing once-per: three asking together - one look, its answer each one's
T{ ask-three  looked @  answers @ -> 1 30 }T
testing  within ms: the answer kept, no look; forgotten: looked again
T{ ask-three  looked @ -> 1 }T
T{ s" company:7" once-forget  ask-three  looked @  answers @ -> 2 60 }T
testing  past ms: looked again
: ask-soon ( -- n )  s" company:8" 20 ['] look-up once-per {: v :}  s" n" v json-int ;
T{ ask-soon drop  looked @  50 sleep-ms  ask-soon drop  looked @ - -> -1 }T
testing  a look that fails: thrown to its asker, the next asker looks again
variable fail-next
: flaky ( -- v )  fail-next @ if  0 fail-next !  -9 throw  then  7 ;
: ask-flaky ( -- v )  s" flaky" 1000 ['] flaky once-per ;
T{ true fail-next !  ' ask-flaky catch  ask-flaky -> -9 7 }T

testing shared-swap!, shared@ (a copy, the caller's), shared-with (the value itself)
shared-variable lookups
: a-list ( n -- l )  {: n :}  list {: l :}  n 0 ?do  i l push  loop  l ;
: swapped ( -- n )  3 a-list lookups shared-swap!  lookups shared@ length ;
T{ swapped -> 3 }T
: copy-own? ( -- flag )  lookups shared@ {: c :}  99 c push  lookups shared@ length 3 = ;
T{ copy-own? -> true }T
: read-in-place ( -- n )  {: | n :}  [: length to n ;] lookups shared-with  n ;
T{ read-in-place -> 3 }T
testing  nothing kept but the value in: the one before let go as it is replaced
objects constant before
T{ [: 5 a-list lookups shared-swap!  2 a-list lookups shared-swap! ;] with-scratch  objects before - -> 0 }T

test-summary
