\ test.fs - a router's requests answered without a socket: each request put through the router as a connection
\ would - the same reading of its head, the hooks, the route, the handler - and what was answered read back.
\
\   USING: tester http http.test ;
\   s" /users/42" site test-get
\   T{ tested-status  tested-body s" user 42" s= -> 200 true }T
\   s" POST" s" /posts" s\" Content-Type: application/json\r\n" s\" {\"title\":\"x\"}" site test-request
\   T{ tested-status  s" Location" tested-header nip -> 303 true true }T
\
\ The handler runs in an actor of this vocabulary's (it may await other actors, as a connection's does). One request
\ at a time; what was answered is kept till the next. Not a WebSocket's handshake: that takes a connection.
IN: http.test
USING: actors accessors net http ;

<PRIVATE
message ht-run ( text router -- )
shared-variable answered   \ the last answer as it was written (a string), kept till the next
variable done
2000 constant turns-max    \ (deliveries to wait for an answer, at most)
24 constant keep-bytes     \ (three cells: a body in chunks read so far, how far, the length needed - request-at's)
: keep-answer ( a n -- )  answered @ ?dup if  dispose  then  >string drop rescue-all answered ! ;
: zeros ( n -- b )  <bytes> {: b :}  0 ?do  0 b b-push  loop  b ;
\ the request in text put through the router, its answer kept: as a connection does it (http's next-request)
: run-request ( text router -- )
    {: t rt :}  0 new-request {: r :}  <bytes> r swap >>sent drop  keep-bytes zeros {: k :}
    t r k b-data drop http.private:request-at {: used :}
    used 0< if  used negate r http.private:refuse
    else used 0= if  s" http.test: the request isn't whole" r sent>> b-append
    else  r true >>keep drop  r rt http.private:run-handler
    then then
    r sent>> b-data keep-answer ;
behaviour ht-driver
    on ht-run ( text router -- )  run-request  true done ! ;
end-behaviour
ht-driver -1 s" http-test-driver" spawn constant driver
: wait-answer ( -- )
    turns-max 0 do  1 net-poll drop  deliver  done @ if  unloop exit  then  loop
    true abort" http.test: no answer (a handler waiting on what never comes?)" ;
: head-end ( -- n )  answered @ string s\" \r\n\r\n" s-find ;
: answer-head-lines ( -- a n )   \ its header lines (after the status line, before the blank line)
    answered @ string head-end {: a n e :}  a e s\" \r\n" s-find {: l :}
    l 0< if  s" "  exit  then  a n l 2 + e l - 2 - s-slice ;
PRIVATE>

\ a request answered: method, path (and ?query), more headers (each ending CR LF, or ""), a body (or "")
: test-request ( method n path n headers n body n router -- )
    {: ma mn pa pn ha hn ba bn rt :}
    ma mn pa pn ha hn bn ba bn
    s\" {s} {s} HTTP/1.1\r\nHost: test\r\n{s}Content-Length: {}\r\n\r\n{s}" format drop {: t :}
    false done !  t rt driver send ht-run  wait-answer  t dispose ;
: test-get ( path n router -- )  {: pa pn rt :}  s" GET" pa pn s" " s" " rt test-request ;
: test-post-form ( path n form n router -- )   \ an HTML form's POST: its fields "a=1&b=2"
    {: pa pn fa fn rt :}  s" POST" pa pn s\" Content-Type: application/x-www-form-urlencoded\r\n" fa fn rt test-request ;

: tested-answer ( -- a n )  answered @ ?dup if  string  else  s" "  then ;   \ all of it, as it was written
: tested-status ( -- n )  tested-answer 9 3 s-slice string>number drop ;
\ a header of the answer by its name, any case (the first said)
: tested-header ( name n -- a n true | false )
    {: na nn :}  answer-head-lines >seq " \r\n" split {: lines :}
    lines [: {: l :}  l " :" split1 {: k v :}  v 0<>  k string na nn s=ci and ;] find 0= if  false exit  then
    " :" split1 nip trim-slice string true ;
\ its body (as it came: a streamed answer's in its chunks' frames)
: tested-body ( -- a n )  tested-answer {: a n :}  head-end {: e :}  e 0< if  s" "  exit  then  a n e 4 + n e - 4 - s-slice ;
