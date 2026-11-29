\ sessions.fs - sessions: a random id in a cookie (HttpOnly, SameSite=Lax, Secure), what the session holds kept in a
\ jsondb collection - so it outlives a restart, and every node (each its replica) sees it. Signing in gives a new id
\ (a session fixed by someone else isn't the one signed in); signing out deletes it. A CSRF token each.
\
\   db <session-store> constant sessions                   \ (db: a jsondb, or a node's replica of it)
\   : sign-in ( req -- )  {: r | s :}  r sessions session to s  ... s" 7" s log-in  ... ;
\   : home ( req -- )  {: r :}  r sessions session session-user if ... then ;
\
\ Its words wait for the database: they are a handler's. docs/http.md, Sessions.
IN: http.sessions
USING: actors accessors http http.cookies http.uploads jsondb json crypto crypto.tokens base64 system ;

\ where sessions are kept, and how: the database, its collection's name, the cookie's name, how long one lasts unused
\ (seconds), whether the cookie is Secure (sent over HTTPS only - a browser takes it from localhost too)
TUPLE: session-keeping  db coll cookie max-age secure ;
\ a request's session: its store and request, its id in the database (0: none yet), the data it holds (a map),
\ when it ends (seconds since 1970)
TUPLE: req-session  store req id data expires token rev sent anon held ;   \ (token: its cookie's; rev: its record's,
                                                 \ read; sent: cookie set; anon: a visitor's CSRF token - below; held:
                                                 \ inside session-update - 1, nothing changed; 2, its save owed)

1209600 constant two-weeks
\ the database's sessions: in "sessions", the cookie "sid", two weeks, Secure (change one: >>max-age ...)
: <session-store> ( db -- store )
    s" sessions" >string drop  s" sid" >string drop  two-weeks  true  <session-keeping> rescue-all ;

<PRIVATE
s" session" >string drop constant attr-name
s" user" >string drop constant user-key
s" csrf" >string drop constant csrf-key
s" flash" >string drop constant flash-key
2 constant refresh-share   \ a session with less than 1/2 its time left lasts its whole time again, used

: now ( -- s )  time-now ;
: db-of ( sess -- db )  store>> db>> ;
: coll-of ( sess -- a n )  store>> coll>> string ;
\ the id a cookie's token is kept under: its SHA-256 (the database read gives no cookie to use)
: id-of ( token n -- s )  sha256 {: h hn :}  h hn >base64url drop  h dispose ;

: cookie-attrs ( store -- s len )
    {: st :}  st max-age>>  st secure>> if  s" ; Secure"  else  s" "  then
    s" Path=/; HttpOnly; SameSite=Lax; Max-Age={}{s}" format ;
\ the cookie that carries the token, set (the answer's: before it is sent) - for its whole time again
: set-token ( token n sess -- )
    {: t tn s :}  s store>> cookie-attrs {: aa an :}
    t tn  s store>> cookie>> string  aa an  s req>> set-cookie!  aa dispose
    t tn >string drop s swap >>token drop  true s swap >>sent drop ;
\ a new id: its token in the cookie, its hash the session's id
: new-id ( sess -- )
    {: s | t tn :}
    random-token to tn to t
    t tn id-of s swap >>id drop
    t tn s set-token ;
\ A visitor with no session yet has a CSRF token all the same - a sign-in form's - and it is kept in a cookie of its
\ own, nowhere else: the form sends it back, and the two are compared (another site's page can do neither). It was a
\ session made and written for two weeks, for every request of anyone's that drew a form: a store filled from
\ outside. The cookie is the session's name and "-csrf": HttpOnly, SameSite=Lax - and, Secure, `__Host-` before it
\ (the browser then takes it from this host alone: no sibling site sets one for it).
-1 constant anon-dropped   \ (the slot's: signed in since - a token seen before that is no one's)
32 constant token-bytes-kept
: anon-cookie ( sess -- s len )   \ (a new string)
    {: s :}  s store>> secure>> if  s" __Host-"  else  s" "  then  s store>> cookie>> string  s" {s}{s}-csrf" format ;
: anon-attrs ( sess age -- s len )
    {: s age :}  age  s store>> secure>> if  s" ; Secure"  else  s" "  then  s" Path=/; HttpOnly; SameSite=Lax; Max-Age={}{s}" format ;
: token-shaped? ( a n -- flag )   \ as random-token makes one: base64url of so many bytes
    {: a n | b bn :}  a n base64> 0= if  false exit  then  to bn to b  bn token-bytes-kept =  b dispose ;
: anon-token ( sess -- a n true | false )   \ the visitor's, if the request brought one (or one was made for it)
    {: s :}
    s anon>> anon-dropped = if  false exit  then
    s anon>> ?dup if  string true exit  then
    s anon-cookie s req>> req-cookie 0= if  false exit  then  {: ta tn :}
    ta tn token-shaped? 0= if  false exit  then
    ta tn >string drop s swap >>anon drop  s anon>> string true ;
: new-anon-token ( sess -- a n )   \ one made, its cookie set (the answer's: before it is sent)
    {: s :}  random-token {: ta tn :}
    ta tn  s anon-cookie  s  s store>> max-age>> anon-attrs  s req>> set-cookie!
    ta tn >string drop s swap >>anon drop  s anon>> string ;
: drop-anon-token ( sess -- )   \ signed in: the visitor's token no one's, its cookie (if it had one) forgotten
    {: s :}  s anon-token if  2drop  s" "  s anon-cookie  s 0 anon-attrs  s req>> set-cookie!  then
    anon-dropped s swap >>anon drop ;
\ a session about to be written for the first time takes the visitor's token for its own: the forms drawn before
\ still answer
: adopt-anon-token ( sess -- )
    {: s :}  csrf-key string s data>> s-at if  drop exit  then
    s anon-token if  >string drop csrf-key string s data>> s-at!  then ;
\ what it holds written (a new id first if it has none): {"data": ..., "expires": ...}
: put ( json n sess -- )   \ (a session new to the store, or one read whose record moved on: written over)
    {: ja jn s :}  ja jn  s coll-of  s id>> string  s db-of  db-put 0= if  true db-error (abort")  then  s swap >>rev drop ;
: save ( sess -- )
    {: s | m :}
    s held>> if  s 2 >>held drop  exit  then   \ (inside session-update: one save, at its end)
    s id>> 0= if  s adopt-anon-token  s new-id  0 s swap >>rev drop  then
    s now s store>> max-age>> + >>expires drop
    <map> to m  s data>> s" data" m s-at!  s expires>> s" expires" m s-at!
    m >json {: ja jn :}
    s rev>> 0= if  ja jn s put
    else   \ (as read: its revision - another request's write since, written over; the record gone - signed out
           \  there - not brought back: this request's session ends with it)
        ja jn  s rev>>  s coll-of  s id>> string  s db-of  db-put-if if  s swap >>rev drop
        else
            s coll-of  s id>> string  s db-of  db-get-rev if  {: r :}  2drop  r s swap >>rev drop  ja jn s put
            else  0 s swap >>id drop  0 s swap >>rev drop  <map> s swap >>data drop  exit  then
        then
    then
    s sent>> 0=  s token>> and if  s token>> string s set-token  then ;   \ (its time moved on: the browser's too)
\ the request's session read from its cookie: the data it holds and when it ends (false: none, or ended)
: load ( sess -- )
    {: s | t tn v d e :}
    s store>> cookie>> string s req>> req-cookie 0= if  exit  then  to tn to t
    t tn id-of {: id :}
    s coll-of id string s db-of db-get-rev 0= if  exit  then
    {: ja jn rev :}  [: ja jn json> to v ;] catch if  exit  then
    v map? 0= if  exit  then
    s" expires" v s-at 0= if  exit  then  to e
    s" data" v s-at 0= if  exit  then  to d
    d map? 0= if  exit  then
    e now <= if  s coll-of id string s db-of db-delete drop  exit  then
    s id >>id drop  s d >>data drop  s e >>expires drop  rev s swap >>rev drop  t tn >string drop s swap >>token drop
    e now -  s store>> max-age>> refresh-share /  < if   \ (used: it lasts again - in the browser too: save sends it)
        s save
    then ;
PRIVATE>

\ the request's session (read once, kept for the request): one with nothing in it if it has none yet - written, and
\ its cookie set, the first time something is put in it
: session ( req store -- sess )
    {: r st :}
    attr-name string r req-attr if  exit  then
    st r 0 <map> 0 0 0 false 0 0 <req-session> {: s :}
    s load
    s attr-name string r req-attr!  s ;

: session@ ( key n sess -- v true | false )  data>> s-at ;   \ a value it holds (as json> gives it)
\ a value kept in it (a number, or an object json reads and writes: a string, a map ...): written now
: session! ( v key n sess -- )  {: v ka kn s :}  v ka kn s data>> s-at!  s save ;
: session-string! ( a n key n sess -- )  {: a n ka kn s :}  a n >string drop ka kn s session! ;
: session-forget ( key n sess -- )  {: ka kn s :}  ka kn s data>> s-delete-at  s id>> if  s save  then ;

\ several changes, one write: xt ( sess -- ) changes the session (session!, session-forget, log-in, flash!) and it is
\ saved once after - one record written, one cookie sent (each session! a write to the store's node, and log-in
\ after them another id: two Set-Cookie in one answer). xt failing: nothing written, its changes undone, the error
\ thrown on
: session-update ( xt sess -- )
    {: xt s :}  s data>> json-copy {: before :}  s 1 >>held drop
    [: s xt execute ;] catch {: e :}
    s held>> 2 = {: owed :}  s 0 >>held drop
    e if  s before >>data drop  e throw  then   \ (failed: what it changed undone here too, not only unwritten)
    owed if  s save  then ;
\ the user signed in: the session given a new id (the old one deleted), the user's id kept in it
: log-in ( user n sess -- )
    {: ua un s :}
    s id>> if  s coll-of s id>> string s db-of db-delete drop  0 s swap >>id drop  then
    csrf-key string s data>> s-delete-at   \ (a CSRF token someone saw before the sign-in: not this user's)
    s drop-anon-token
    ua un user-key string s session-string! ;
\ the user signed out: the session deleted, its cookie forgotten
: log-out ( sess -- )
    {: s :}
    s id>> if  s coll-of s id>> string s db-of db-delete drop  0 s swap >>id drop  then
    <map> s swap >>data drop
    s store>> cookie>> string s" /" s req>> expire-cookie! ;
: session-user ( sess -- user n true | false )   \ the user signed in, if one is
    user-key string rot session@ if  dup string? if  string true exit  then  drop  then  false ;

\ a message for the next page this session is shown - a form posted, then a redirect to a page that says "Saved"
\ (POST, redirect, GET): kept in the session till taken. A second before it is taken replaces the first
: flash! ( a n sess -- )  {: a n s :}  a n flash-key string s session-string! ;
\ the message flash! kept, taken: forgotten as it is read, so a page shows it once (a new string; false for none)
: flash ( sess -- s len true | false )
    {: s :}  flash-key string s session@ 0= if  false exit  then
    dup string? 0= if  drop false exit  then
    string >string {: m mn :}  flash-key string s session-forget  m mn true ;
\ a live page shown after a plain POST (an upload, answered by a redirect to it): the flash taken into its params as
\ "flash" - in its view's request: word, `r p sessions flash-into  true` - and its mount reads it there
: flash-into ( req params store -- )
    {: r p st :}  r st session flash if  >string drop  s" flash" p s-at!  then ;

<PRIVATE
32 constant pad-bytes
: xor-bytes ( a n b n -- s len )   \ a's bytes xor b's (as long as a)
    {: a n b bn :}  a n >string drop {: x :}  b bn >string drop {: k :}  x k seq-xor  dup length  x dispose  k dispose ;
: raw-token ( sess -- a n )   \ the session's CSRF token itself (made the first time)
    {: s :}
    csrf-key string s session@ if  string exit  then
    s id>> 0= if   \ (no session written yet - a visitor's: its token in a cookie, nothing written for it)
        s anon-token if  exit  then  s new-anon-token exit
    then
    random-token csrf-key string s session-string!
    csrf-key string s session@ drop string ;
\ the token a request's must be: the session's - or, no session written yet, the visitor's cookie's
: wanted-token ( sess -- a n true | false )
    {: s :}
    csrf-key string s session@ if  string true exit  then
    s id>> 0= if  s anon-token  else  false  then ;
\ a token as a form sent it: masked (a pad, then the token xor the pad) - the token itself; or as it is
: unmasked ( a n -- a' n' )
    {: a n :}  a n base64> 0= if  a n exit  then  {: b bn :}
    bn pad-bytes 2* <> if  a n exit  then
    b bn pad-bytes pad-bytes s-slice  b pad-bytes xor-bytes {: t tn :}  t tn >base64url  t dispose ;
PRIVATE>
\ the session's CSRF token, for a form to send back (a field "csrf" - an upload form's a part "csrf") or a script (a
\ header X-CSRF-Token): masked by a pad new each time (the same token, other bytes in every page - so a page's size
\ compressed tells nothing of it: BREACH)
: csrf-token ( sess -- a n )
    {: s :}  s raw-token base64> drop {: t tn :}
    pad-bytes random-bytes {: p pn :}
    t tn  p pn xor-bytes {: x xn :}   \ (the token xor the pad)
    [: p pn %s  x xn %s ;] build string {: m mn :}  m mn >base64url
    t dispose  p dispose  x dispose  m dispose ;
\ the request sent the session's CSRF token (compared all the way): a form's POST, a script's change
: csrf-ok? ( req sess -- flag )
    {: r s | ga gn :}
    s wanted-token 0= if  false exit  then  {: ta tn :}
    csrf-key string r form-param if  to gn to ga
    else csrf-key string r part-text if  to gn to ga   \ (a multipart form's: an upload's)
    else s" x-csrf-token" r req-header if  to gn to ga
    else  false exit  then then then
    ga gn unmasked ta tn same-bytes? ;

\ the sessions that have ended deleted: how many (a timer's, now and then)
: sweep-sessions ( store -- n )
    {: st | m ids k :}
    0  st coll>> string st db>> db-count  st coll>> string st db>> db-list  json> to m
    m keys to ids
    ids length 0 ?do
        i ids nth string {: ia in :}
        ia in m s-at drop {: v :}
        v map? if  s" expires" v s-at if  now <= if   \ (read again, deleted only at that revision: one used meanwhile stays)
            st coll>> string ia in st db>> db-get-rev if  {: ja jn rev :}  ja dispose
                rev st coll>> string ia in st db>> db-delete-if if  k 1+ to k  then
            then
        then  then  then
    loop
    ids list-free  m json-free   \ (outside a scratch region too: the collection read, let go)
    k ;

<PRIVATE
: signed-in ( req store -- continue? )
    {: r st :}
    r st session session-user if  2drop true exit  then
    s\" {\"error\":\"sign in first\"}" 401 r respond-json  false ;
: safe-method? ( req -- flag )
    req-method {: a n :}  a n s" GET" s=  a n s" HEAD" s= or  a n s" OPTIONS" s= or ;
: csrf-checked ( req store -- continue? )
    {: r st :}
    r safe-method? if  true exit  then
    r  r st session  csrf-ok? if  true exit  then
    s\" {\"error\":\"no CSRF token, or not this session's\"}" 403 r respond-json  false ;
PRIVATE>

\ requests to the paths under the prefix only for a user signed in: else answered 401 ({"error": ...}: an API's)
: require-user ( prefix n store router -- )  {: pa pn st rt :}  pa pn ['] signed-in st rt before-under-with ;
\ every POST, PUT, PATCH and DELETE only with the session's CSRF token (csrf-ok?): else answered 403
: require-csrf ( store router -- )  {: st rt :}  ['] csrf-checked st rt before-each-with ;
