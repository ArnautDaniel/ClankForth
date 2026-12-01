\ live.fs - live views (Nitrogen's, LiveView's): each open page an actor. Its state lives on the server; the browser
\ sends it events over a WebSocket (live.js, a page of script of ours); after each, the page renders again and sends
\ the regions of it that changed. Anything the page actor hears - a database's change, a message - is handled so too.
\
\   live-view queue-view
\       mount: queue-mount          \ ( params -- ) what it shows, loaded into state; what it watches, watched
\       render: queue-render        \ ( -- ) its HTML, from state (html's words, templates)
\       event: claim do-claim       \ <button live-click="claim" live-value="t7"> -> do-claim ( value -- )
\       changed: queue-changed      \ ( c id rev json -- ) a collection it watches changed (jsondb's db-watch)
\   end-live-view
\   s" /queue" queue-view site live-route
\
\ docs/live.md.
IN: http.live
USING: actors net http http.websocket html json jsondb crypto crypto.tokens accessors system urls.encoding checksums.crc32 ;

60000 value live-join-ms   \ a page whose script hasn't joined it in this long goes (a bot's, a page with no script)
10000 value live-waiting-max   \ pages opened since a page was, more than this: it goes if nothing has joined it yet
16 value live-waiting-per-client   \ pages one client opened since a page of its was, more than this: it goes, unjoined
\ what a client is known by, for live-waiting-per-client: its address - a program whose pages need signing in says
\ the user's (docs/live.md: `session-user`, the address for none): an address is a whole office behind its proxy
defer live-client ( req -- s len )   ' client-address is live-client
4000 value live-check-ms   \ a socket's upgrade asking its page (on any node) whether it is one: so long for an answer
10000 value live-mount-ms  \ a page that hasn't rendered in this long: its request answered 500

\ ---- views ----
\ a view: its name, its words (mount ( params -- ), render ( -- ), info ( x -- ), layout ( content-xt -- ); 0 for
\ those not given), its events (a list of live-event), its changed: words (a list of xts ( c id rev json -- ));
\ strict: every event must say who may send it (needs-all); load ( -- ): what each render shows, read before it
TUPLE: view-record  name mount render changed info layout events request timer guard strict load params ;
\ an event: its name, its word, the kind of value it takes (any, text, number, a form's map), its needs: ( -- ok? )
TUPLE: live-event  name xt kind needs ;
0 constant any-value   1 constant text-value   2 constant number-value   3 constant form-value

<PRIVATE
variable defining   \ the view being declared
: ?defining ( -- view )  defining @ ?dup 0= abort" live: only between live-view and end-live-view" ;
: word-named ( "name" -- xt )
    parse-name {: a n :}  a n find-word ?dup 0= if  true a n s" live: no word {s} (define it before the view)" format (abort")  then
    in-handler ;   \ (a page's handlers run it)
PRIVATE>

\ a view declared: its words named on the lines up to end-live-view; the constant `name` it is
: live-view ( "name" -- )
    parse-name {: a n :}
    a n >string drop 0 0 list 0 0 list 0 0 0 false 0 0 <view-record> rescue-all {: v :}
    v a n s" constant {s}" format evaluate
    v defining ! ;
: mount: ( "word" -- )  ?defining word-named >>mount drop ;        \ ( params -- ): the page opened
\ ( -- ): run before every render the page makes - its first, and each after an event, changed:, info:, a timer,
\ live-redraw - and it may wait (a query): what it puts in the state (state!, a field's name!) is let go once the
\ render is done. A page keeps its own then - ids, the tab, a form's draft - and reads what it shows each time.
: load: ( "word" -- )  ?defining word-named >>load drop ;
\ ( params -- ): the page's URL changed and the page stayed - a live-patch link followed, the back button, live-patch
\ in a handler: params as its mount's (the route's :names, what request: put) with the new "query"; then it renders.
\ A view without it is loaded anew at the new URL.
: params: ( "word" -- )  ?defining word-named >>params drop ;
: render: ( "word" -- )  ?defining word-named >>render drop ;      \ ( -- ): its HTML, from state
: changed: ( "word" -- )   \ ( c id rev json -- ): a watched collection changed (several: each, in turn)
    ?defining {: v :}  word-named v changed>> push ;
: info: ( "word" -- )  ?defining word-named >>info drop ;          \ ( x -- ): live-info from another actor
: layout: ( "word" -- )  ?defining word-named >>layout drop ;      \ ( content-xt -- ): the document round it
\ ( req params -- continue? ): the GET's, before the page is made - what it needs of its request put in its params
\ (the user its session has), or the request answered itself (a redirect to sign in): false, and no page
: request: ( "word" -- )  ?defining word-named >>request drop ;
: timer: ( "word" -- )  ?defining word-named >>timer drop ;
\ ( name n -- ok? ): every event asked of first - its name - a false one refused, not run (an event is an endpoint: a
\ role checked here as a route's is - the user's roles in the page's state, put there by its mount)
: guard: ( "word" -- )  ?defining word-named >>guard drop ;        \ ( timer -- ): a timer the page started (net's after)
: add-event ( kind "name" "word" -- )
    ?defining {: k v :}  parse-name >string drop  word-named  k 0 <live-event> rescue-all  v events>> push ;
\ an event of that name (live-click="name" ...) to the word ( value -- ): its value as it came (a string, a map, null)
: event: ( "name" "word" -- )  any-value add-event ;
\ ... of a kind, the word given it so - any other refused (said, not run): `event$:` text ( a n -- ), `event#:` a whole
\ number ( n -- ) (a number, or text of one: a live-value's), `event-form:` a form's fields ( m -- )
: event$: ( "name" "word" -- )  text-value add-event ;
: event#: ( "name" "word" -- )  number-value add-event ;
: event-form: ( "name" "word" -- )  form-value add-event ;
\ the event declared last is refused unless word ( -- ok? ) says true (a role the page's state holds, from its mount)
: needs: ( "word" -- )
    ?defining events>> {: l :}  l length 0= abort" live: needs: after an event"
    word-named  l length 1- l nth  swap >>needs drop ;
\ every event of the view must say who may send it (needs:) - one that doesn't is an error as the view is declared,
\ not an endpoint open to everyone till someone remembers (`needs: anyone` for one that is)
: needs-all ( -- )  ?defining true >>strict drop ;
: anyone ( -- ok? )  true ;
\ a part of views, declared as a view is - its events, changed: words, info:, timer: - for views to take (uses:)
: live-parts ( "name" -- )  live-view ;
: end-live-parts ( -- )  ?defining drop  0 defining ! ;
\ what the parts declared taken into this view: their events and changed: words added to its own; their info:,
\ timer: and guard: words where it has none of its own
: uses: ( "parts" -- )
    ?defining {: v :}  word-named execute {: p :}
    p events>> [: v events>> push ;] each
    p changed>> [: v changed>> push ;] each
    v info>> 0= if  p info>> v swap >>info drop  then
    v timer>> 0= if  p timer>> v swap >>timer drop  then
    v guard>> 0= if  p guard>> v swap >>guard drop  then ;
: end-live-view ( -- )
    ?defining {: v :}
    v render>> 0= abort" live: a view needs render:"
    v strict>> if  v events>> [: {: e :}  e needs>> 0= if
        true  e name>> string  s" live: event {s} has no needs: (the view says needs-all)" format (abort")  then ;] each
    then
    0 defining ! ;

\ ---- the page actor ----
message live-start ( params view path -- )   \ to a new page: mount, render; live-html to the sender
message live-html ( s status -- )       \ its first render: the whole page, 200 (or what live-refuse said, and why)
message live-check ( secret asker -- )  \ to an actor a socket names as its page: is this your secret?
message live-checked ( ok -- )          \ ... its answer (only a live page gives one)
quiet-message live-check   quiet-message live-checked
message live-unjoined ( -- )            \ to a page: live-waiting-max more have been opened since - go, if not joined
quiet-message live-unjoined
message live-info ( x -- )              \ to a page, from anyone: its view's info: word, then it renders again
message live-redraw ( -- )              \ broadcast to every page of the node: render again, the whole body sent (http.dev's)
message live-test-event ( name value asker -- )   \ (http.live.test's) an event run as the browser's would be ...
message live-test-look ( asker -- )               \ ... or none: the page as it is now
message live-test-seen ( json -- )                \ ... its answer: {"html", "regions": {id: html}, "state", "redirect"}

state: live-state
    cell field lp-view
    cell field lp-state      \ what it shows (a map: state, state!)
    cell field lp-sent       \ each region's HTML as last sent, as a number of it (id -> s-hash: a page holds no copy)
    cell field lp-frame      \ ... and the page round its regions' contents (all of it, a page with none): its number
                             \ (never 0: none sent yet)
    cell field lp-ws         \ its socket, joined; 0 till then
    cell field lp-secret     \ what its script joins with (a string)
    cell field lp-timer      \ the wait for its script to join
    cell field lp-changed    \ (a render's) the regions that changed, as JSON (bytes); 0: none to send
    cell field lp-regions    \ (a render's) how many regions it had
    cell field lp-redirect   \ where the browser is to go (a string), 0 none
    cell field lp-timers     \ the timers after-do started: a map, timer -> its xt
    cell field lp-refused    \ (its mount's) the status live-refuse answers with, 0 none ...
    cell field lp-refusal    \ ... and why (a string)
    cell field lp-params     \ its mount's params (a copy): a patch's are these with the new query
    cell field lp-path       \ the path it was opened at (a string): a patch elsewhere is a new page
    cell field lp-patch      \ (a render's) the URL the browser is to show - live-patch's - 0 none
    cell field lp-stream     \ the streams' changes not yet sent (a list of stream-op), 0 none
    cell field lp-pushed     \ live-push-event's not yet sent: JSON, `["name",value]` each, comma between (bytes), 0 none
end-state

\ the running actor is a live page (a word a view's code and the code under it share - a log line's, a helper's - may
\ ask: any other actor, or none, false - not an error; its state type looked at before a page's field is read)
: in-live-page? ( -- flag )
    self 0< if  false exit  then  self actor-type live-state <> if  false exit  then  lp-view @ 0<> ;
<PRIVATE
: page? ( -- flag )  in-live-page? ;
: ?page ( -- )  page? 0= abort" live: only in a live view's words (its page actor's)" ;
PRIVATE>

\ ---- what a view's words use ----
\ what the page shows: a map (json-string@ ... read it)
: state ( -- m )  ?page lp-state @ ;
\ a value kept in the page's state (a number, or an object json reads and writes - kept by the page from now; the
\ one it replaces let go, all of it, so keep nothing of that)
<PRIVATE
task-variable loaded   \ (a render's load: running) the keys it set - let go after the render; 0 none running
PRIVATE>
: state! ( v key n -- )
    {: v ka kn :}  ?page
    loaded @ ?dup if  ka kn >string drop swap push  then
    ka kn lp-state @ s-at if  {: old :}  old v <>  old object? and if  old json-free  then  then
    v object? if  v rescue-actor drop  then
    v ka kn lp-state @ s-at! ;
: state-string! ( a n key n -- )  {: a n ka kn :}  a n >string drop ka kn state! ;
\ a field of the page's state, declared: `state-field: tasks` defines `tasks@ ( -- v )` (json-null till it is set)
\ and `tasks! ( v -- )` - a misspelt one is an unknown word as it compiles, not a key that is quietly another
: state-field: ( "name" -- )
    parse-name {: a n :}
    a n a n s\" : {s}@ ( -- v )  s\" {s}\" state s-at 0= if  json-null  then ;" format evaluate
    a n a n s\" : {s}! ( v -- )  s\" {s}\" state! ;" format evaluate ;
\ ... of a kind, so one not yet set reads as that kind's nothing (json-null, a state-field:'s, is true to `if`):
\ `state-int: page` - `page@ ( -- n )` 0 till set, `page! ( n -- )`; `state-text: query` - `query@ ( -- a n )` "" till
\ set, `query! ( a n -- )`; `state-flag: open` - `open@ ( -- flag )` false till set, `open! ( flag -- )`
: state-int: ( "name" -- )
    parse-name {: a n :}
    a n a n s\" : {s}@ ( -- n )  s\" {s}\" state json-int@ 0= if  0  then ;" format evaluate
    a n a n s\" : {s}! ( n -- )  s\" {s}\" state! ;" format evaluate ;
: state-text: ( "name" -- )
    parse-name {: a n :}
    a n a n s\" : {s}@ ( -- a n )  s\" {s}\" state json-string@ 0= if  s\" \"  then ;" format evaluate
    a n a n s\" : {s}! ( a n -- )  s\" {s}\" state-string! ;" format evaluate ;
\ ... a row or a list: `state-map: row` - `row@ ( -- m | 0 )` the map, 0 till set (or set to what isn't one);
\ `state-list: items` - `items@ ( -- l )` the list, an empty one till set. Each `name! ( v -- )` keeps a copy of what
\ it is given (json-copy): a message's, a query's, the handler's own - no copy needed before, nothing of it kept after
<PRIVATE
: kept-with ( xt key n empty-xt kind-xt -- )   \ xt given the state's own map or list (made, an empty one, if none)
    {: xt ka kn new kind? | v :}
    ka kn lp-state @ s-at if  dup kind? execute 0= if  drop 0  then  else  0  then  to v
    v 0= if  new execute ka kn state!  ka kn lp-state @ s-at drop to v  then
    v xt execute  v rescue-actor drop ;   \ (what xt put in it kept with it)
PRIVATE>
\ xt ( m -- ) given the page's own map under that key - changed in place, not copied out and in again
: map-with ( xt key n -- )  {: xt ka kn :}  ?page  xt ka kn ['] <map> ['] map? kept-with ;
: list-with ( xt key n -- )  {: xt ka kn :}  ?page  xt ka kn ['] list ['] list? kept-with ;
: state-map: ( "name" -- )
    parse-name {: a n :}
    a n a n s\" : {s}@ ( -- m )  s\" {s}\" state s-at if  dup map? 0= if  drop 0  then  else  0  then ;" format evaluate
    a n a n s\" : {s}! ( v -- )  dup if  json-copy  else  drop json-null  then  s\" {s}\" state! ;" format evaluate
    a n a n s\" : {s}-with ( xt -- )  s\" {s}\" map-with ;" format evaluate ;
: state-list: ( "name" -- )
    parse-name {: a n :}
    a n a n s\" : {s}@ ( -- l )  s\" {s}\" state s-at if  dup list? 0= if  drop list  then  else  list  then ;" format evaluate
    a n a n s\" : {s}! ( v -- )  dup if  json-copy  else  drop json-null  then  s\" {s}\" state! ;" format evaluate
    a n a n s\" : {s}-with ( xt -- )  s\" {s}\" list-with ;" format evaluate ;
: state-flag: ( "name" -- )
    parse-name {: a n :}
    a n a n s\" : {s}@ ( -- flag )  s\" {s}\" state json-bool@ 0= if  false  then ;" format evaluate
    a n a n s\" : {s}! ( flag -- )  json-bool s\" {s}\" state! ;" format evaluate ;
: query-map ( a n -- m )   \ a query's names and values, decoded (a name with no value left out)
    {: a n | q :}  <map> to q
    n if
        " =" {: eq :}
        a n >seq " &" split [: eq split1 {: name value :}
            value 0<>  name empty? 0= and if
                value string url-decode {: va vn :}
                name string url-decode {: ka kn :}
                va vn >string drop  ka kn q s-at!
            then ;] each
    then
    q ;
\ the browser sent elsewhere after this event (a new page)
: plain-url? ( a n -- flag )   \ no space, tab, CR, LF or other control byte (a browser drops some: /<tab>/host)
    33 s-under 0< ;
: live-redirect ( url n -- )   \ (a path of the site, or an http(s) URL - not javascript:, not /\host ...)
    {: a n :}  ?page
    a n s" /" s-starts?  a n s" //" s-starts?  a n s" /\" s-starts? or  0= and
    a n s" https://" s-starts? or  a n s" http://" s-starts? or  a n plain-url? and
    0= abort" live-redirect: a path of the site (/...) or an http(s) URL"
    a n >string drop rescue-actor lp-redirect ! ;
<PRIVATE
: path-and-query ( url n -- pa pn qa qn )   \ (a path's, or "?..." alone the page's own; a #part left out)
    {: a n :}  a n s" #" s-find dup 0< if  drop n  then {: end :}
    a end s" ?" s-find {: q :}
    q 0< if  a end  0 0  exit  then
    a q  a end q 1+ end q - 1- s-slice ;
\ the page's params with this query, to its view's params: word - false for a view with none (a new page, then)
: patched ( url n -- ok? )
    {: a n | p :}  lp-view @ params>> ?dup 0= if  false exit  then  {: word :}
    a n path-and-query query-map {: q :}  2drop
    lp-params @ json-copy to p  q s" query" p s-at!
    p word execute  true ;
: same-path? ( url n -- flag )   \ (the page's path, or none - "?tab=2")
    path-and-query 2drop {: pa pn :}  pn 0=  pa pn lp-path @ string s= or ;
PRIVATE>
\ the URL the browser shows changed, the page kept: its view's params: given the new query, then it renders - a tab, a
\ page of a list, a filter that the back button and a link can say. Another path (or a view with no params:) is a
\ new page: live-redirect's.
: live-patch ( url n -- )
    {: a n :}  ?page
    a n s" ?" s-starts?  a n s" /" s-starts? or  a n s" //" s-starts? 0= and  a n plain-url? and
    0= abort" live-patch: a path of the site (/...) or a query (?...)"
    a n same-path? if  a n patched if  a n >string drop rescue-actor lp-patch !  exit  then  then
    a n s" ?" s-starts? if  lp-path @ string a n s+  else  a n  then  live-redirect ;
\ the page's request answered status (a 403, a 404) with that text, no page: from its mount (a row not the user's) -
\ the page actor goes, so no guard, changed: or timer: needs to ask whether it was refused
: live-refuse ( status msg n -- )
    {: st a n :}  ?page  st lp-refused !  a n >string drop rescue-actor lp-refusal ! ;
\ xt ( -- ) run by the page in ms, then it renders again: a timer that knows its word (a toast's, a check's), not one
\ timer: word telling them apart. cancel-timer the timer it gives to stop it.
: after-do ( xt ms -- timer )
    {: xt ms :}  ?page  ms after {: t :}  xt t lp-timers @ at!  t ;

\ a message to a page (from any actor): its view's info: word given x, then it renders again
: live-tell ( x page -- )  send live-info ;

\ a part of the page sent alone when it changes: an element <div id="id"> holding what xt writes. What is round the
\ regions' contents - the rest of the page, and which regions it has - is the page's frame: that changed, the whole
\ body is sent (so a region written only sometimes, or text outside every region, shows as it is rendered: a region
\ is what makes an update small, never what makes it right). Regions don't nest.
task-variable body-build   \ (a render's) the string its body is built in; 0 no render
task-variable holes        \ ... where in it each region's contents are: a list, from and how long, in turn
task-variable capture   \ (a test's render: each region's HTML as JSON, "id": "html", added to these bytes - 0 none)
: keep-region ( inner id n b -- )   \ (the bytes copied in: a region's HTML is its render's, gone after it)
    {: s ia in b :}  b b-length if  s" ,"  else  s" {"  then  b b-append
    ia in >string drop >json b b-append  s" :" b b-append  s >json b b-append ;
\ ---- streams: a list whose items the page doesn't keep (a feed, a log, a long table) ----
\ An item is one element, its id its own (`<li id="msg-7">`): inserted it is put at the end (or the top), or where
\ one of that id is (its new drawing); deleted by its id. Each change goes to the browser with the page's next
\ answer - before its socket joins (a mount's), drawn in the page's HTML instead - and the page keeps none of them:
\ the browser keeps the list, across every drawing of the region round it.
TUPLE: stream-op  kind container text top ;   \ (kind: 0 insert - text the item's HTML; 1 delete - text its id; 2 reset)
<PRIVATE
: stream-op! ( kind container n text top -- )
    {: k ca cn t top :}  lp-stream @ 0= if  list rescue-actor lp-stream !  then
    k  ca cn >string drop  t  top  <stream-op> rescue-actor  lp-stream @ push ;
: inserts-for ( a n -- l )   \ (the queue's inserts into that container, taken off it: drawn in the page's HTML)
    {: ca cn | taken kept :}  list to taken  list to kept
    lp-stream @ ?dup if
        [: {: op :}  op kind>> 0=  op container>> string ca cn s= and if  op taken push  else  op kept push  then ;] each
        kept rescue-actor  lp-stream @ list-free  lp-stream !
    then  taken ;
PRIVATE>
\ in a render: the container - its id - of a stream (a <ul>, a <tbody>: tag n, the element it is)
: stream-region ( id n tag n -- )
    {: ia in ta tn :}  ?page
    s" <" raw  ta tn raw  s\"  id=\"" raw  ia in %escaped  s\" \" live-stream>" raw
    build-at {: built from :}
    lp-ws @ 0= if   \ (not joined yet: what was inserted drawn here - at the top, before the rest)
        ia in inserts-for {: l :}
        l [: {: op :}  op top>> if  op text>> string raw  then ;] each
        l [: {: op :}  op top>> 0= if  op text>> string raw  then ;] each
    then
    built body-build @ = if   \ (its items no part of the frame, as a region's contents aren't - drawn or not, the
        build-at nip {: till :}  from holes @ push  till from - holes @ push   \  frame is the same before the join and after)
    then
    s" </" raw  ta tn raw  s" >" raw ;
\ in a handler: an item drawn by xt ( -- ) - one element, with its id - put at the stream's end (top: its start), or in
\ place of the one of that id
: stream-insert ( xt container n -- )  {: xt ca cn :}  ?page  0 ca cn xt html false stream-op! ;
: stream-insert-top ( xt container n -- )  {: xt ca cn :}  ?page  0 ca cn xt html true stream-op! ;
: stream-delete ( item-id n -- )  {: ia in :}  ?page  1 s" " ia in >string drop false stream-op! ;
: stream-reset ( container n -- )
    {: ca cn :}  ?page  ca cn inserts-for list-free   \ (what waited to go into it: gone with it)
    2 ca cn s" " >string drop false stream-op! ;
<PRIVATE
: %stream-ops ( -- )   \ (the changes, as the answer's "s": [["i", container, html, top?], ["d", id], ["c", container]])
    s\" ,\"s\":[" %s
    lp-stream @ [: {: op i :}  i if  s" ," %s  then
        op kind>> case
            0 of  s\" [\"i\"," %s  op container>> >json %s  s" ," %s  op text>> >json %s  op top>> if  s" ,1]"  else  s" ,0]"  then %s  endof
            1 of  s\" [\"d\"," %s  op text>> >json %s  s" ]" %s  endof
            s\" [\"c\"," %s  op container>> >json %s  s" ]" %s
        endcase ;] each-index
    s" ]" %s ;
PRIVATE>
\ a value to the browser's hooks (live-hook=: a script of the program's) that said `this.handleEvent(name, fn)` -
\ fn given it: a chart's new points, a map's marker - with the page's next answer
: live-push-event ( v name n -- )
    {: v na nn :}  ?page
    lp-pushed @ 0= if  <bytes> rescue-actor lp-pushed !  then  lp-pushed @ {: b :}
    b b-length if  s" ," b b-append  then
    s" [" b b-append  na nn >string drop >json b b-append  s" ," b b-append  v >json b b-append  s" ]" b b-append ;
: region ( id n xt -- )
    {: ia in xt | inner digest :}  ?page
    1 lp-regions +!
    xt html to inner
    capture @ ?dup if  inner swap ia in rot keep-region  then
    inner string s-hash to digest   \ (a number of it, quick: SHA-256 of every region was a tenth of a page's work)
    ia in lp-sent @ s-at if  digest =  else  false  then  0= if
        lp-changed @ ?dup if  {: b :}
            b b-length 1 > if  s" ," b b-append  then
            s" [" b b-append  ia in >string drop >json b b-append  s" ," b b-append  inner >json b b-append  s" ]" b b-append
        then
        digest  ia in lp-sent @ s-at!
    then
    s\" <div id=\"" raw  ia in %escaped  s\" \">" raw
    build-at {: built at :}  built body-build @ = if   \ (in the body itself - not a string built apart and put in after)
        at holes @ push  inner string nip holes @ push
    then
    inner string raw  s" </div>" raw ;

\ live elements' attributes: an event on a click, a form's submit, a form's change (as one types), a value with it
: live-click= ( name n -- )  s" live-click" attr= ;
: live-submit= ( name n -- )  s" live-submit" attr= ;
: live-change= ( name n -- )  s" live-change" attr= ;
: live-value= ( a n -- )  s" live-value" attr= ;
\ the browser's own on a click, no round trip - elements (a CSS selector's) shown, hidden, toggled (their `hidden`), a
\ class toggled on them: a menu, a modal, a tab the server needn't know of. Kept till the region round them is drawn
\ again (the server's drawing wins: what must last is the server's state). With live-click= too, both.
: live-show= ( selector n -- )  s" live-show" attr= ;
: live-hide= ( selector n -- )  s" live-hide" attr= ;
: live-toggle= ( selector n -- )  s" live-toggle" attr= ;
: live-toggle-class= ( class n selector n -- )
    {: ca cn sa sn :}  ca cn sa sn s" {s} {s}" format {: v vn :}  v vn s" live-toggle-class" attr=  v dispose ;
\ a field's (or its form's) wait after typing before its live-change= is sent: ms (200 if none; 0 at once)
: live-debounce= ( ms -- )  {: ms :}  ms s" {}" format {: v vn :}  v vn s" live-debounce" attr=  v dispose ;
\ a submit button's text while its form's event is answered (every submit button of the form is disabled meanwhile,
\ and what sent an event has the class live-loading - for a spinner's CSS)
: live-disable-with= ( a n -- )  s" live-disable-with" attr= ;
\ keys: pressed inside the element (a field, a list), or anywhere on the page (window) - sent as the key's name
\ ("Enter", "Escape", "a": event$:'s text); live-key= one key alone. A window's, with no key named, not while one
\ types in a field.
: live-keydown= ( name n -- )  s" live-keydown" attr= ;
: live-window-keydown= ( name n -- )  s" live-window-keydown" attr= ;
: live-key= ( key n -- )  s" live-key" attr= ;
\ a link that changes the URL and keeps the page (its view's params: told): the URL a path of this page's with a
\ query, or the query alone ("?tab=2" - give href= the same, for a click with no script and a new tab); to another
\ path, followed as any link. A ctrl- or middle-click opens it as a link too.
: live-patch= ( url n -- )  s" live-patch" attr= ;
\ an element (with an id) a script of the program's looks after: `window.LiveHooks = {Chart: {mounted() {...},
\ updated() {...}, destroyed() {...}}}` - this.el the element, this.pushEvent(name, value) an event to the page,
\ this.handleEvent(name, fn) live-push-event's values (docs/live.md)
: live-hook= ( name n -- )  s" live-hook" attr= ;
variable script-url   \ /live.js?v= and its hash: a new script (a new build's) a new URL - no browser runs an old one
: live-script ( -- )  <script  script-url @ string src=  true s" defer" flag-attr=  script> ;

<PRIVATE
: root-attrs ( -- )   \ the root's: which page, and its secret
    s" live-root" id=
    self address s" {}" format {: s n :}  s n s" data-live-page" attr=  s dispose
    lp-secret @ string s" data-live-secret" attr= ;
: default-layout ( content-xt -- )
    {: xt :}
    doctype  <html  <head
        <meta  s" utf-8" charset=
        <meta  s" viewport" name=  s" width=device-width, initial-scale=1" content=
        s" title" lp-state @ json-string@ if  <title text title>  then
        live-script
    head>  <body  xt execute  body>  html> ;
: render-body ( -- )  lp-view @ render>> execute ;
: said-again ( code -- )  drop  error-message >string drop {: e :}  true e string (abort") ;   \ (an error's text kept
\ through a catch) ... an error caught, thrown on: an abort" with its text, any other as it was
: rethrow ( code -- )  dup -1 = if  said-again  else  throw  then ;
\ xt run with what the view's load: reads in the state, and that let go after - whatever xt does, failing too
: let-loaded-go ( keys -- )
    [: string {: ka kn :}  ka kn lp-state @ s-at if  dup object? if  json-free  else  drop  then  then
       ka kn lp-state @ s-delete-at ;] each ;
: with-loaded ( xt -- )
    {: xt | keys e :}
    lp-view @ load>> ?dup 0= if  xt execute  exit  then  {: load :}
    list to keys  keys loaded !
    [: load execute ;] catch to e  0 loaded !
    e 0= if  xt catch to e  then
    keys let-loaded-go
    e if  e rethrow  then ;
: whole ( body -- s )   \ the whole page: the layout round the root round the body (rendered already)
    {: body :}  lp-view @ layout>> ?dup 0= if  ['] default-layout  then {: lay :}
    [: [: <div root-attrs  body string raw  div> ;] lay execute ;] html ;
: rendered ( -- body )   \ the view's render: its body - where its regions' contents are noted (holes)
    {: | body :}  list holes !  0 lp-regions !
    [: [: build-at drop body-build !  render-body ;] html to body ;] with-loaded  0 body-build !  body ;
\ the body with its regions' contents left out, as a number of it - where each was, a mark no HTML has (a 0 byte): a
\ region (its element round the mark) and an element written by hand with the region's id, empty, are not the same
\ frame (they were: a region gone, its place kept by such an element, changed nothing - the browser kept what it showed)
: frame ( body -- n )
    {: body | b at :}  <bytes> to b
    holes @ length 0 ?do
        i holes @ nth {: from :}  body at from b b-append-seq
        0 b b-push
        from  i 1+ holes @ nth +  to at
    2 +loop
    body at body length b b-append-seq
    b b-data s-hash 1 or  b dispose ;
: frame-changed? ( body -- flag )   \ ... another than was last sent? (kept as sent, then)
    frame {: d :}  lp-frame @ d = if  false exit  then  d lp-frame !  true ;
\ A render that failed part way sent nothing - but its regions before the failure were noted as the browser's as they
\ were rendered. What was noted is forgotten: the next render sends the whole body, as the first does.
: forget-sent ( -- )
    lp-sent @ map-clear  0 lp-frame !
    0 lp-changed !  0 body-build ! ;
: rendered-or-forgotten ( -- body )
    ['] rendered catch ?dup if  forget-sent  rethrow  then ;

\ rendered again: the regions that changed (or the whole body, a page with none) sent - and where to go, if it was told
\ what changed sent (an event's answer always: {"r":[]} when nothing did - a push's only if something did)
task-variable answering
task-variable answer-n   \ (an event's answer) the number the browser gave the event, one more (0: none - a push, a
                         \ timer's): said back with it, so the browser knows which of its events this answers
: refresh ( -- )
    {: | body b :}
    lp-ws @ 0= if  exit  then
    <bytes> to b  b lp-changed !
    rendered-or-forgotten to body
    0 lp-changed !
    body frame-changed? if   \ (the whole body: every region with it)
        b b-clear
        s" [" b b-append  s" live-root" >string drop >json b b-append  s" ," b b-append  body >json b b-append
        s" ]" b b-append
    then
    b b-length 0=  lp-redirect @ 0= and  lp-patch @ 0= and  lp-stream @ 0= and  lp-pushed @ 0= and  answering @ 0= and
    if  exit  then
    false answering !
    [:  s\" {\"r\":[" %s  b b-data %s  s" ]" %s
        answer-n @ ?dup if  s\" ,\"n\":" %s  1- %n  then
        lp-redirect @ ?dup if  s\" ,\"redirect\":" %s  >json %s  then
        lp-patch @ ?dup if  s\" ,\"patch\":" %s  >json %s  then
        lp-stream @ if  %stream-ops  then
        lp-pushed @ ?dup if  s\" ,\"j\":[" %s  b-data %s  s" ]" %s  then
        s" }" %s ;] build {: m :}
    lp-redirect @ ?dup if  dispose  0 lp-redirect !  then
    lp-patch @ ?dup if  dispose  0 lp-patch !  then
    lp-stream @ ?dup if  list-free  0 lp-stream !  then   \ (sent: the page keeps none of it)
    lp-pushed @ ?dup if  dispose  0 lp-pushed !  then
    m string lp-ws @ ws-send ;

: start ( params view -- )   \ mounted, rendered: the whole page to whoever asked
    {: p v | asker :}
    sender to asker   \ (now: after mount awaits anything, sender is whoever answered it)
    v lp-view !  <map> rescue-actor lp-state !  <map> rescue-actor lp-sent !  <map> rescue-actor lp-timers !
    random-token >string drop rescue-actor lp-secret !
    p json-copy rescue-actor lp-params !   \ (kept: a patch's params are these, the query new)
    v mount>> ?dup if  p swap execute  then
    lp-refused @ if  lp-refusal @ string >string drop  lp-refused @  asker send live-html  self kill  exit  then
    0 lp-changed !
    rendered {: body :}   \ (once: its regions, and its frame, kept as sent)
    body frame-changed? drop
    body whole {: s :}
    s string >string drop 200 asker send live-html
    live-join-ms after lp-timer !
    self subscribe live-redraw ;
\ a name a browser sent, said: its first bytes, none of them a line's end or an escape (it is whatever was sent - a
\ line of the log forged, written as it came)
64 constant said-most
: say-name ( a n -- )  said-most min type-shown ;
: refused ( name n why n -- )   \ (said, nothing run)
    {: na nn wa wn :}  ." live: event "  na nn say-name  ."  refused in "  lp-view @ name>> string type  ." : " wa wn type cr ;
: whole-number? ( v -- flag )  {: v :}  v object? 0=  v json-null <> and  v json-true <> and  v json-false <> and ;
: given ( v event -- )   \ the event's word given its value, as the kind it takes (or refused)
    {: v e :}  e kind>> {: k :}
    k any-value = if  v e xt>> execute  exit  then
    k text-value = if  v string? if  v string e xt>> execute  else  e name>> string s" not text" refused  then  exit  then
    k form-value = if  v map? if  v e xt>> execute  else  e name>> string s" not a form" refused  then  exit  then
    v whole-number? if  v e xt>> execute  exit  then
    v string? if  v string string>int? if  e xt>> execute  exit  then  then
    e name>> string s" not a whole number" refused ;
: run-event ( name n value -- )   \ an event to its word (its view's guard asked first, then its needs:)
    {: na nn v | found :}
    lp-view @ guard>> ?dup if  na nn rot execute 0= if  na nn s" its guard said no" refused  exit  then  then
    lp-view @ events>> [: {: e :}  found 0=  e name>> string na nn s= and if  e to found  then ;] each
    found 0= if  ." live: no event " na nn say-name ."  in " lp-view @ name>> string type cr  exit  then
    found needs>> ?dup if  execute 0= if  na nn s" its needs: said no" refused  exit  then  then
    v found given ;
\ (http.live.test's) the page drawn now, told to the asker as JSON: its body's HTML, each region's, its state, where
\ it was told to go - a page tested needs no socket: its wait for one stopped
: test-seen ( asker -- )
    {: asker | body regs loaded :}   \ (loaded: the state as the render saw it - what load: read too - as JSON)
    lp-timer @ ?dup if  cancel-timer  0 lp-timer !  then
    <bytes> to regs  regs capture !  0 lp-regions !
    [: [: [: render-body ;] html to body  lp-state @ >json drop to loaded ;] with-loaded ;] catch
    0 capture !  if  error-message type cr  then
    regs b-length if  s" }"  else  s" {}"  then  regs b-append
    [:  s\" {\"html\":" %s  body ?dup if  >json  else  s\" \"\""  then  %s
        s\" ,\"regions\":" %s  regs b-data %s  s\" ,\"state\":" %s  lp-state @ >json %s
        s\" ,\"loaded\":" %s  loaded ?dup if  string  else  s" {}"  then  %s
        s\" ,\"redirect\":" %s  lp-redirect @ ?dup if  >json  else  s" null"  then  %s  s" }" %s ;] build {: j :}
    lp-redirect @ ?dup if  dispose  0 lp-redirect !  then
    j asker send live-test-seen ;
: joined ( s ws -- )   \ its socket's first message: the secret (else that socket closed)
    {: s ws | v :}
    [: s string json> to v ;] catch if  ws ws-close exit  then
    s" join" v json-string@ if  lp-secret @ string same-bytes?  else  false  then  0= if  ws ws-close exit  then
    ws lp-ws !
    lp-timer @ ?dup if  cancel-timer  0 lp-timer !  then
    refresh ;   \ (what changed since its GET - a push, a timer, a database's change - sent now, not at the next event)
: browser-said ( s ws -- )   \ a message from the browser: an event, or (first) its join
    {: s ws | v :}
    lp-ws @ 0= if  s ws joined exit  then
    ws lp-ws @ <> if  ws ws-close exit  then   \ (a second socket for one page)
    [: s string json> to v ;] catch if  exit  then
    s" patch" v json-string@ if  {: pa pn :}   \ (the browser's URL changed - a live-patch link, the back button)
        s" n" v json-int@ if  1+  else  0  then  answer-n !
        pa pn plain-url?  pa pn s" /" s-starts? and  pa pn s" //" s-starts? 0= and if
            pa pn same-path? if  pa pn patched 0= if  pa pn live-redirect  then  else  pa pn live-redirect  then
        then
        true answering !  refresh  false answering !  0 answer-n !  exit
    then
    s" e" v json-string@ 0= if  exit  then  {: ea en :}
    s" v" v map? if  v s-at 0= if  json-null  then  else  2drop json-null  then  {: val :}
    s" n" v json-int@ if  1+  else  0  then  answer-n !
    ea en val run-event
    true answering !  refresh  false answering !  0 answer-n ! ;
PRIVATE>

behaviour live-page
    on live-start ( params view path -- )  {: p v pa :}  pa rescue-actor lp-path !  p v start ;
    on live-check ( secret asker -- )   \ (a socket's upgrade asking: is this page's secret the one it was given?)
        {: s asker :}  s string lp-secret @ string same-bytes? asker send live-checked ;
    on ws-opened ( ws -- )  drop ;   \ (it joins with its first message)
    on ws-text ( s ws -- )  {: s ws :}  s ws browser-said  s dispose ;   \ (the socket's string the page's: let go)
    on ws-closed ( ws -- )  lp-ws @ = if  self kill  then ;
    on live-unjoined ( -- )  lp-ws @ 0= if  lp-timer @ ?dup if  cancel-timer  0 lp-timer !  then  self kill  then ;
    on db-changed ( c id rev json -- )
        {: c id rev json :}  lp-view @ changed>> {: l :}
        l length if  l [: {: xt :}  c id rev json xt execute ;] each  refresh  then ;
    on live-info ( x -- )  lp-view @ info>> ?dup if  execute  refresh  else  drop  then ;
    on live-redraw ( -- )  forget-sent  refresh ;   \ (its words defined again: the whole body, rendered by them)
    on live-test-event ( name value asker -- )  {: s v asker :}  s string v run-event  asker test-seen ;
    on live-test-look ( asker -- )  test-seen ;
    on timer-fired ( timer -- )
        dup lp-timer @ = if   \ (its join's wait over)
            drop  0 lp-timer !  lp-ws @ 0= if  self kill  then
        else  dup lp-timers @ at if   \ (after-do's: its word)
            swap lp-timers @ delete-at  execute  refresh
        else  lp-view @ timer>> ?dup if  execute  refresh  else  drop  then  then  then ;
end-behaviour

\ ---- routes ----
250 constant render-piece-ms   \ the first render's wait, a piece at a time (the page alive, its deadline: looked at between)
<PRIVATE
: params-of ( req -- m )   \ the route's :names (decoded strings); the query's under "query", a map of its own
    {: r | m :}  <map> to m   \ (apart: a query's name can't pose as what request: puts beside the route's - ?as-user=7
                              \  was a user's view of a page, read where the session's was meant)
    r params>> ?dup if  [: {: k v :}  v string >string drop  k string m s-at! ;] map-each  then
    r req-query query-map s" query" m s-at!
    m ;
\ A page waits live-join-ms for its script to join it - and a GET costs a client nothing: asked over and over by one
\ who never joins, the pages waiting were as many as it cared to ask for (280,000 of them, 800 MB, in a minute). So
\ the node remembers the last live-waiting-max pages it opened, in a ring: a page opened that many pages ago is told
\ to go if nothing has joined it. A browser joins in a moment; only pages no one is behind are let go.
list rescue-all constant opened-pages   shared-variable opened-at
: page-opened ( page -- )
    {: page | old :}  nobody to old
    [:  opened-at @ live-waiting-max 1 max mod {: at :}
        at opened-pages length < if  at opened-pages nth to old  page at opened-pages nth!  else  page opened-pages push  then
        at 1+ opened-at ! ;] atomically
    old nobody <> if  old alive? if  old send live-unjoined  then  then ;
\ ... and each client's last live-waiting-per-client pages: one asking for page after page and joining none (the
\ node's ring is ten thousand pages - each holding what its mount read: one client's 248 pages were 2 GB) has its
\ oldest told to go as it opens more. By the client's s-hash (its text kept nowhere): the pages it opened last.
<map> rescue-all constant client-pages
: forget-gone-clients ( -- )   \ (those whose pages are all gone: not kept for ever - when there are many)
    client-pages keys [: {: k :}
        k client-pages at drop {: l :}
        l [: alive? ;] any? 0= if  k client-pages delete-at  l dispose  then ;] each ;
: client-opened ( page key -- olds )   \ (its pages past the client's limit, the oldest: to be told to go)
    {: page key | l :}
    key client-pages at 0= if  list rescue-all  dup key client-pages at!  then  to l
    l [: alive? ;] filter {: kept :}   \ (those gone since: not counted)
    page kept push
    kept length live-waiting-per-client 1 max - 0 max {: past :}
    kept past head
    kept past tail rescue-all key client-pages at!  l dispose ;
: client-page-opened ( page req -- )
    {: page r | olds :}  r live-client s-hash {: key :}
    [:  client-pages map-size live-waiting-max >  if  forget-gone-clients  then
        page key client-opened to olds ;] atomically
    olds [: {: old :}  old alive? if  old send live-unjoined  then ;] each ;
\ a view's GET: its page actor spawned, mounted and rendered - the whole page the answer
: open-page ( req view -- )
    {: r v | page t0 p :}
    r params-of to p
    v request>> ?dup if  r p rot execute 0= if  exit  then  then
    live-page live-state s" live" spawn to page
    page page-opened  page r client-page-opened
    p v r req-path >string drop page send live-start
    ms-now to t0
    begin
        render-piece-ms await-within-ms live-html if
            {: s st :}  st 200 <> if  s string st r respond  exit  then   \ (its mount refused it: live-refuse)
            s" no-store" s" Cache-Control" r header!  s string 200 r respond-html  exit
        then
        page alive? 0=  ms-now t0 - live-mount-ms >  or if
            page alive? if  page kill  then
            s" live: the page didn't render" 500 r respond  exit
        then
    again ;
: here? ( addr -- flag )  {: a :}  a 32 rshift 0=  a node-of node =  or ;
\ the socket's owner: the page of its ?p= - from this site's pages only (Origin the site's)

\ the actor the socket names a live page - and the secret its page was given (asked of it: on any node)? An actor
\ that isn't one doesn't answer: refused, not bound to the socket
: live-page? ( page secret n -- flag )
    {: page sa sn :}
    sa sn >string drop self address page send live-check   \ (its address: the page may be on another node)
    live-check-ms await-within-ms live-checked 0= if  false  then ;
: page-of ( req -- actor )   \ (nobody: refused - 403)
    {: r :}
    s" origin" r req-header 0= if  nobody exit  then  {: oa on :}
    s" host" r req-header 0= if  nobody exit  then  {: ha hn :}
    oa on s" //" s-find {: at :}
    at 0< if  nobody exit  then
    oa on at 2 + on s-slice  ha hn s= 0= if  nobody exit  then   \ (the origin's host, after its scheme: a page of another site's)
    s" p" r query-param 0= if  nobody exit  then  {: pa pn :}
    pa pn string>number 0= if  drop nobody exit  then  {: page :}
    page here? if  page $ffffffff and alive? 0= if  nobody exit  then  then
    s" s" r query-param 0= if  nobody exit  then  {: sa sn :}
    page sa sn live-page? if  page  else  nobody  then ;
PRIVATE>

\ ---- live.js: the browser's side (no framework; no " nor \ in it: it lives in Forth strings) ----
[:
" (function () {
  var root = document.getElementById('live-root');
  var leaving = false;   /* the page is being left: its socket's close is the going, not a loss to reload over */
  function leave() { leaving = true; setTimeout(function () { leaving = false; }, 10000); }   /* (a download: stayed) */
  if (!root || !window.WebSocket) return;
  var page = root.getAttribute('data-live-page'), secret = root.getAttribute('data-live-secret');
  var ws, timers = {}, pending = {};   /* a form's change waiting its debounce (200 ms), by its event's name: the form */
  var seq = 0, loading = {};   /* each event's number; what it made busy, till its answer (which says the number) */
  var path = location.pathname;   /* the page's: a patch to it keeps the page, to another path is a new page */
  function busy(n, el, form) {   /* live-loading on what sent it; a form's submit buttons disabled (live-disable-with) */
    var l = {els: [el], btns: []};
    el.classList.add('live-loading');
    if (form) form.querySelectorAll('button,input[type=submit]').forEach(function (b) {
      if (b.disabled || (b.tagName === 'BUTTON' && b.type !== 'submit')) return;
      var t = b.getAttribute('live-disable-with'), isButton = b.tagName === 'BUTTON';
      l.btns.push({b: b, text: t === null ? null : isButton ? b.textContent : b.value});
      b.disabled = true;
      if (t !== null) { if (isButton) b.textContent = t; else b.value = t; }
    });
    loading[n] = l;
  }
  function done(n) {
    var l = loading[n];
    if (!l) return;
    delete loading[n];
    l.els.forEach(function (x) { x.classList.remove('live-loading'); });
    l.btns.forEach(function (o) {
      o.b.disabled = false;
      if (o.text !== null) { if (o.b.tagName === 'BUTTON') o.b.textContent = o.text; else o.b.value = o.text; }
    });
  }
  function sendEv(e, v, el, form) {
    if (!ws || ws.readyState !== 1) return;
    var n = ++seq;
    if (el) busy(n, el, form);
    ws.send(JSON.stringify({e: e, v: v, n: n}));
  }
  function sendPatch(url, el) {   /* the URL shown changed, the page kept: its params: told (no socket: a new page) */
    if (!ws || ws.readyState !== 1) { leave(); location.href = url; return; }
    var n = ++seq;
    if (el) busy(n, el, null);
    ws.send(JSON.stringify({patch: url, n: n}));
  }
  function samePage(u) { return u.origin === location.origin && u.pathname === path; }
  function formValue(form) {
    var o = Object.create(null);
    new FormData(form).forEach(function (val, key) {
      if (key in o) { if (!Array.isArray(o[key])) o[key] = [o[key]]; o[key].push(val); } else o[key] = val;
    });
    form.querySelectorAll('input[type=checkbox][name]').forEach(function (c) {
      if (!c.disabled && !(c.name in o)) o[c.name] = 'off';
    });
    return o;
  }
  function valueOf(el) {
    var v = el.getAttribute('live-value');
    if (v !== null) return v;
    var o = null;
    for (var i = 0; i < el.attributes.length; i++) {
      var a = el.attributes[i];
      if (a.name.indexOf('live-value-') === 0) { o = o || {}; o[a.name.slice(11)] = a.value; }
    }
    return o;
  }
" %
" function sendChange(name) { var f = pending[name]; delete pending[name]; remember(f); sendEv(name, formValue(f), f, null); }
  function flush() {   /* changes still waiting sent first: a click straight after typing sees the last keys */
    Object.keys(pending).forEach(function (name) { clearTimeout(timers[name]); sendChange(name); });
  }
  function formOf(el) {   /* live-form: the form whose fields go with a click - its id, or empty for the one round it */
    var id = el.getAttribute('live-form');
    if (id === null) return null;
    return id ? document.getElementById(id) : el.closest('form');
  }
" %
" function each(sel, fn) { if (sel) try { document.querySelectorAll(sel).forEach(fn); } catch (e) {} }
  function commands(el) {   /* the browser's own: shown, hidden, a class toggled - no round trip (till a redraw) */
    each(el.getAttribute('live-show'), function (x) { x.hidden = false; });
    each(el.getAttribute('live-hide'), function (x) { x.hidden = true; });
    each(el.getAttribute('live-toggle'), function (x) { x.hidden = !x.hidden; });
    var tc = el.getAttribute('live-toggle-class'), sp = tc ? tc.indexOf(' ') : -1;
    if (sp > 0) each(tc.slice(sp + 1), function (x) { x.classList.toggle(tc.slice(0, sp)); });
  }
  document.addEventListener('click', function (ev) {
    var p = ev.target.closest('[live-patch]');
    if (p && root.contains(p) && !ev.ctrlKey && !ev.metaKey && !ev.shiftKey && ev.button === 0) {
      var u = new URL(p.getAttribute('live-patch') || p.getAttribute('href') || '', location.href);
      if (samePage(u)) {   /* (another path, another site: followed as any link) */
        ev.preventDefault();
        flush();
        history.pushState(null, '', u.pathname + u.search + u.hash);
        sendPatch(u.pathname + u.search, p);
      }
      return;
    }
    var el = ev.target.closest('[live-click],[live-show],[live-hide],[live-toggle],[live-toggle-class]');
    if (!el || !root.contains(el)) return;
    ev.preventDefault();
    commands(el);
    if (!el.hasAttribute('live-click')) return;
    flush();
    var f = formOf(el), v = valueOf(el);
    sendEv(el.getAttribute('live-click'), f ? {value: v, form: formValue(f)} : v, el, f);
  });
  document.addEventListener('submit', function (ev) {
    var f = ev.target.closest('form[live-submit]');
    if (!f || !root.contains(f)) return;
    ev.preventDefault();
    flush();
    sendEv(f.getAttribute('live-submit'), formValue(f), f, f);
  });
  function changed(ev) {
    var f = ev.target.closest('form[live-change]');
    if (!f || !root.contains(f)) return;
    var name = f.getAttribute('live-change');
    var d = ev.target.getAttribute ? ev.target.getAttribute('live-debounce') : null;   /* (the field's, else its form's) */
    if (d === null) d = f.getAttribute('live-debounce');
    d = d === null ? 200 : +d;
    clearTimeout(timers[name]);
    pending[name] = f;
    if (!(d > 0)) { sendChange(name); return; }
    timers[name] = setTimeout(function () { sendChange(name); }, d);
  }
  function typing(t) { return t.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(t.tagName); }
  document.addEventListener('keydown', function (ev) {   /* live-keydown: keys inside it; live-window-keydown: anywhere */
    var el = ev.target.closest ? ev.target.closest('[live-keydown]') : null;
    if (el && root.contains(el)) {
      var k = el.getAttribute('live-key');
      if (k === null || k === ev.key) { flush(); sendEv(el.getAttribute('live-keydown'), ev.key, el, null); }
    }
    root.querySelectorAll('[live-window-keydown]').forEach(function (w) {
      var k = w.getAttribute('live-key');
      if (k !== null ? k !== ev.key : typing(ev.target)) return;   /* (no key named: not while one types in a field) */
      flush();
      sendEv(w.getAttribute('live-window-keydown'), ev.key, w, null);
    });
  });
  var sent = {};   /* what each field has sent (by its name, else id): the server drawing one of these is an echo */
  function fieldKey(x) { return x.name || x.id || null; }
  function remember(f) {
    Array.prototype.forEach.call(f.elements, function (x) {
      var k = fieldKey(x);
      if (!k || !('value' in x)) return;
      var l = sent[k] || (sent[k] = []);
      l.push(x.value);
      if (l.length > 20) l.shift();
    });
  }
  document.addEventListener('input', changed);
  document.addEventListener('change', changed);
" %
" function named(el, name) {
    return Array.prototype.filter.call(el.querySelectorAll('[name]'), function (x) { return x.name === name; });
  }
  function keyOf(f, el) {   /* the focused field found again after the region is drawn: by id, by name, by place */
    if (f.id) return {id: f.id};
    if (f.name) return {name: f.name, i: named(el, f.name).indexOf(f)};
    var path = [];
    for (var n = f; n && n !== el; n = n.parentNode) path.unshift(Array.prototype.indexOf.call(n.parentNode.children, n));
    return {path: path};
  }
  function findAgain(el, k) {
    if (k.id) return document.getElementById(k.id);
    if (k.name) { var same = named(el, k.name); return same[k.i] || same[0] || null; }
    var n = el;
    for (var i = 0; i < k.path.length && n; i++) n = n.children[k.path[i]];
    return n && n !== el ? n : null;
  }
" %
" function drawnOption(x) {
    for (var i = 0; i < x.options.length; i++) if (x.options[i].defaultSelected) return x.options[i].value;
    return x.options.length ? x.options[0].value : '';
  }
  function placeOf(el, x) { return x.id ? '#' + x.id : x.name ? x.name + '@' + named(el, x.name).indexOf(x) : null; }
  function typedIn(el, focus) {   /* each field changed from what was drawn (not the focused one): what it holds, what was drawn */
    var o = Object.create(null);
    el.querySelectorAll('input,textarea,select').forEach(function (x) {
      var k = placeOf(el, x);
      if (!k || x === focus) return;
      if (x.type === 'checkbox' || x.type === 'radio') {
        if (x.checked !== x.defaultChecked) o[k] = {checked: x.checked, drawn: x.defaultChecked};
      } else if (x.tagName === 'SELECT') {
        if (!x.multiple && x.value !== drawnOption(x)) o[k] = {value: x.value, drawn: drawnOption(x)};
      } else if ('defaultValue' in x && x.value !== x.defaultValue) o[k] = {value: x.value, drawn: x.defaultValue};
    });
    return o;
  }
  function keepTyped(el, o) {   /* ... kept where the new drawing draws it as before (else what the server drew wins) */
    el.querySelectorAll('input,textarea,select').forEach(function (x) {
      var k = placeOf(el, x), t = k && o[k];
      if (!t) return;
      if ('checked' in t) { if (x.defaultChecked === t.drawn) x.checked = t.checked; }
      else if (x.tagName === 'SELECT') { if (drawnOption(x) === t.drawn) x.value = t.value; }
      else if (x.defaultValue === t.drawn || x.defaultValue === t.value) x.value = t.value;
    });
  }
  function openIn(el) {   /* each details with an id: open or not (kept as the user left it) */
    var o = Object.create(null);
    el.querySelectorAll('details[id]').forEach(function (d) { o[d.id] = d.open; });
    return o;
  }
  function keepOpen(el, o) { el.querySelectorAll('details[id]').forEach(function (d) { if (d.id in o) d.open = o[d.id]; }); }
" %
" function swap(el, html) {
    var focus = document.activeElement, inside = focus && focus !== el && el.contains(focus);
    var typed = typedIn(el, inside ? focus : null), opened = openIn(el);
    var key = inside ? keyOf(focus, el) : null, value = inside && 'value' in focus ? focus.value : null;
    var drawn = inside && 'defaultValue' in focus ? focus.defaultValue : null;
    var start = null, end = null;
    if (inside) { try { start = focus.selectionStart; end = focus.selectionEnd; } catch (e) {} }
    var streams = {};   /* a stream's items: the browser's, kept through every drawing of what is round them */
    el.querySelectorAll('[live-stream][id]').forEach(function (s) {
      var f = document.createDocumentFragment();
      while (s.firstChild) f.appendChild(s.firstChild);
      streams[s.id] = f;
    });
    el.innerHTML = html;
    Object.keys(streams).forEach(function (id) {
      var s = document.getElementById(id);
      if (s && el.contains(s)) s.replaceChildren(streams[id]);
    });
    keepTyped(el, typed);
    keepOpen(el, opened);
    if (key) {
      var again = findAgain(el, key);
      if (again) {
        var k = fieldKey(again), echoes = (k && sent[k]) || [];
        var kept = value !== null && 'value' in again && again.type !== 'checkbox' && again.type !== 'radio' &&
          'defaultValue' in again && (again.defaultValue === drawn || again.defaultValue === value ||
            echoes.indexOf(again.defaultValue) >= 0);   /* (drawn as before, or what was typed sent back: kept) */
        if (kept) again.value = value;
        again.focus();
        try { if (kept && start !== null) again.setSelectionRange(start, end); } catch (e) {}
      }
    }
  }
" %
" function streamOp(o) {   /* [i, container, html, top] - an item put in (in place of its id's); [d, id]; [c, container] */
    if (o[0] === 'd') { var gone = document.getElementById(o[1]); if (gone) gone.remove(); return; }
    var c = document.getElementById(o[1]);
    if (!c) return;
    if (o[0] === 'c') { c.replaceChildren(); return; }
    var t = document.createElement('template');
    t.innerHTML = o[2];
    var item = t.content.firstElementChild, old = item && item.id ? document.getElementById(item.id) : null;
    if (!item) return;
    if (old && old.parentNode === c) old.replaceWith(item);
    else if (o[3]) c.prepend(item); else c.append(item);
  }
" %
" var hooks = {};   /* live-hook elements' objects (window.LiveHooks's, the program's script's), by the element's id */
  function hookCall(h, f, x) { try { if (h[f]) h[f](x); } catch (e) { if (window.console) console.error(e); } }
  function hookFor(el) {
    var def = window.LiveHooks && window.LiveHooks[el.getAttribute('live-hook')];
    if (!def) return null;
    var h = Object.create(def);
    h.el = el;
    h.handlers = {};
    h.pushEvent = function (e, v) { sendEv(e, v, null, null); };
    h.handleEvent = function (name, fn) { h.handlers[name] = fn; };
    return h;
  }
  function hooksNow() {   /* after a drawing: those new mounted, those drawn again updated, those gone destroyed */
    var seen = {};
    root.querySelectorAll('[live-hook][id]').forEach(function (el) {
      seen[el.id] = true;
      var h = hooks[el.id];
      if (h && h.el === el) return;
      if (h) { h.el = el; hookCall(h, 'updated'); return; }
      if ((h = hookFor(el))) { hooks[el.id] = h; hookCall(h, 'mounted'); }
    });
    Object.keys(hooks).forEach(function (id) { if (!seen[id]) { hookCall(hooks[id], 'destroyed'); delete hooks[id]; } });
  }
  function apply(m) {
    (m.r || []).forEach(function (r) { var el = document.getElementById(r[0]); if (el) swap(el, r[1]); });
    (m.s || []).forEach(streamOp);
    hooksNow();
    (m.j || []).forEach(function (p) {   /* live-push-event's: to each hook that handles its name */
      Object.keys(hooks).forEach(function (id) { var fn = hooks[id].handlers[p[0]]; if (fn) hookCall({f: fn}, 'f', p[1]); });
    });
    if (m.n !== undefined) done(m.n);
    if (m.patch) {   /* (live-patch in a handler: the URL shown follows) */
      var u = new URL(m.patch, location.href);
      if (u.pathname + u.search !== location.pathname + location.search) history.pushState(null, '', u.pathname + u.search + u.hash);
    }
    if (m.redirect) { leave(); location.href = m.redirect; }
  }
  var opened = false, tries = +(sessionStorage.getItem('live-tries') || 0);
  function reload() {
    setTimeout(function () {
      if (leaving) return;
      fetch('/live.js', {method: 'HEAD', cache: 'no-store'}).then(function () { if (!leaving) location.reload(); }, reload);
    }, 1000);
  }
  function lost() {
    if (leaving) return;   /* (a link followed, a redirect: its socket closes as it goes - not lost, and not reloaded) */
    Object.keys(loading).forEach(done);   /* (no answer will come: nothing left disabled) */
    document.documentElement.classList.add('live-lost');
    if (opened) { sessionStorage.setItem('live-tries', '0'); reload(); return; }
    if (tries < 3) { sessionStorage.setItem('live-tries', String(tries + 1)); reload(); }
  }
  hooksNow();
  window.addEventListener('popstate', function () {   /* back, forward: the page told the URL it is at now */
    if (location.pathname !== path) { leave(); location.reload(); return; }
    sendPatch(location.pathname + location.search, null);
  });
  window.addEventListener('beforeunload', leave);
  window.addEventListener('pagehide', leave);
  ws = new WebSocket((location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/live?p=' + page + '&s=' + encodeURIComponent(secret));
  ws.onopen = function () { opened = true; sessionStorage.setItem('live-tries', '0'); ws.send(JSON.stringify({join: secret})); };
  ws.onmessage = function (m) { apply(JSON.parse(m.data)); };
  ws.onclose = lost;   /* (a socket refused every time - a proxy's Host - reloads three times, then stays lost) */
})();
" %
;] build constant live-js
live-js string crc32-hex drop constant script-tag   \ (its CRC-32: what changes as the script does)
script-tag string s" /live.js?v={s}" format drop script-url !

<PRIVATE
: serve-script ( req -- )   \ its URL with this script's hash: kept a year; else (no v, an old one) asked again
    {: r :}
    script-tag string s\" \"{s}\"" format {: ea en :}
    ea en s" ETag" r header!
    s" v" r query-param if  script-tag string s=  else  false  then
    if  s" public, max-age=31536000, immutable"  else  s" no-cache"  then  s" Cache-Control" r header!
    s" if-none-match" r req-header if  ea en s=  else  false  then if  s" " 304 r respond exit  then
    s" application/javascript; charset=utf-8" r content-type!
    live-js string 200 r respond ;
: open-view ( req -- )  {: r :}  r r req-data open-page ;
list constant live-routers   \ the routers given /live.js and /live already
: ?live-routes ( router -- )
    {: rt :}
    rt live-routers contains? if  exit  then
    s" /live.js" ['] serve-script rt on-get
    s" /live" ['] page-of rt on-websocket
    rt live-routers push ;
PRIVATE>

\ the view's pages at the path (a route's pattern: :names given its mount in params): each GET a page actor of its
\ own, mounted, rendered - the router given /live (its sockets) and /live.js (its script) too
: live-route ( path n view router -- )
    {: pa pn v rt :}  rt ?live-routes  s" GET" pa pn ['] open-view v rt route-with ;
