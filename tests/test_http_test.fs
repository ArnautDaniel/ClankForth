\ http.test (basis/http/test): a router's requests answered without a socket - the route, the hooks, the handler, a
\ form, a redirect, a 404 and a 405, a handler that awaits another actor, a streamed answer - and nothing kept
IN: test-http-test
USING: tester actors net http http.cookies http.test ;

<router> constant site
: hello ( req -- )  {: r :}  s" hello" 200 r respond ;
: user ( req -- )  {: r :}  s" id" r req-param drop  s" user {s}" format  200 r respond ;
: named ( req -- )  {: r :}  s" name" r form-param drop  s" hi {s}" format  201 r respond ;
: moved ( req -- )  {: r :}  s" /hello" 303 r redirect ;
: secret ( req -- )  {: r :}  s" in" 200 r respond ;
: refuse-admin ( req -- continue? )  {: r :}  s" Allowed-By" s" X-Hook" r header!  s" no" 401 r respond  false ;
: streamed ( req -- )  {: r :}  200 r respond-start  s" one " r respond-chunk  s" two" r respond-chunk  r respond-end ;

message what-time ( -- )   message the-time ( n -- )
behaviour clock  on what-time ( -- )  42 sender send the-time ;  end-behaviour
clock -1 s" clock" spawn constant clocks
: ask-clock ( req -- )  {: r :}  clocks send what-time  await the-time  s" time {}" format  200 r respond ;

s" /hello" ' hello site on-get
s" /users/:id" ' user site on-get
s" /name" ' named site on-post
s" /moved" ' moved site on-get
s" /admin/x" ' secret site on-get
s" /admin" ' refuse-admin site before-under
s" /stream" ' streamed site on-get
s" /clock" ' ask-clock site on-get
: set-sid ( req -- )  {: r :}  s" abc" s" sid" s" Path=/" r set-cookie!  s" set" 200 r respond ;
: drop-sid ( req -- )  {: r :}  s" sid" s" /" r expire-cookie!  s" gone" 200 r respond ;
: echo-sid ( req -- )  {: r :}  s" sid" r req-cookie 0= if  s" none"  then  200 r respond ;
: echo-host ( req -- )  {: r :}  s" host" r req-header drop  200 r respond ;
: echo-addr ( req -- )  {: r :}  r client-address  200 r respond ;
s" /set" ' set-sid site on-get   s" /drop" ' drop-sid site on-get   s" /sid" ' echo-sid site on-get
s" /host" ' echo-host site on-get   s" /addr" ' echo-addr site on-get
\ a request with no :name and nothing kept: asked for both all the same (its params and attrs made when first said)
: ask-unset ( req -- )
    {: r :}  s" id" r req-param  s" who" r req-attr  or if  s" had"  else  s" none"  then
    7 s" n" r req-attr!  s" n" r req-attr drop  7 = if  s" {s} kept"  else  s" {s} lost"  then format  200 r respond ;
s" /unset" ' ask-unset site on-get

: header? ( name n -- flag )  tested-header dup if  nip nip  then ;

testing a GET: its status, body and a header
T{ s" /hello" site test-get  tested-status  tested-body s" hello" s= -> 200 true }T
T{ s" content-type" tested-header  -rot s" text/plain; charset=utf-8" s= -> true true }T
T{ s" X-Nothing" tested-header -> false }T
testing a route's :name; a form posted
T{ s" /users/42" site test-get  tested-body s" user 42" s= -> true }T
T{ s" /unset" site test-get  tested-body s" none kept" s= -> true }T
T{ s" /name" s" name=ann" site test-post-form  tested-status  tested-body s" hi ann" s= -> 201 true }T
testing a redirect; no route (404); the path's routes of another method (405, Allow)
T{ s" /moved" site test-get  tested-status  s" Location" tested-header drop s" /hello" s= -> 303 true }T
T{ s" /nowhere" site test-get  tested-status -> 404 }T
T{ s" DELETE" s" /hello" s" " s" " site test-request  tested-status  s" Allow" tested-header drop s" GET" s= -> 405 true }T
testing a hook before the handler: it answers, no handler runs
T{ s" /admin/x" site test-get  tested-status  tested-body s" no" s=  s" X-Hook" header? -> 401 true true }T
testing a handler that awaits another actor's answer; a streamed answer (its chunks as they were written)
T{ s" /clock" site test-get  tested-body s" time 42" s= -> true }T
T{ s" /stream" site test-get  tested-status  tested-body s" one " s-find 0>=  s" Transfer-Encoding" header? -> 200 true true }T
testing a request that can't be read: answered as a connection would (400)
T{ s" GET" s" no-slash" s" " s" " site test-request  tested-status -> 400 }T

