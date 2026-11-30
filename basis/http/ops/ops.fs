\ ops.fs - what operating a server wants of it: health and readiness for a load balancer or an orchestrator, numbers
\ to watch, and a JSON line for each request with an id that follows it (X-Request-Id).
\
\   site ops-routes                \ GET /health, /ready, /metrics
\   site request-log               \ request ids, and a JSON line to stdout for each request
\   [: db-reachable? ;] ready-check   \ /ready answers 503 while one says false (and while draining)
\
\ The numbers are this node's (each node has its own: a request is answered by the node that took it).
IN: http.ops
USING: actors http json calendar system crypto.tokens ;

<PRIVATE
variable requests      \ answered since the start
variable failures      \ ... with a 5xx
variable request-us    \ the time they took, together (microseconds)
variable slowest-us
time-now constant started
list constant ready-checks   \ xts ( -- ok? )
list constant extra-metrics  \ name and xt ( -- n ) pairs
s" request-started" >string drop constant started-key
s" request-id" >string drop constant id-key
variable iso-at   create iso-text 32 allot   variable iso-n
4 random-hex drop permanent constant id-prefix   \ (this process's: each node of as-nodes loads it again)
variable ids                                     \ (a node's ids made so far)

: all-ready? ( -- flag )  http-draining 0=  ready-checks [: execute ;] all? and ;
: health ( req -- )  {: r :}  s\" {\"status\":\"ok\"}" 200 r respond-json ;
: ready ( req -- )
    {: r :}  all-ready? if  s\" {\"status\":\"ready\"}" 200  else  s\" {\"status\":\"not ready\"}" 503  then  r respond-json ;
: latency-avg-ms ( -- n )  requests @ if  request-us @ requests @ / 1000 /  else  0  then ;
\ each number /metrics says: xt ( n name n counter? -- ) - a counter only grows; the rest are gauges
: each-number ( xt -- )
    {: xt :}
    time-now started - s" uptime_s" false xt execute
    actors-alive s" actors" false xt execute  objects s" objects" false xt execute
    requests @ s" requests" true xt execute  failures @ s" errors_5xx" true xt execute
    latency-avg-ms s" latency_ms_avg" false xt execute  slowest-us @ 1000 / s" latency_ms_max" false xt execute
    extra-metrics length 0 ?do  i 1+ extra-metrics nth execute  i extra-metrics nth string false xt execute  2 +loop ;
: metrics-json ( -- s len )
    <map> {: m :}  node s" node" m s-at!  [: drop m s-at! ;] each-number  m >json ;

\ ---- Prometheus's text format (what a scraper asks for: text/plain, or OpenMetrics') ----
: name-char? ( c -- flag )
    {: c :}  c [char] a [char] z 1+ within  c [char] A [char] Z 1+ within or  c [char] 0 [char] 9 1+ within or
    c [char] _ = or ;
: %name ( a n -- )  >seq [: dup name-char? 0= if  drop [char] _  then ;] map % ;   \ (a program's name made one)
: %number-line ( n name n counter? -- )   \ # TYPE clankforth_x gauge, then clankforth_x{node="0"} n
    {: v a n counter? :}
    s" # TYPE clankforth_" %s  a n %name  counter? if  s" _total counter"  else  s"  gauge"  then  %s  10 %c
    s" clankforth_" %s  a n %name  counter? if  s" _total" %s  then
    s\" {node=\"" %s  node %n  s\" \"} " %s  v %n  10 %c ;
: metrics-text ( -- s len )  [: ['] %number-line each-number ;] build string ;
: wants-text? ( req -- flag )   \ (curl's and a browser's */* get JSON, as before)
    {: r :}  s" accept" r req-header 0= if  false exit  then  {: a n :}
    a n s" text/plain" s-find 0>=  a n s" openmetrics" s-find 0>= or ;
: metrics ( req -- )
    {: r :}  r wants-text? if
        s" text/plain; version=0.0.4; charset=utf-8" r content-type!  metrics-text 200 r respond
    else  metrics-json 200 r respond-json  then ;

: other-char? ( c -- flag )   \ a byte no request id holds
    {: c :}  c [char] a [char] z 1+ within  c [char] A [char] Z 1+ within or  c [char] 0 [char] 9 1+ within or
    c [char] - = or  c [char] _ = or  c [char] . = or  0= ;
' other-char? byte-class not-id
: id-ok? ( a n -- flag )   \ a client's request id taken as it is: 1 to 64 of letters, digits, - _ . (else one made)
    {: a n :}  n 1 65 within  if  a n not-id s-marked n =  else  false  then ;
\ a new request id: the process's random prefix, the node, a count - unique, not a secret (a random one per request
\ was a fifth of a small request's time)
: new-id ( -- s )  1 ids +!  ids @ {: n :}  [: id-prefix % node %n [char] - %c n %n ;] build ;
: start-request ( req x -- true )   \ (a before: its time, its id - taken from the client's X-Request-Id, else made)
    drop {: r :}
    us-now started-key string r req-attr!
    s" x-request-id" r req-header if  2dup id-ok? if  >string drop  else  2drop  new-id  then
    else  new-id  then {: id :}
    id id-key string r req-attr!
    id string s" X-Request-Id" r header!
    true ;
: took-us ( req -- us )   \ how long it took (start-request's time), or 0
    {: r :}  started-key string r req-attr if  us-now swap -  else  0  then ;
: counted ( req us -- )   \ (an after's: the numbers /metrics says)
    {: r us :}
    1 requests +!  us request-us +!  [: us slowest-us @ max slowest-us ! ;] atomically   \ (read and written: atomically)
    r req-status 500 >= if  1 failures +!  then ;
: count-request ( req x -- )  drop {: r :}  r  r took-us  counted ;   \ (request-ids' after)
\ this second's time as ISO text onto what is built (made once a second, as http's Date: the node's actors share it)
: %iso-now ( -- )
    [:  time-now {: t :}
        t iso-at @ <> if  t >iso-date {: s n :}  s iso-text n move  n iso-n !  s dispose  t iso-at !  then
        iso-text iso-n @ %s ;] atomically ;
: %json-text ( a n -- )  >string drop >json %s ;   \ text as a JSON string onto what is built (in its scratch)
\ the line made at once (not a map, then its JSON: half a small request's time, measured): {"time": ..., "ms": ...}
: request-line ( req us -- s len )
    {: r us :}
    [:  s\" {\"time\":\"" %s  %iso-now  s\" \",\"level\":\"info\",\"event\":\"request\"" %s
        id-key string r req-attr if  s\" ,\"request_id\":" %s  string %json-text  then
        s\" ,\"method\":" %s  r req-method %json-text  s\" ,\"path\":" %s  r req-path %json-text
        s\" ,\"status\":" %s  r req-status %n  s\" ,\"ms\":" %s  us 1000 / %n
        s\" ,\"client\":" %s  r client-address %json-text  s\" }\n" %s ;] build  dup length ;
: end-request ( req x -- )   \ (request-log's after: counted, a JSON line)
    drop {: r :}  r took-us {: us :}  r us counted
    r us request-line {: s sn :}  s sn type  s dispose ;
PRIVATE>

\ GET /health (alive: 200), /ready (200 - or 503 while draining or a ready-check says false), /metrics (this node's
\ numbers as JSON: requests, 5xx, latency, actors, objects, uptime, and those metric added - in Prometheus's text
\ format to a scraper, whose Accept says text/plain or OpenMetrics)
: ops-routes ( router -- )
    {: rt :}  s" /health" ['] health rt on-get  s" /ready" ['] ready rt on-get  s" /metrics" ['] metrics rt on-get ;
\ each request given an id (its X-Request-Id, else a new one - said back in X-Request-Id) and timed; a JSON line to
\ stdout once it is answered: {"time", "level": "info", "event": "request", "request_id", "method", "path",
\ "status", "ms", "client"}. The first before added: it times the rest.
: request-log ( router -- )  {: rt :}  ['] start-request 0 rt before-each-with  ['] end-request 0 rt after-each-with ;
\ request-log without the line: each request its id (X-Request-Id), timed and counted for /metrics - for a server
\ whose proxy logs its requests already
: request-ids ( router -- )  {: rt :}  ['] start-request 0 rt before-each-with  ['] count-request 0 rt after-each-with ;
\ /ready answers 503 while xt ( -- ok? ) says false (the database not there ...); added from the program's top
: ready-check ( xt -- )  in-handler ready-checks push ;   \ (run in a request's handler: checked as one)
\ a number /metrics says: xt ( -- n ), under that name (a pool's connections ...)
: metric ( xt name n -- )  {: xt a n :}  a n >string drop extra-metrics push  xt in-handler extra-metrics push ;
\ the id of the request being answered (request-log's), or ""
: request-id ( req -- a n )  {: r :}  id-key string r req-attr if  string  else  s" "  then ;
