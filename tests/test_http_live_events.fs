\ http.live (basis/http/live): typed events (event$: event#: event-form:), needs: and needs-all, a mount that
\ refuses (live-refuse), after-do's timers, a state map changed in place (name-with), parts views take (uses:),
\ several changed: words - through http.live.test, and a refused GET through http.test
IN: test-http-live-events
USING: tester actors net system json http html http.live http.live.test http.test ;

state-int: count   state-text: said   state-map: draft   state-list: notes   state-flag: admin
: show ( -- )  <p  count@ number  p> ;
: e-mount ( params -- )
    {: p :}  0 count!  s" " said!
    s" who" s" query" p json-map json-string@ if  s" nobody" s= if  403 s" not yours" live-refuse  then  then
    s" admin" s" query" p json-map json-string@ if  2drop true admin!  then ;
: e-render ( -- )  s" count" ['] show region ;
: said-text ( a n -- )  said! ;
: add-n ( n -- )  count@ + count! ;
: got-form ( m -- )  {: m :}  s" name" m json-string@ if  said!  then ;
: wipe ( v -- )  drop  0 count! ;
: admin? ( -- ok? )  admin@ ;
: toast-over ( -- )  count@ 1000 + count! ;
: toast ( v -- )  drop  ['] toast-over 10 after-do drop ;
: check-over ( -- )  count@ 1 + count! ;
: check ( v -- )  drop  ['] check-over 30 after-do drop ;
: keyed ( v -- )   \ a draft field set in place, a note added in place
    {: v :}  v string? if  [: {: m :}  v string >string drop s" title" m s-at! ;] draft-with
    [: {: l :}  s" n" >string drop l push ;] notes-with  then ;
live-view typed-view
    mount: e-mount
    render: e-render
    event$: say said-text
    event#: add add-n
    event-form: form got-form
    event: wipe wipe  needs: admin?
    event: toast toast
    event: check check
    event: keyed keyed
end-live-view

testing event$: text given as a n; another kind refused (said, not run)
T{ 0 typed-view live-open  s" hi" >string drop s" say" live-do  s" said" tested-state json-string@ drop s" hi" s= -> true }T
T{ 7 s" say" live-do  s" said" tested-state json-string@ drop s" hi" s= -> true }T
testing event#: a number, or text of one (a live-value's); what isn't one refused
T{ 5 s" add" live-do  s" 12" >string drop s" add" live-do  s" count" tested-state json-int@ -> 17 true }T
T{ s" x1" >string drop s" add" live-do  json-null s" add" live-do  s" count" tested-state json-int@ -> 17 true }T
testing event-form: a map given; text refused
: a-form ( -- m )  <map> {: m :}  s" ann" >string drop s" name" m s-at!  m ;
T{ a-form s" form" live-do  s" said" tested-state json-string@ drop s" ann" s= -> true }T
T{ s" bob" >string drop s" form" live-do  s" said" tested-state json-string@ drop s" ann" s= -> true }T
testing needs: the event refused unless its word says true
T{ json-null s" wipe" live-do  s" count" tested-state json-int@ -> 17 true }T
live-close
: as-admin ( -- m )  <map> {: q :}  s" 1" >string drop s" admin" q s-at!  <map> {: p :}  q s" query" p s-at!  p ;
T{ as-admin typed-view live-open  5 s" add" live-do  json-null s" wipe" live-do  s" count" tested-state json-int@ -> 0 true }T
testing name-with: the state's own map and list changed in place (made if not there)
: draft-title ( -- a n )  s" draft" tested-state json-map@ drop {: m :}  s" title" m json-string@ drop ;
T{ s" draft" >string drop s" keyed" live-do  s" keyed" >string drop s" keyed" live-do
   draft-title s" keyed" s=  s" notes" tested-state json-list@ drop length -> true 2 }T
testing after-do: each timer its own word, then the page drawn again (two timers, told apart)
: waited ( ms -- )  ms-now + {: deadline :}  begin  ms-now deadline <  while  deliver  1 net-poll drop  repeat ;
T{ json-null s" toast" live-do  json-null s" check" live-do  60 waited  live-look  s" count" tested-state json-int@ -> 1001 true }T
T{ s" count" live-region s" <p>1001</p>" s= -> true }T
live-close
testing live-refuse: a mount that refuses - no page, the status and its text
: as-nobody ( -- m )  <map> {: q :}  s" nobody" >string drop s" who" q s-at!  <map> {: p :}  q s" query" p s-at!  p ;
T{ as-nobody typed-view live-open  live-refused  live-body s" not yours" s= -> 403 true }T
live-close
<router> constant site
s" /typed" typed-view site live-route
T{ s" /typed?who=nobody" site test-get  tested-status  tested-body s" not yours" s= -> 403 true }T
T{ s" /typed" site test-get  tested-status -> 200 }T

\ ---- parts: events and a changed: word views take; several changed: words, each run ----
variable changes-seen
: bar-change ( c id rev json -- )  2drop 2drop  1 changes-seen +! ;
: own-change ( c id rev json -- )  2drop 2drop  10 changes-seen +! ;
: dismiss ( v -- )  drop  s" dismissed" said! ;
live-parts bar-parts
    event: dismiss dismiss
    changed: bar-change
end-live-parts
: p-mount ( params -- )  drop  0 count!  s" " said! ;
live-view parts-view
    uses: bar-parts
    mount: p-mount
    render: e-render
    changed: own-change
end-live-view
testing uses: the parts' event taken; both changed: words run on a change
T{ 0 parts-view live-open  json-null s" dismiss" live-do  s" said" tested-state json-string@ drop s" dismissed" s= -> true }T
T{ 0 changes-seen !  s" items" >string drop 1 1 0 tested-page send db-changed  live-look  changes-seen @ -> 11 }T
live-close

testing needs-all: an event without needs: is an error as the view is declared
: declared? ( a n -- ok? )  {: a n :}  [: a n evaluate ;] catch 0= ;
T{ s" live-view loose  render: e-render  needs-all  event: add add-n  end-live-view" declared? -> false }T
T{ s" live-view tight  render: e-render  needs-all  event: add add-n  needs: anyone  end-live-view" declared? -> true }T

test-summary