testing req-page: the ?page= asked for - 1 for none, for what isn't a number, for 0 or less
: show-page ( req -- )  {: r :}  r req-page s" page {}" format 200 r respond ;
s" /paged" ' show-page site on-get
T{ s" /paged?page=3" site test-get  tested-body s" page 3" s= -> true }T
T{ s" /paged" site test-get  tested-body s" page 1" s=  s" /paged?page=x" site test-get  tested-body s" page 1" s= -> true true }T
T{ s" /paged?page=-4" site test-get  tested-body s" page 1" s= -> true }T

testing cookies: kept from an answer's Set-Cookie and sent with the next, as a browser does; one expired, gone
T{ s" /sid" site test-get  tested-body s" none" s= -> true }T
T{ s" /set" site test-get  s" sid" test-cookie  -rot s" abc" s= -> true true }T
T{ s" /sid" site test-get  tested-body s" abc" s= -> true }T
T{ s" /sid" s" GET" 2swap s\" Cookie: sid=mine\r\n" s" " site test-request  tested-body s" mine" s= -> true }T   \ (the caller's own)
T{ s" /drop" site test-get  s" sid" test-cookie -> false }T
T{ s" /set" site test-get  test-cookies-clear  s" /sid" site test-get  tested-body s" none" s= -> true }T
testing the Host: test's, or the caller's; the client's address: 127.0.0.1, or test-client's
T{ s" /host" site test-get  tested-body s" test" s= -> true }T
T{ s" GET" s" /host" s\" Host: localhost:8080\r\n" s" " site test-request  tested-body s" localhost:8080" s= -> true }T
T{ s" /addr" site test-get  tested-body s" 127.0.0.1" s= -> true }T
T{ s" 203.0.113.9" test-client  s" /addr" site test-get  tested-body s" 203.0.113.9" s=  s" 127.0.0.1" test-client -> true }T

testing routes passed over by their first segment and their number: the root, a * that takes none, a :name first
<router> constant paths
: say-root ( req -- )  {: r :}  s" root" 200 r respond ;
: say-star ( req -- )  {: r :}  s" *" r req-param drop  s" star [{s}]" format  200 r respond ;
: say-name ( req -- )  {: r :}  s" who" r req-param drop  s" name {s}" format  200 r respond ;
s" /files/*" ' say-star paths on-get   s" /:who/x" ' say-name paths on-get   s" /" ' say-root paths on-get
s" /files/a/b" ' say-root paths on-post
T{ s" /" paths test-get  tested-body s" root" s= -> true }T
T{ s" /files" paths test-get  tested-body s" star []" s= -> true }T
T{ s" /files/a/b" paths test-get  tested-body s" star [a/b]" s= -> true }T
T{ s" /ann/x" paths test-get  tested-body s" name ann" s= -> true }T
T{ s" /files/x" paths test-get  tested-body s" star [x]" s= -> true }T   \ (the first that fits: /files/*)
T{ s" /ann/y" paths test-get  tested-status  s" /ann" paths test-get  tested-status -> 404 404 }T
T{ s" DELETE" s" /files/a/b" s" " s" " paths test-request  tested-status  s" Allow" tested-header drop s" GET, POST" s= -> 405 true }T

testing nothing kept but the last answer
objects constant warmed   \ (the first requests' lasting things made: the date's text, the driver's answer ...)
T{ s" /hello" site test-get  s" /users/7" site test-get  s" /clock" site test-get  s" /stream" site test-get
   objects warmed - -> 0 }T

test-summary
