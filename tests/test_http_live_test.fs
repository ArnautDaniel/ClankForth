\ http.live.test (basis/http/live/test): a live view tested without a browser - mounted, its events sent, its
\ regions, body, state and redirect read back; a push seen with live-look
IN: test-http-live-test
USING: tester actors json html http.live http.live.test ;

state-int: count
state-text: who
state-map: picked      \ (typed: the map or 0; stored as a copy)
state-list: items      \ (the list or an empty one; stored as a copy)
: show-picked ( -- )  <p  picked@ ?dup if  s" name" rot json-text  else  s" none"  then  text  p> ;
: show-items ( -- )  <p  items@ length number  s"  items, first " text  items@ length if  s" t" 0 items@ nth json-text  else  s" -"  then  text  p> ;
: show-count ( -- )  <p  count@ number  p> ;
: show-who ( -- )  <p  who@ text  p> ;
: t-mount ( params -- )  {: p :}  s" name" p json-string@ 0= if  s" nobody"  then  who!  0 count! ;
: t-render ( -- )  <h1  s" Tested" text  h1>  s" count" ['] show-count region  s" who" ['] show-who region
    s" picked" ['] show-picked region  s" items" ['] show-items region ;
: pick ( v -- )  picked! ;   \ (the event's value - freed after the handler: kept only if the store copied it)
: fill ( v -- )  items! ;
: inc ( v -- )  drop  count@ 1+ count! ;
: rename ( v -- )  {: v :}  s" to" v json-string@ if  who!  then ;
: away ( v -- )  drop  s" /elsewhere" live-redirect ;
: t-info ( x -- )  count! ;
live-view tested
    mount: t-mount
    render: t-render
    event: inc inc
    event: rename rename
    event: away away
    event: pick pick
    event: fill fill
    info: t-info
end-live-view

testing live-test-ms, the setting, set from a test (R25-3: it was private)
T{ live-test-ms  30000 to live-test-ms  live-test-ms -> 10000 30000 }T
10000 to live-test-ms

: params ( -- m )  s\" {\"name\":\"ann\"}" json> ;
testing a page mounted with its params: its regions as its mount left them, its body round them
params tested live-open
T{ s" count" live-region s" <p>0</p>" s=  s" who" live-region s" <p>ann</p>" s= -> true true }T
T{ live-body s" <h1>Tested</h1>" s-find 0>= -> true }T
testing an event: the region it changed, the state; a form's map as its value
json-null s" inc" live-do
json-null s" inc" live-do
T{ s" count" live-region s" <p>2</p>" s=  s" count" tested-state json-int@ -> true 2 true }T
s\" {\"to\":\"<b>bo</b>\"}" json> s" rename" live-do
T{ s" who" live-region s" <p>&lt;b&gt;bo&lt;/b&gt;</p>" s= -> true }T   \ (escaped, as the browser gets it)
testing a redirect said; a push (live-tell) seen with live-look
json-null s" away" live-do
T{ live-redirected s" /elsewhere" s= -> true }T
41 tested-page live-tell  live-look
T{ s" count" live-region s" <p>41</p>" s=  live-redirected nip -> true 0 }T
testing state-map: and state-list: - 0 and an empty list till set; a value stored kept as a copy (the event's own
testing  value freed after its handler: the region still right at the next look)
T{ s" picked" live-region s" <p>none</p>" s=  s" items" live-region s" <p>0 items, first -</p>" s= -> true true }T
s\" {\"name\":\"Bond\"}" json> s" pick" live-do
s\" [{\"t\":\"first\"},{\"t\":\"second\"}]" json> s" fill" live-do
live-look
T{ s" picked" live-region s" <p>Bond</p>" s=  s" items" live-region s" <p>2 items, first first</p>" s= -> true true }T
testing closed: the page gone
tested-page $ffffffff and constant the-tested
live-close
T{ the-tested alive? -> false }T

testing load: - run before every render (and it may wait), what it puts in the state let go after; the page's own kept
state-text: shown      \ (load:'s: what it read for this render)
state-text: tab        \ (the page's own: set by an event, kept)
variable loads-run
message what-to-show ( -- )   message to-show ( n -- )
behaviour shower  on what-to-show ( -- )  7 sender send to-show ;  end-behaviour
shower -1 s" shower" spawn constant showing
: l-load ( -- )  1 loads-run +!  showing send what-to-show  await to-show  s" read {}" format shown! ;
: l-render ( -- )  s" shown" [: <p  shown@ text  p> ;] region  s" tab" [: <p  tab@ text  p> ;] region ;
: l-tab ( v -- )  drop  s" second" tab! ;
live-view with-load
    render: l-render
    load: l-load
    event: tab l-tab
end-live-view
0 loads-run !
json-null with-load live-open
T{ s" shown" live-region s" <p>read 7</p>" s=  loads-run @ -> true 2 }T   \ (its first render, and the test's look: each)
T{ s" shown" tested-state s-key? -> false }T   \ (let go after the render: not kept between them)
json-null s" tab" live-do
T{ s" shown" live-region s" <p>read 7</p>" s=  s" tab" live-region s" <p>second</p>" s=  loads-run @ -> true true 3 }T
T{ s" tab" tested-state json-string@ drop s" second" s= -> true }T   \ (set by its event, not its load: kept)
T{ s" shown" tested-loaded json-string@ drop s" read 7" s= -> true }T   \ (tested-loaded: the state as the render saw it)
live-close

testing a mount that refuses (live-refuse): no render, so no load: either - one that only returns early, a load all the same
variable refused-loads
: r-mount ( params -- )  drop  403 s" not yours" live-refuse ;
: r-load ( -- )  1 refused-loads +! ;
: r-render ( -- )  <p  s" never" text  p> ;
live-view refusing  mount: r-mount  load: r-load  render: r-render  end-live-view
0 refused-loads !
json-null refusing live-open
T{ refused-loads @ -> 0 }T
live-close
testing a stream tested: what is inserted drawn in the next look (a tested page has no socket), and not kept
: s-render ( -- )  s" feed" s" ul" stream-region ;
: s-post ( v -- )  drop  [: <li  s" n1" id=  s" news" text  li> ;] s" feed" stream-insert ;
live-view streamed  render: s-render  event: post s-post  end-live-view
json-null streamed live-open
T{ live-body s\" <ul id=\"feed\" live-stream></ul>" s-find 0>= -> true }T
json-null s" post" live-do
T{ live-body s\" <li id=\"n1\">news</li>" s-find 0>= -> true }T
live-look
T{ live-body s\" <ul id=\"feed\" live-stream></ul>" s-find 0>= -> true }T   \ (drawn once: the page keeps none)
live-close

test-summary
