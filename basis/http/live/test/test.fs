\ test.fs - a live view tested without a browser or a socket: its page mounted here, events sent it as the
\ browser's would be, and what it shows read back - each region's HTML, the whole body, its state, a redirect.
\
\   USING: tester json http.live http.live.test ;
\   0 counter live-open                          \ mounted (params: a map, or 0)
\   T{ s" count" live-region s" <p>0</p>" s= -> true }T
\   json-null s" inc" live-do                    \ an event, its value (json-null, a form's map ...)
\   T{ s" count" live-region s" <p>1</p>" s= -> true }T
\   T{ s" count" tested-state json-int@ -> 1 true }T
\   live-close
\
\ One page at a time. A push (live-tell, a timer, a database's change) is seen with live-look after it.
IN: http.live.test
USING: actors net system json http.live ;

10000 value live-test-ms   \ how long a test waits for the page's answer (a mount that asks a database: its answer
                           \ comes over the network, polled while it waits)

<PRIVATE
message lt-open ( params view -- )
message lt-do ( name value -- )
message lt-look ( -- )
shared-variable seen   \ the last answer (a string: its JSON), kept (one page tested at a time: the test's own)
variable the-page  \ the page actor
variable done
10 constant idle-poll-ms   \ (the network's wait when no actor can run: an answer that comes ends it)
: keep-seen ( s -- )  seen @ ?dup if  dispose  then  string >string drop rescue-all seen ! ;
behaviour lt-driver
    on lt-open ( params view -- )
        {: p v :}  live-page live-state s" live-test" spawn {: pg :}  pg the-page !
        p v s" /" >string drop pg send live-start  await live-html {: h st :}   \ (a tested page's path: "/")
        st 200 <> if   \ (its mount refused it: live-refuse - no page)
            [: s\" {\"refused\":" %s  st %n  s\" ,\"html\":" %s  h >json %s  s" }" %s ;] build keep-seen
            0 the-page !  true done !  exit
        then
        self pg send live-test-look  await live-test-seen keep-seen  true done ! ;
    on lt-do ( name value -- )
        {: s v :}  s v self the-page @ send live-test-event  await live-test-seen keep-seen  true done ! ;
    on lt-look ( -- )  self the-page @ send live-test-look  await live-test-seen keep-seen  true done ! ;
end-behaviour
lt-driver -1 s" live-test-driver" spawn constant driver
: wait-answer ( -- )   \ (the network polled meanwhile: what the page awaits may come over it)
    ms-now live-test-ms + {: deadline :}
    begin  done @ 0=  while
        ms-now deadline > abort" live.test: no answer from the page (its handler failed? the error is above)"
        deliver  actors-runnable? if  0  else  idle-poll-ms  then  net-poll drop   \ (a wait only when nothing can run:
                                                                          \ Windows's shortest sleep is ~15 ms)
    repeat ;
: answer ( -- m )   \ the last answer, read (a map, in the caller's region)
    seen @ 0= abort" live.test: no page open (live-open)"  seen @ string json> ;
PRIVATE>

\ the view's page mounted with those params (a map - as a route's :names and query give them - or 0), drawn
: live-open ( params view -- )
    {: p v :}  false done !  p 0= if  <map> to p  then  p v driver send lt-open  wait-answer ;
\ an event the page's script would send: its name, its value (json-null, a string, a form's map of fields)
: live-do ( value name n -- )
    {: v na nn :}  false done !  na nn >string drop  v driver send lt-do  wait-answer ;
\ the page drawn again as it is now (after a push: live-tell, a timer, a watched collection's change)
: live-look ( -- )  false done !  driver send lt-look  wait-answer ;
\ what the page shows: a region's HTML (inside its <div id=...>), the whole body, its state, where it was sent
: live-region ( id n -- a n )
    {: ia in :}  s" regions" answer json-map@ 0= if  s" " exit  then  {: r :}  ia in r json-string@ 0= if  s" "  then ;
: live-body ( -- a n )  s" html" answer json-string@ 0= if  s" "  then ;
: tested-state ( -- m )  s" state" answer json-map@ 0= if  <map>  then ;
\ ... as the last render saw it: what the view's load: read in it too (let go after the render, so not tested-state's)
: tested-loaded ( -- m )  s" loaded" answer json-map@ 0= if  <map>  then ;
: live-refused ( -- status )  s" refused" answer json-int@ 0= if  0  then ;   \ (live-refuse's status; 0 none)
: live-redirected ( -- a n )  s" redirect" answer json-string@ 0= if  s" "  then ;   \ ("" none)
: tested-page ( -- addr )  the-page @ address ;   \ (for live-tell)
\ the page gone (its actor killed: what it watched let go)
: live-close ( -- )  the-page @ ?dup if  dup alive? if  kill  else  drop  then  then  0 the-page !
    seen @ ?dup if  dispose  0 seen !  then ;
