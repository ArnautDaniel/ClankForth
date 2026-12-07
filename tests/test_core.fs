\ the core language: stacks, arithmetic, control flow, defining words, floats, strings, tasks
IN: test-core
USING: tester frames ;

testing stack words
T{ 1 2 swap -> 2 1 }T
T{ 1 2 over -> 1 2 1 }T
T{ 1 2 3 rot -> 2 3 1 }T
T{ 1 2 3 -rot -> 3 1 2 }T
T{ 1 2 nip -> 2 }T
T{ 1 2 tuck -> 2 1 2 }T
T{ 1 2 2dup -> 1 2 1 2 }T
T{ 0 ?dup -> 0 }T
T{ 5 ?dup -> 5 5 }T
T{ 1 2 3 2 pick -> 1 2 3 1 }T
T{ 1 >r r@ r> -> 1 1 }T

testing arithmetic
T{ 7 3 / -> 2 }T
T{ -7 3 / -> -3 }T
T{ -7 3 mod -> 2 }T
T{ 7 3 /mod -> 1 2 }T
T{ 1000000 3000 2000 */ -> 1500000 }T
T{ 3 4 min 3 4 max -> 3 4 }T
T{ -5 abs 5 negate -> 5 -5 }T
T{ 1 3 lshift 16 2 rshift -> 8 4 }T
T{ 3 0 5 within 5 0 5 within -> true false }T
T{ 12 0 10 clamp -> 10 }T
T{ $ff #10 %101 -> 255 10 5 }T
T{ 'A' -> 65 }T
testing sums wrap round, as Forth's do: the largest and one more is the smallest
-1 1 rshift constant largest   largest negate 1- constant smallest
T{ largest 1+  largest 1 +  smallest 1-  smallest negate  largest 2 * -> smallest smallest largest smallest -2 }T
T{ variable w  largest w !  1 w +!  w @ -> smallest }T

testing comparisons
T{ 1 2 < 2 1 < -> true false }T
T{ 0 0= 1 0= -> true false }T
T{ -1 1 u< -> false }T

testing if else then
: sign ( n -- s ) dup 0< if drop -1 else 0> if 1 else 0 then then ;
T{ -5 sign 0 sign 9 sign -> -1 0 1 }T

testing begin loops
: count-down ( n -- 0 ) begin 1- dup 0= until ;
T{ 10 count-down -> 0 }T
: sum-to ( n -- sum ) 0 swap begin dup while tuck + swap 1- repeat drop ;
T{ 4 sum-to -> 10 }T

testing do loops
: sum-i ( n -- sum ) 0 swap 0 do i + loop ;
T{ 5 sum-i -> 10 }T
: qsum ( n -- sum ) 0 swap 0 ?do i + loop ;
T{ 0 qsum 3 qsum -> 0 3 }T
: down ( -- ... ) 0 3 do i -1 +loop ;
T{ down -> 3 2 1 0 }T
: by2 ( -- ... ) 7 0 do i 2 +loop ;
T{ by2 -> 0 2 4 6 }T
: first-over ( limit -- i ) 100 0 do i over > if drop i leave then loop ;
T{ 5 first-over -> 6 }T
: grid ( -- n ) 0 3 0 do 4 0 do i j * + loop loop ;
T{ grid -> 18 }T
\ a loop ends crossing limit-1 to limit, not as index - limit wraps past the largest number to the smallest
: past-max ( -- n )  0  0 9223372036854775807 do  1+  dup 3 = if leave then  loop ;
T{ past-max -> 3 }T
: by-quarter ( -- n )  0  0 0 do  1+  4611686018427387904 +loop ;   \ (2^62: 0, 2^62, -2^63, -2^62 - four)
T{ by-quarter -> 4 }T

testing case
: name-of ( n -- c ) case 1 of 'a' endof 2 of 'b' endof drop 'z' 0 endcase ;
T{ 1 name-of 2 name-of 9 name-of -> 'a' 'b' 'z' }T

testing variables constants values
variable v  42 v !
T{ v @ -> 42 }T
T{ 3 v +! v @ -> 45 }T
7 constant seven
T{ seven -> 7 }T
10 value ten
T{ ten -> 10 }T
20 to ten
T{ ten -> 20 }T
: set-ten 30 to ten ;
T{ set-ten ten -> 30 }T

testing defer is
defer greet
: hello 1 ;  : bye-word 2 ;
' hello is greet
T{ greet -> 1 }T
' bye-word is greet
T{ greet -> 2 }T

testing create does>
: array ( n "name" -- ) create cells allot does> ( i -- addr ) swap cells + ;
4 array arr
T{ 11 0 arr !  22 3 arr !  0 arr @ 3 arr @ -> 11 22 }T
: counter create 0 , does> dup @ 1+ dup rot ! ;
counter ticks
T{ ticks ticks ticks -> 1 2 3 }T

testing recursion
: fact ( n -- n! ) dup 1 > if dup 1- recurse * then ;
T{ 5 fact -> 120 }T
: fib ( n -- f ) dup 2 < if exit then dup 1- recurse swap 2 - recurse + ;
T{ 10 fib -> 55 }T

testing :noname execute
:noname 6 7 * ; constant times
T{ times execute -> 42 }T
T{ ' seven execute -> 7 }T

testing floats
T{ 1.5e 2e f* 3e 1e-9 f~ -> true }T
T{ 2e fsqrt fsq 2e 1e-9 f~ -> true }T
T{ 7.9e f>s -7.9e f>s -> 7 -7 }T
T{ 3 s>f 2e f/ 1.5e f= -> true }T
T{ 1e 2e f< 2e 1e f< -> true false }T
T{ pi 180e f/ 90e f* fsin 1e 1e-9 f~ -> true }T
fvariable fv  2.5e fv f!
T{ fv f@ 2.5e f= -> true }T
1.25e fconstant fc
T{ fc 1.25e f= -> true }T
create f32 4 allot  0.75e f32 sf!
T{ f32 sf@ 0.75e f= -> true }T
T{ fdepth -> 0 }T

testing fvalues: to stores a float, at the prompt and in a definition; +to adds to a value and an fvalue
1.5e fvalue fval
T{ fval 1.5e f= -> true }T
2.5e to fval
T{ fval 2.5e f= -> true }T
: set-fval ( F: x -- )  to fval ;
T{ 3.5e set-fval fval 3.5e f= fdepth -> true 0 }T
0.25e +to fval
T{ fval 3.75e f= -> true }T
: bump-fval ( -- )  0.25e +to fval ;
T{ bump-fval fval 4e f= -> true }T
10 value tens
5 +to tens
T{ tens -> 15 }T
: bump-tens ( -- )  3 +to tens ;
T{ bump-tens tens -> 18 }T

testing strings
: hi s" hello" ;
T{ hi nip -> 5 }T
T{ hi s" hello" s= hi s" help!" s= -> true false }T
T{ hi drop c@ -> 'h' }T

testing 2! 2@
create pair 2 cells allot
T{ 1 2 pair 2! pair 2@ -> 1 2 }T

testing memory
create buf 8 allot
T{ buf 8 0 fill  $1234 buf w!  buf w@ buf c@ -> $1234 $34 }T
T{ -2 buf l!  buf sl@ buf l@ -> -2 $fffffffe }T

testing tasks
variable steps
: stepper 3 0 do 1 steps +! yield loop ;
0 steps !  ' stepper start-task drop
T{ steps @ -> 0 }T
1 tick-tasks
T{ steps @ -> 1 }T
5 tick-tasks
T{ steps @ -> 3 }T
variable woke
: sleeper 10 wait -1 woke ! ;
0 woke !  ' sleeper start-task drop
5 tick-tasks
T{ woke @ -> 0 }T
10 tick-tasks
T{ woke @ -> -1 }T
: forever begin yield again ;
' forever start-task constant tid
2 tick-tasks  tid stop-task  1 tick-tasks
T{ 0 -> 0 }T

testing held tasks, resume, restart
0 steps !  ' stepper start-held-task constant held
3 tick-tasks
T{ steps @ -> 0 }T
T{ held resume steps @ -> -1 1 }T
T{ held resume held resume held resume steps @ -> -1 -1 0 3 }T
T{ held resume -> 0 }T
variable path
: second-step  2 path !  yield  3 path ! ;
: first-step  1 path !  ['] second-step restart  99 path ! ;
' first-step start-held-task constant hop
T{ hop resume path @ -> -1 2 }T
T{ hop resume path @ -> 0 3 }T
: deep  1 2 3  ['] second-step restart ;
: deeper  deep 4 5 ;
' deeper start-held-task constant hop2
T{ hop2 resume hop2 resume path @ -> -1 0 3 }T

testing a wait inside catch: the task goes on inside it; an error after the wait caught there
variable got   variable after
: waits-in ( -- )  [: 3 wait  42 got ! ;] catch  after ! ;
-1 after !  ' waits-in start-task drop
T{ 2 tick-tasks  after @ got @ -> -1 0 }T
T{ 3 tick-tasks  after @ got @ -> 0 42 }T
: fails-after ( -- )   \ (what it left on the stack before the error gone, the 7 below it kept)
    7 [: 2 wait  1 2 3  true abort" after the wait"  2drop drop ;] catch  got !  after ! ;
0 after !  ' fails-after start-task drop
T{ 5 tick-tasks  after @ got @ -> 7 -1 }T
T{ error-message s" after the wait" s= -> true }T
testing catches within each other, a wait in each: the inner's error the inner's, the outer's the outer's
variable inner   variable outer
: nested-catches ( -- )
    [:  [: yield  true abort" inner" ;] catch inner !
        yield  true abort" outer" ;] catch outer ! ;
' nested-catches start-task drop
T{ 5 tick-tasks  inner @ outer @ -> -1 -1 }T
T{ error-message s" outer" s= -> true }T
testing a task waiting inside a catch, resumed from inside another catch (other depths): its own catch catches
: waits-then-fails ( -- )  [: yield  true abort" late" ;] catch got !  99 after ! ;
' waits-then-fails start-held-task constant wtf
0 after !  0 got !
T{ wtf resume -> -1 }T
T{ [: [: wtf resume drop ;] catch ;] catch -> 0 0 }T
T{ got @ after @ -> -1 99 }T
testing restart and stop-task from inside a catch, after a wait in it
: restarted ( -- )  5 path ! ;
: restarts-in ( -- )  [: yield  ['] restarted restart ;] catch  77 path ! ;
0 path !  ' restarts-in start-task drop
T{ 5 tick-tasks  path @ -> 5 }T
: stops-in ( -- )  [: yield  me stop-task ;] catch drop  77 path ! ;
0 path !  ' stops-in start-task drop
T{ 5 tick-tasks  path @ -> 0 }T
T{ [: 1 0 ;] catch -> 1 0 0 }T   \ (the interpreter's catch as it was)
testing catches deeper than a task's frames (threaded: 16): the code after them still runs
variable level   variable deep-after
defer nest-again
: nest ( -- )  level @ 0= if  2 wait exit  then  -1 level +!  ['] nest-again catch drop ;
' nest is nest-again
: deep-catches ( -- )  nest  1 deep-after ! ;
17 level !  0 deep-after !  ' deep-catches start-task drop
T{ 10 tick-tasks  deep-after @ -> 1 }T
testing a catch a task waited in, its error in a later turn begun elsewhere: what that turn was doing kept
: fails-later ( -- )  [: yield  true abort" late" ;] catch got ! ;
' fails-later start-held-task constant later1
' fails-later start-held-task constant later2
T{ later1 resume  later2 resume -> -1 -1 }T
T{ s" later1 resume drop 123" evaluate -> 123 }T   \ (the evaluated line goes on)
: kept-definition ( -- n )  [ later2 resume drop ] 5 ;
T{ kept-definition -> 5 }T   \ (the definition compiled round it kept)

testing errors recover
: bad s" 1 2 nosuchword" evaluate ;
T{ ' bad catch -> -1 }T
T{ error-message s" unknown word nosuchword" s= -> true }T
: good 5 ;
T{ ' good catch -> 5 0 }T

testing the call chain: the words running, innermost first
: chain-inner ( -- addr len )  backtrace ;
: chain-outer ( -- addr len )  chain-inner ;
T{ chain-outer s" chain-inner <- chain-outer" s= -> true }T

testing the version: forth.h's CLANKFORTH_VERSION, major.minor.patch
T{ clankforth-version s" ." s-find 0> -> true }T

testing with-output: what a word prints, gathered into a string; see-xt shows any token
T{ [: 1 . ." two" ;] with-output  dup string s" 1 two" s=  swap dispose -> true }T
: printed-twice ( -- )  ." x" ." y" ;
T{ ' printed-twice with-output string s" xy" s= -> true }T
T{ [: ['] printed-twice see-xt ;] with-output string s" printed-twice" s-find 0>= -> true }T
: walks ( -- n )  { 1 2 } [: 1+ ;] map  [: ;] each  [: 1 ;] [: 2 ;] bi + ;
T{ [: ['] walks see-xt ;] with-output string s" [: 1+ ;] map [: ;] each [: 1 ;] [: 2 ;] bi + ;" s-find 0> -> true }T   \ (code after a quotation shown too)
: escaped ( -- s )  " a\"b\\c\n\x01" ;
T{ [: ['] escaped see-xt ;] with-output string s\" \" a\\\"b\\\\c\\n\\x01\" ;" s-find 0> -> true }T   \ (a literal shown to read back)
T{ [: ." (what it printed goes out)" cr  0 @ drop ;] ' with-output catch nip -> -1 }T

testing locals: {: a b -- :} take from the stack (the last name the top), | starts one at 0, to stores
: l-sub ( a b -- a-b )  {: a b -- difference :}  a b - ;
T{ 10 3 l-sub -> 7 }T
: l-swap3 ( a b c -- c b a )  {: a b c :}  c b a ;
T{ 1 2 3 l-swap3 -> 3 2 1 }T
: l-acc ( n -- sum )  {: n | sum :}  n 0 ?do  sum i + to sum  loop  sum ;
T{ 5 l-acc -> 10 }T
: l-early ( n -- x )  {: n :}  n 0< if  0 exit  then  n 2 * ;
T{ -4 l-early  6 l-early -> 0 12 }T
: l-nested ( a -- b )  {: a :}  a 1+  a l-sub ;   \ (a word with locals calling another)
T{ 5 l-nested -> 1 }T
: l-quote ( a -- b )  {: a :}  [: {: x :} x 100 * ;] a swap execute  a + ;
T{ 3 l-quote -> 303 }T
: l-r ( a -- a )  {: a :}  a >r  r>  a + ;   \ (the return stack still free to use)
T{ 4 l-r -> 8 }T
testing float locals: F: makes the names after it floats (taken from the float stack), | starts them at 0
: fl-sub ( F: x y -- x-y )  {: F: x y :}  x y f- ;
T{ 10e 3e fl-sub f>s -> 7 }T
: fl-mixed ( n F: x -- n*x )  {: n F: x :}  n s>f x f* ;
T{ 4 2.5e fl-mixed f>s -> 10 }T
: fl-acc ( n -- ) ( F: -- sum )  {: n | F: sum :}  n 0 ?do  sum 0.5e f+ to sum  loop  sum ;
T{ 6 fl-acc f>s -> 3 }T
: fl-order ( a -- a x c ) ( F: x -- )  {: a F: x | c :}  a  x f>s  c ;   \ (the cells and the floats each in their own order)
T{ 1 9e fl-order -> 1 9 0 }T

testing +to: a local added to - a cell's, a float's, its word's from inside a quotation
: l-plus ( n -- sum )  {: n | sum :}  n 0 ?do  i +to sum  loop  sum ;
T{ 5 l-plus -> 10 }T
: fl-plus ( n -- ) ( F: -- sum )  {: n | F: sum :}  n 0 ?do  0.5e +to sum  loop  sum ;
T{ 6 fl-plus f>s -> 3 }T
: l-plus-quoted ( -- n )  {: | n :}  [: 7 +to n ;] execute  [: 2 +to n ;] execute  n ;
T{ l-plus-quoted -> 9 }T

testing several {: :} in one definition: each takes its values where it stands
: l-two ( a -- n )  {: a :}  a 2 *  {: b :}  a b + ;
T{ 3 l-two -> 9 }T
: l-two-early ( a -- a | b h ) ( F: | half -- )  dup 0< if  exit  then  {: a :}  a 1+  {: b F: half :}  b half f>s ;
T{ -1 l-two-early  4 1.5e l-two-early -> -1 5 1 }T

: l-in-loop ( n -- sum )  {: n | sum :}  n 0 ?do  i 2 * {: twice :}  sum twice + to sum  loop  sum ;
T{ 4 l-in-loop -> 12 }T

testing combinators: dip keep bi tri bi@ when unless ?
T{ 1 2 [: 10 + ;] dip -> 11 2 }T
T{ 1 5 2 3 [: + ;] 2dip -> 6 2 3 }T
T{ 5 [: dup * ;] keep -> 25 5 }T
T{ 2 3 [: + ;] 2keep -> 5 2 3 }T
T{ 4 [: 1+ ;] [: 1- ;] bi -> 5 3 }T
T{ 4 [: 1+ ;] [: 1- ;] [: 2* ;] tri -> 5 3 8 }T
T{ 2 3 [: 10 * ;] bi@ -> 20 30 }T
T{ 7 true [: 1+ ;] when  7 false [: 1+ ;] when -> 8 7 }T
T{ 7 true [: 1+ ;] unless  7 false [: 1+ ;] unless -> 7 8 }T
T{ true 1 2 ?  false 1 2 ? -> 1 2 }T

testing enum: constants from 0, a number sets the next, name>name names a value
enum: colour  red green blue ;
enum: act  $36 hide  $52 lie-down rise ;
T{ red green blue -> 0 1 2 }T
T{ hide lie-down rise -> $36 $52 $53 }T
T{ blue colour>name s" blue" s= -> -1 }T
T{ 99 act>name s" ?" s= -> -1 }T
enum: way  ahead       \ the first
    ( none here ) back \ the second
    10 aside ;
T{ ahead back aside -> 0 1 10 }T

testing strings: a list of words as strings, a number sets the next index, "" outside it
strings: files  intro.sfd  DIR\menu.sfd   \ the first two
    ( a gap ) 4 end.sfd ;
T{ 0 files s" intro.sfd" s= -> -1 }T
T{ 1 files s" DIR\menu.sfd" s= -> -1 }T
T{ 2 files nip  3 files nip  9 files nip  -1 files nip -> 0 0 0 0 }T
T{ 4 files s" end.sfd" s= -> -1 }T

testing add-root: a folder USING: looks in, taken from this file's; given again, nothing
s" roots" add-root  s" roots" add-root
USING: rooted ;
T{ 21 rooted-twice -> 42 }T
T{ s" " ' add-root catch nip nip -> -1 }T

testing skip-file: the rest of the source being read skipped
T{ s" 1 skip-file 2" evaluate -> 1 }T
: stop-here ( -- )  skip-file ;
T{ s" 3 stop-here 4" evaluate -> 3 }T
testing enum: past the largest number it wraps, as sums do
enum: wrapping 9223372036854775807 top-one past-top ;
T{ past-top -> -9223372036854775807 1- }T

testing random numbers: in range, and the same again from the same seed
: rolls ( -- a b c )  6 random  6 random  1000000 random ;
: same-rolls? ( -- flag )  77 seed-random rolls  77 seed-random rolls {: a b c d e g :}  a d =  b e = and  c g = and ;
T{ same-rolls? -> true }T
: in-range? ( -- flag )  true  1000 0 do  6 random dup 0< swap 5 > or if drop false then  loop ;
T{ in-range? -> true }T
T{ 0 ' random catch nip -> -1 }T
T{ frandom fdup f0< 0= 1e f< -> true true }T

testing unsigned and double-width arithmetic
T{ -1 2 u/  -1 10 umod  7 2 u/mod -> $7fffffffffffffff 5 1 3 }T
T{ -1 2 um*  -3 4 m* -> -2 1 -12 -1 }T
T{ -1 1 2 um/mod -> 1 -1 }T
T{ 0 2 2 ' um/mod catch nip nip nip -> -1 }T   \ (a quotient past a cell)
\ (whole cells' worth: where the machine has no 128-bit number these go by halves and a bit at a time)
T{ -1 -1 um* -> 1 -2 }T
T{ $123456789abcdef0 $fedcba9876543210 um*  $fedcba9876543210 um/mod -> 0 $123456789abcdef0 }T
T{ 5 1 7 um/mod  6 1 7 um/mod -> 0 2635249153387078803 1 2635249153387078803 }T
T{ -1 -1 m*  $8000000000000000 -1 m*  $7fffffffffffffff -2 m* -> 1 0 $8000000000000000 0 2 -1 }T
T{ $7fffffffffffffff 6 3 */  $4000000000000000 16 32 */ -> -2 $2000000000000000 }T
T{ -7 2 3 */  7 2 -3 */  -7 -2 3 */  -7 -2 -3 */ -> -4 -4 4 -4 }T   \ (toward zero)
T{ 1 0 ' u/ catch nip nip -> -1 }T

testing a task whose text fails inside a quotation leaves the interpreter interpreting (it was left compiling)
: bad-quotation ( -- )  s" [: 1 no-such-word-at-all ;]" evaluate ;
: task-failed ( -- )  [: ['] bad-quotation start-task drop  3 frames:tick-tasks ;] with-output dispose ;
T{ task-failed  state @  1 2 + -> 0 3 }T

test-summary
