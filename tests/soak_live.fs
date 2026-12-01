\ A soak of long-lived live pages: many pages open at once, each taking events, a timer of its own that starts itself
\ again (after-do), and changes to a jsondb collection it watches - for SOAK_SECONDS (5 here, under ctest; set it to
\ hours before a release), then every page's state checked against what it was sent, and the objects counted back.
\ Run with CLANKFORTH_COLLECT_ALWAYS=1 too (CI's second pass does): a page's state losing what it was just given
\ shows here at once. docs/stability.md.
IN: soak-live
USING: tester actors net system json jsondb html http.live ;

20 constant pages
20 constant notes-kept      \ a page's list kept this long (the oldest let go)
25 constant tick-ms         \ each page's timer
50 constant write-ms        \ the collection written this often

: soak-seconds ( -- n )  s" SOAK_SECONDS" getenv 0= if  5 exit  then  string>int? 0= if  5  then ;

: wipe ( dir n -- )
    {: a n :}  a n dir? 0= if  exit  then
    a n dir-list {: l :}  l length 0 ?do  a n s" /" s+  i l nth string s+  delete-file  loop  a n delete-file ;
s" soak-live-data" wipe
s" soak-live-data" db-open constant db

\ ---- the page ----
state-int: count   state-int: ticks   state-int: seen   state-list: notes   state-map: draft
: show ( -- )  <p  count@ number  p> ;
variable ticker-xt   \ (its own token, to start itself again)
: ticker ( -- )  ticks@ 1+ ticks!  ticker-xt @ tick-ms after-do drop ;
' ticker ticker-xt !
: s-mount ( params -- )
    drop  0 count!  0 ticks!  0 seen!
    s" items" db db-watch drop  ['] ticker tick-ms after-do drop ;
: s-render ( -- )  s" count" ['] show region  <ul  notes@ [: <li number li> ;] each  ul> ;
: trimmed ( -- )   \ (the oldest let go: the list kept notes-kept long - a new one put in, the old let go by notes!)
    notes@ {: l :}  l length notes-kept > if  l  l length notes-kept -  l length subseq notes!  then ;
: add ( n -- )
    {: n :}  count@ n + count!
    [: {: l :}  count@ l push ;] notes-with  trimmed
    [: {: m :}  count@ n>str >string drop s" last" m s-at! ;] draft-with ;
: s-changed ( c id rev json -- )  2drop 2drop  seen@ 1+ seen! ;
live-view soak-view
    mount: s-mount
    render: s-render
    event#: add add
    changed: s-changed
end-live-view

\ ---- the driver: the pages opened, each sent events in turn, the collection written, till the time is up ----
list rescue-all constant opened
shared-variable sent       \ events answered, all told
shared-variable failures   \ answers whose state wasn't what was sent
shared-variable done
shared-variable slow-timers   \ pages whose timer ticked less than a quarter of what it should have
shared-variable unseen        \ pages that saw none of the collection's changes
message soak-go ( seconds -- )
: answer-state ( s -- m )   \ the state an answer says (in the handler's region)
    string json> {: v :}  s" state" v json-map ;
: check ( s expected -- )   \ the answer's count what the page was sent; its list as long as kept, its last the count
    {: s want :}  s answer-state {: st :}
    s" count" st json-int want <> if  1 failures +!  exit  then
    s" notes" st json-list {: l :}
    l length want notes-kept min <>  if  1 failures +!  exit  then
    l length if  l length 1- l nth want <> if  1 failures +!  then  then ;
: open-page ( -- )
    live-page live-state s" soak-page" spawn {: pg :}
    <map> soak-view s" /" >string drop pg send live-start  await live-html 2drop
    pg opened push ;
: open-pages ( -- )  pages 0 do  open-page  loop ;
: write-item ( i -- )  {: i :}  s\" {\"n\":1}" s" items" i 10 mod n>str db db-put 2drop ;
: event-round ( k -- )   \ every page sent one event (1 more); answered, its state checked
    {: k :}
    opened [: {: pg :}   \ (each in a scratch region: the driver's one long handler keeps nothing of the answers)
        [: s" add" >string drop  1  self pg send live-test-event  await live-test-seen  k check  1 sent +! ;] with-scratch ;] each ;
: last-look ( secs -- )   \ each page looked at once more: its timer ran all the while, it saw the changes
    {: secs :}
    opened [: {: pg :}
        [:  self pg send live-test-look  await live-test-seen answer-state {: st :}
            s" ticks" st json-int  secs 1000 * tick-ms / 4 /  < if  1 slow-timers +!  then
            s" seen" st json-int 0= if  1 unseen +!  then ;] with-scratch ;] each ;
behaviour soak-driver
    on soak-go ( seconds -- )
        {: secs | until-ms last-write k :}  open-pages
        ms-now secs 1000 * + to until-ms  ms-now to last-write
        begin  ms-now until-ms <  while
            k 1+ to k  k event-round
            ms-now last-write - write-ms > if  k write-item  ms-now to last-write  then
            1 sleep-ms
        repeat
        secs last-look
        true done ! ;
end-behaviour

objects constant objects-before
soak-driver -1 s" soak-driver" spawn constant driver
soak-seconds driver send soak-go
: settle ( -- )  begin  done @ 0=  while  deliver  1 net-poll drop  repeat ;   \ (timers fire as it polls)
settle

testing every page's state what it was sent, round after round (count, its list, its last); events answered
T{ failures @  sent @ pages > -> 0 true }T
testing each page's timer ran all the while (its after-do starting itself again); each saw the collection's changes
.( timers: ) slow-timers @ . .(  unseen: ) unseen @ . .(  sent: ) sent @ . cr
T{ opened length  slow-timers @  unseen @ -> pages 0 0 }T

testing the pages gone: the objects back where they were (the collection's records aside)
: close-all ( -- )  opened [: kill ;] each  opened clear  50 0 do  deliver  1 net-poll drop  loop ;
close-all
.( objects: ) objects objects-before - . cr
T{ objects objects-before -  100 < -> true }T
db db-close  s" soak-live-data" wipe

test-summary
