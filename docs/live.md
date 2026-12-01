# Live views (`http.live`)

Each open page is an actor (Erlang's Nitrogen, Elixir's Phoenix LiveView). Its state lives on the server; the browser
sends it events over a WebSocket; after each, it renders again and sends **only the parts of the page that
changed**. Anything the page actor hears - a database's change, another actor's message - is handled the same way.
No JavaScript framework, no build step: the browser runs `live.js`, a page of script the server gives.

```forth
USING: actors http html json json.query jsondb http.live ;
s" data" db-open constant db   <router> constant site

: task-item ( record -- )   \ (a query's record: {"id", "rev", "value"})
    {: r :}  s" value" r json-map@ drop {: v :}
    <li  s" title" v json-string@ drop text
        <button  s" claim" live-click=  s" id" r json-string@ drop live-value=  s" Claim" text  button>  li> ;
: show-tasks ( -- )  <ul  s" tasks" state json-list@ drop [: task-item ;] each  ul> ;
: load-tasks ( -- )   \ (a query written in Forth: json.query's)
    [: s" assignee" where-null ;] query  s" tasks" db db-select drop  s" tasks" state! ;
: queue-mount ( params -- )  drop  load-tasks  s" tasks" db db-watch drop ;
: queue-render ( -- )  <h1 s" Free tasks" text h1>  s" list" ['] show-tasks region ;
: claim ( id -- )   \ (a real one checks the revision: examples/queue/site.fs)
    {: id :}  s\" {\"assignee\":\"me\"}" s" tasks" id string db db-put 2drop  load-tasks ;
: queue-changed ( c id rev json -- )  2drop 2drop  load-tasks ;

live-view queue-view
    mount: queue-mount
    render: queue-render
    event: claim claim
    changed: queue-changed
end-live-view
s" /queue" queue-view site live-route
```

`examples/work-queue.fs` (its site: `examples/queue/site.fs`) is a whole one: signing in, a queue filtered as one
types and claimed with a click, a task's form checked and saved with its revision - every open screen updating as
tasks change, the pages spread over the nodes, each reading its node's replica.

## A view

`live-view name ... end-live-view` declares one - the constant `name` - naming the words it is made of:

- `mount: word` - `( params -- )`: the page opened. `params` is a map: the route's `:names` (strings), the query's
  names under `"query"` (a map of strings of its own: `s" page" s" query" p json-map json-text`) - apart, so a query's
  name can't pose as what `request:` puts beside them (`?as-user=7` read where the session's user was meant) - and
  what `request:` put there. Load what the page shows into its state; `db-watch` what it shows, so its changes come.
- `render: word` - `( -- )` (required): its HTML, from its state - `html`'s words, templates (docs/html.md).
- `params: word` - `( params -- )`: the URL the browser shows changed and the page stayed (below, Changing the URL):
  `params` as its mount's - the route's `:names`, what `request:` put - with the new `"query"`. Then it renders.
- `load: word` - `( -- )`: run before every render the page makes - its first, and each after an event, `changed:`,
  `info:`, a timer, a part's event, `live-redraw` - and it may wait (a query, another actor). What it puts in the
  state (`state!`, a field's `name!`) is let go once the render is done, failing or not. Without it, all a page shows
  stays in its state while it is open - a company's document, its staff - and JSON kept as maps and strings is about
  fifteen times its text. With it a page keeps its own - the ids its mount read from its params, the open tab, a
  form's draft - and reads what it shows each time: renders come with events, and a local database answers in
  milliseconds. The mount still says what the page is (its ids) and what it watches (`db-watch`). A load runs before
  every render whatever the mount found: a mount that `live-refuse`s has no render (and so no load), but one that
  only returns early - no grant, nothing found - renders, and its load runs: the load asks what it needs (the grant,
  the row) itself, or reads a flag the mount left in the state. A test reads what the load read with
  http.live.test's `tested-loaded` (`tested-state` is the state after the render, the load's let go).
- `event: name word` - `( value -- )`: an event of that name from the browser (below); `value` is what came with it (a
  string, a map of a form's fields, or null). After it, the page renders again, and the browser is answered - with
  `{"r":[]}` if nothing changed.
- `event$: name word` - `( a n -- )`, `event#: name word` - `( n -- )`, `event-form: name word` - `( m -- )`: the
  same, its value of one kind - text; a whole number (a number, or text of one: a `live-value`'s); a form's map - so
  the word needn't prove it. A value of another kind is refused (said on the log, the word not run).
- `needs: word` - `( -- ok? )`, after an event's line: that event refused unless word says true (a role in the
  page's state, put there by its mount). `needs-all` in a view: every event of it must have a `needs:` - one without
  is an error as the view is declared, not an endpoint open to everyone till someone remembers (`needs: anyone` for
  one that is).
- `changed: word` - `( c id rev json -- )`: a collection the page watches changed (jsondb's `db-changed`; json 0 for
  deleted). After it, the page renders again. A view may have several: each runs, in turn.
- `info: word` - `( x -- )`: `live-tell ( x page -- )` from any actor (a chat room, a job done). After it, the page
  renders again.
- Every page hears `live-redraw` (`broadcast live-redraw`: each page of the node): drawn again, the whole body sent -
  what `http.dev` says once a vocabulary is reloaded, so open pages show the new words with their state as it was.
- `timer: word` - `( timer -- )`: a timer the page started (net's `after`, in its mount or an event) has fired.
  After it, the page renders again. (The page's own wait for its script to join is told apart.)
- `guard: word` - `( name n -- ok? )`: every event asked of first, by its name - false refuses it (not run, the
  browser answered with nothing changed). A view without one takes every event it has a word for, from whoever
  holds its page. An event is an endpoint: check the user's role here, as a route's is (their
  roles in the page's state, from its mount).
- `state-field: name` (outside a view, before it): declared page state - `name@ ( -- v )` (json-null till set) and
  `name! ( v -- )`, so a misspelt field is an unknown word as it compiles, not a key quietly another. json-null is
  true to `if`: a field of one kind reads as that kind's nothing till it is set - `state-int: name` (`name@ ( -- n
  )`, 0), `state-text: name` (`( -- a n )`, ""), `state-flag: name` (`( -- flag )`, false), each `name!` taking the
  same.
- `state-map: name` (`name@ ( -- m | 0 )`, the map or 0) and `state-list: name` (`name@ ( -- l )`, the list or an
  empty one): a row, a list of rows. Their `name!` keeps a copy of what it is given - a message's value, a query's
  rows, a form's map - so nothing needs `json-copy` before it, nor is kept after. `name-with ( xt -- )` gives xt
  `( m -- )` (or `( l -- )`) the page's own map or list - changed in place, not copied out and in again on every key
  of a long form (an empty one made if none); `map-with` / `list-with ( xt key n -- )` the same by a key.
- `uses: parts` - what `live-parts parts ... end-live-parts` declared (as a view is, without `render:`) taken into
  the view: its events and `changed:` words added to the view's own; its `info:`, `timer:` and `guard:` where the
  view has none. The bar's events, the bell's, a `dismiss` - declared once, used by every view that shows them.
- `request: word` - `( req params -- continue? )`: run in the page's GET, before the page is made - what the page
  needs of its request put in `params` (the user its session has: `r sessions session session-user if ... s" user"
  params s-at! then`); or the request answered here (a redirect to sign in) and false: no page.
- `layout: word` - `( content-xt -- )`: the document round the page (its head, styles, scripts) - it calls
  `live-script` in its head and `content-xt execute` where the page goes. Without one: a plain document, its title
  the state's `title`.

`s" /path" view router live-route`: the view's pages at that path (a route's pattern: `/tasks/:id`). The router is
given `/live` (the pages' sockets) and `/live.js` (their script) too - linked as `/live.js?v=<its hash>`, kept a
year: a new build's script is a new URL, never an old one cached. The router's hooks (`require-user`, ...) run
for the page's GET and its socket's.

## Its state, its words

In the view's words (its page actor's handlers):

- `state ( -- m )`: what the page shows, a map - read it with `json-string@`, `json-int@`, `json-list@` ...
- `state! ( v key n -- )`, `state-string! ( a n key n -- )`: a value kept in it - a number, or an object json reads
  and writes (a query's records, a map). The page keeps it from then; **the one it replaces is let go, all of it**:
  keep nothing of that.
- `region ( id n xt -- )`: a part of the page sent alone when it changes - `<div id="id">` holding what xt writes.
  After each event the page is rendered and each region compared with what was last sent; those that changed are
  sent. What is round the regions' contents - the text outside every region, and which regions the page has - is
  compared too, and when that changed the whole body is sent: a region written only sometimes (`error@ if s" error"
  ['] show-error region then`) appears and goes as the render says, and a heading outside every region changes on
  the screen when it changes in the render. So a region is what makes an update small, never what makes it right:
  put what changes often in one, and keep what is round them still. (A region that is always there, empty when it
  has nothing to show, is the cheaper way to write one that comes and goes: only it is sent.) A page with no regions
  sends its whole body when it changes. Regions don't nest; one written inside a string built apart and put in
  with `raw` counts as part of what is round the regions.
- `live-redirect ( url n -- )`: the browser sent elsewhere after this event (a new page: after a save, say).
- `live-refuse ( status msg n -- )`, in the mount: no page - the GET answered `status` (a 403, a 404) with that text,
  and the page actor gone, so no guard, `changed:` or timer needs to ask whether the mount refused.
- `after-do ( xt ms -- timer )`: xt `( -- )` run by the page in ms, then it renders again - a timer that knows its
  word (a toast's, a check's), where a `timer:` word must tell its timers apart. `cancel-timer` stops it.
- `in-live-page? ( -- flag )`: the running actor is a live page - false from any other actor (an errors actor, a
  log), never an error: what a helper shared by pages and the rest asks before a page's words.

Everything rendered is escaped unless `raw` (docs/html.md).

## Events

Attributes on the page's elements say what the browser sends (in a template, written as they are; in Forth,
`live-click=` ...):

- `live-click="name"` - a click on the element (or inside it) sends the event `name`; its value the element's
  `live-value="..."` - or, with `live-value-x="..."` attributes, a map of them (`{"x": ...}`); else null.
- `live-submit="name"` on a form - its submit sends `name` with the form's fields (a map; a name given twice, a list
  of its values; a checkbox not ticked, `"off"` - so `model-form` can turn one off). The page doesn't reload.
- `live-change="name"` on a form - a change to any of its fields (as one types: 200 ms after the last key) sends `name`
  with its fields: filters, a search box.
- `live-form` on a `live-click` element: the click sends `{"value": ..., "form": {fields}}` - the fields of the form
  round it (`live-form=""`) or of the form of that id - so a second button of a form needs no copy of it in state.
- `live-debounce="ms"` on a field, or on its form: how long after the last key its change waits (200 if none; `0`
  sends each at once) - `live-debounce=` in Forth.
- A change still waiting its time is sent before a click, a submit or a key: "Save" pressed straight after typing
  saves the last keys.
- `live-keydown="name"` - a key pressed inside the element (a field, a list) sends `name`, its value the key's name
  (`"Enter"`, `"Escape"`, `"a"`: an `event$:`'s text); `live-key="Enter"` beside it, that key alone.
  `live-window-keydown="name"` - a key pressed anywhere on the page: shortcuts, Escape closing a dialog; with no
  `live-key`, not while one types in a field.
- **While an event is answered**, what sent it - the element clicked, the form submitted, the field's element with
  the key - has the class `live-loading` (a spinner, a dimmed button: the page's CSS), and a submitted form's submit
  buttons are disabled - a second click sends nothing twice - `live-disable-with="Saving..."` the text a button shows
  meanwhile. The answer takes them off (the browser numbers its events; the page says the number back in that
  event's answer); a socket lost, too.
- **Streams** (LiveView's): a list whose items the page doesn't keep - a feed, a log, a long table. In the render,
  `stream-region ( id n tag n -- )` draws its container (`s" feed" s" ul" stream-region`, a `<tbody>`'s for rows); in
  a handler (or the mount, or `load:`), `stream-insert ( xt container n -- )` puts an item at its end -
  `stream-insert-top` at its start - or in place of the one of its id; `stream-delete ( id n -- )`,
  `stream-reset ( container n -- )`. An item is one element with its id (`<li id="msg-7">`), drawn by `xt ( -- )`.
  Each change goes with the page's next answer and is forgotten: the browser keeps the list, through every drawing
  of what is round it. Inserted before the socket joins (the mount's), the items are in the page's HTML. A tested
  page (http.live.test: no socket) shows them in its next look.
- **Hooks** (LiveView's): an element with an `id` and `live-hook="Chart"` (`live-hook=`) is looked after by the
  program's own script - `window.LiveHooks = {Chart: {mounted() {...}, updated() {...}, destroyed() {...}}}`, a
  script loaded before live.js (live.js is `defer`red: a plain `<script>` in the head is). Each element its own object:
  `this.el` the element (the new one, drawn again), `this.pushEvent(name, value)` an event to the page,
  `this.handleEvent(name, fn)` fn given what `live-push-event ( v name n -- )` sends from a handler - a chart's new
  points, a map's marker. A hook that throws is said in the console, the others go on.
- **Changing the URL, the page kept** (LiveView's patch): `live-patch="?tab=2"` on a link - `live-patch=` in Forth,
  with `href=` the same for a new tab or no script - changes the URL the browser shows (its history: the back button)
  and tells the page, whose view's `params:` word is given the new query, then it renders: a tab, a page of a list, a
  filter a link can say and the back button undo. `live-patch ( url n -- )` in a handler does the same from the
  page's side. A URL of another path - or a view with no `params:` - is a new page (`live-redirect`'s); back and
  forward to another path load it.
- **The browser's own, no round trip**: `live-show="selector"`, `live-hide="selector"`, `live-toggle="selector"` - a
  click shows, hides or toggles the elements a CSS selector finds (their `hidden`); `live-toggle-class="open #menu"`
  toggles a class on them. A menu, a dialog, a tab the server needn't know of - with `live-click` too, both. Kept
  till the region round them is drawn again: the server's drawing wins, so what must last is the page's state.
- A region drawn again keeps the field being typed in: its focus, value and selection - found again by its `id`, else
  its `name` (and which of that name), else its place in the region. The other fields the user changed keep what
  they hold too, where the new drawing draws them as before (what the server drew differently wins); a `<details>`
  with an `id` stays open or shut as the user left it.

## Testing a view (`http.live.test`)

A view tested without a browser or a socket: its page mounted in the test, events sent as its script would, and what
it shows read back.

```forth
USING: tester json http.live http.live.test ;
s\" {\"name\":\"ann\"}" json> counter live-open   \ mounted with those params (or 0)
T{ s" count" live-region s" <p>0</p>" s= -> true }T
json-null s" inc" live-do                        \ an event and its value (a form's map, a string, json-null)
T{ s" count" live-region s" <p>1</p>" s=  s" count" tested-state json-int -> true 1 }T
42 tested-page live-tell  live-look              \ a push, then the page as it is now
live-close
```

- `live-open ( params view -- )`, `live-do ( value name n -- )`, `live-look ( -- )`, `live-close ( -- )`: one page at
  a time. `live-region ( id n -- a n )` a region's HTML (inside its `<div id>`), `live-body ( -- a n )` the whole
  body, `tested-state ( -- m )` its state, `live-redirected ( -- a n )` where an event sent it ("" none),
  `tested-page ( -- addr )` its actor, `live-refused ( -- status )` what `live-refuse` answered (0 none). A page under
  test waits for no socket; the test waits up to `live-test-ms` (10 s) for its answer, the network polled meanwhile
  (a mount that asks a database gets its answer).

## How it runs

1. The GET spawns the page's actor; it mounts and renders, and the whole page is the answer - shown at once, without
   the script. The page carries its actor's address and a random secret (`data-live-page`, `data-live-secret`).
2. `live.js` opens a WebSocket to `/live?p=<page>&s=<secret>` - its `Origin` must be the site's (a socket from another
   site's page is refused, 403). Before the upgrade the page is asked (`live-check`) whether the secret is its own:
   an actor that isn't a live page, or a secret that isn't the page's, is refused (403) - a socket can't be bound to
   any actor by its address. The script sends the secret first too: the socket is that page's from then. The page's
   GET answer is `Cache-Control: no-store`. A page whose script
   doesn't join in `live-join-ms` (60 s: a bot's) goes - sooner if `live-waiting-max` (10000) pages have been opened
   on its node since (a GET costs a client nothing: the pages waiting for a join are no more than that), or if its
   client has opened `live-waiting-per-client` (16) more since. A page holds what its mount read - megabytes, for a
   big one - so one signed-in client asking for page after page and joining none held a node's memory; now it holds
   its last 16. A client is what `live-client ( req -- s len )` says: its address by default (an office behind one
   proxy is one address - keep the limit generous), and a program whose pages need signing in says the user's -
   `: page-client ( req -- s len )  {: r :}  r sessions session session-user 0= if  r client-address  then ;` and
   `' page-client is live-client`. The limits are values: `20000 to live-join-ms`,
   `4 to live-waiting-per-client` (a value is read by its name, not `@`). One whose mount hasn't rendered in
   `live-mount-ms` (10 s) is
   killed, its GET answered 500. The socket may land on another node than the page: its
   owner is the page, wherever it is.
3. Events go in, the regions that changed come back: `{"r": [["id", "<html>"], ...], "redirect": "..."}`.
4. The socket closed (the tab gone), the page actor ends - and with it what it watched. The browser that loses its
   socket (the server restarted) reloads the page once the server answers again: a new page, a new actor, its state
   from the database. One whose socket never opened (refused: a proxy that changes the Host) tries three times, then
   stays as it is, marked `live-lost`. What changed before the socket joined (a push, a timer) is sent as it joins.

A page actor costs its state and its socket: of the HTML its regions last sent it keeps only a number each (`s-hash`'s:
a cell), enough to tell what changed. What goes over the socket is compressed (permessage-deflate) - a region of a
large table an eighth of itself. A render is
a word adding to a string: microseconds for a business screen. Keep the words short: a page actor shares its node
with the others (docs/actors.md).
