\ http.sessions (basis/http/sessions): a session's cookie, what it holds kept in a jsondb, a new id on signing in,
\ none after signing out, its CSRF token; one ended, gone
IN: test-http-sessions
USING: tester actors accessors net system json jsondb crypto base64 http http.cookies http.sessions vocabs.webclient ;

: wipe ( dir n -- )
    {: a n :}  a n dir? 0= if  exit  then
    a n dir-list {: l :}  l length 0 ?do  a n s" /" s+  i l nth string s+  delete-file  loop  a n delete-file ;
s" jsondb-sessions-data" wipe
s" jsondb-sessions-data" db-open constant db
db <session-store> constant sessions

<router> constant site
: answer ( a n req -- )  200 swap respond ;
: put-v ( req -- )  {: r :}  s" v" r query-param drop  s" v" r sessions session session-string!  s" ok" r answer ;
: get-v ( req -- )  {: r :}  s" v" r sessions session session@ if  string  else  s" none"  then  r answer ;
: login ( req -- )  {: r :}  s" u" r query-param drop  r sessions session log-in  s" ok" r answer ;
: who ( req -- )  {: r :}  r sessions session session-user 0= if  s" nobody"  then  r answer ;
: logout ( req -- )  {: r :}  r sessions session log-out  s" ok" r answer ;
: csrf ( req -- )  {: r :}  r sessions session csrf-token r answer ;
: form ( req -- )  {: r :}  r  r sessions session  csrf-ok? if  s" ok" 200  else  s" no" 403  then  r respond ;
s" /put" ' put-v site on-get
s" /get" ' get-v site on-get
s" /login" ' login site on-get
s" /who" ' who site on-get
s" /logout" ' logout site on-get
s" /csrf" ' csrf site on-get
s" /form" ' form site on-post
\ (a sign-out elsewhere while this request runs: its record deleted under it, then this request writes)
: race ( req -- )  {: r :}  r sessions session {: ss :}
    s" sessions" ss id>> string db db-delete drop  s" later" s" v" ss session-string!  s" ok" r answer ;
s" /race" ' race site on-get
: saved ( req -- )  {: r :}  s" Saved." r sessions session flash!  s" /shown" 303 r redirect ;
: shown ( req -- )  {: r :}  r sessions session flash 0= if  s" no message"  then  r answer ;
s" /saved" ' saved site on-get
s" /shown" ' shown site on-get
: into-params ( req -- )  {: r :}  <map> {: p :}  r p sessions flash-into  s" flash" p json-text  r answer ;
s" /into" ' into-params site on-get
: three-and-in ( sess -- )   \ (a sign-in's writes: its roles, its name, where it goes - then the user)
    {: ss :}  s" admin" s" role" ss session-string!  s" Ann" s" name" ss session-string!  s" /" s" next" ss session-string!
    s" ann" ss log-in ;
: in-one ( req -- )  {: r :}  ['] three-and-in  r sessions session session-update  s" ok" r answer ;
: in-many ( req -- )  {: r :}  r sessions session three-and-in  s" ok" r answer ;
: failing-update ( req -- )
    {: r :}  [: [: {: ss :}  s" x" s" lost" ss session-string!  true abort" stop" ;] r sessions session session-update ;] catch drop
    s" lost" r sessions session session@ if  drop s" kept"  else  s" none"  then  r answer ;
s" /in-one" ' in-one site on-get   s" /in-many" ' in-many site on-get   s" /failing" ' failing-update site on-get
site 0 http-listen listener-port web-port !

\ ---- the client's side: the sid cookie an answer set, sent back ----
create jar 128 allot   variable jar-n
: keep-sid ( a n -- )   \ the sid an answer set, kept (none: the jar as it was)
    {: a n :}  a n s" Set-Cookie: sid=" s-find {: at :}
    at 0< if  exit  then
    a n at 16 + n at - 16 - s-slice {: va vn :}
    va vn s" ;" s-find {: semi :}  semi 0< if  vn to semi  then
    va jar semi move  semi jar-n ! ;
: sid ( -- a n )  jar jar-n @ ;
: with-sid ( path n -- a n )   \ a GET with the kept sid
    {: pa pn :}  sid s\" Cookie: sid={s}\r\n" format {: h hn :}  pa pn h hn get-with  h dispose ;
create old-sid 128 allot   variable old-n
: remember ( -- )  sid old-sid swap move  jar-n @ old-n ! ;
: with-old ( path n -- a n )
    {: pa pn :}  old-sid old-n @ s\" Cookie: sid={s}\r\n" format {: h hn :}  pa pn h hn get-with  h dispose ;

testing no session: nothing in it, no cookie set by a read
T{ s" /get" get  2dup body-of s" none" s=  -rot s" Set-Cookie" has? -> true false }T
testing a value put in it: written, its cookie set (HttpOnly, SameSite=Lax, Secure); read back by the cookie
T{ s" /put?v=hello" get  2dup keep-sid  s" Set-Cookie: sid=" has? -> true }T
T{ s" /put?v=x" get  s" HttpOnly; SameSite=Lax; Max-Age=1209600; Secure" has? -> true }T
T{ sid nip -> 43 }T
T{ s" /get" with-sid body-of s" hello" s= -> true }T
T{ s" /get" s\" Cookie: sid=forged\r\n" get-with body-of s" none" s= -> true }T
T{ s" sessions" db db-count -> 2 }T
testing kept by the token's hash: the database's id isn't the cookie
T{ s" sessions" sid db db-get -> false }T
T{ s" sessions" sid sha256 >base64url db db-get nip nip -> true }T
testing signing in: a new id (the old one gone), what it held kept; signing out: none
remember
T{ s" /login?u=7" with-sid  2dup keep-sid  s" Set-Cookie: sid=" has? -> true }T
T{ sid old-sid old-n @ s= -> false }T
T{ s" /who" with-sid body-of s" 7" s= -> true }T
T{ s" /who" with-old body-of s" nobody" s= -> true }T
T{ s" /get" with-sid body-of s" hello" s= -> true }T
T{ s" /logout" with-sid  s" Set-Cookie: sid=; Max-Age=0; Path=/" has? -> true }T
T{ s" /who" with-sid body-of s" nobody" s= -> true }T
testing a value put in a session it has: its cookie set again (its time moved on: the browser's too), the same sid
s" /put?v=one" get keep-sid  remember
T{ s" /put?v=two" with-sid  2dup keep-sid  s" Set-Cookie: sid=" has?  sid old-sid old-n @ s= -> true true }T
testing a session signed out by another request while this one runs: its write doesn't bring it back
T{ s" /race" with-sid body-of s" ok" s= -> true }T
testing a flash: kept for the next page (POST, redirect, GET), shown once, then gone
T{ s" /saved" get  2dup keep-sid  2dup status-of -rot s" Location: /shown" has? -> 303 true }T   \ (a new session)
T{ s" /shown" with-sid body-of s" Saved." s= -> true }T
T{ s" /shown" with-sid body-of s" no message" s= -> true }T   \ (taken: once)
T{ s" /shown" get body-of s" no message" s= -> true }T        \ (another visitor's: none)
T{ s" /saved" get  keep-sid  s" /into" with-sid body-of s" Saved." s=  s" /into" with-sid body-of nip -> true 0 }T   \ (flash-into: taken, once)
T{ s" /get" with-sid body-of s" none" s= -> true }T
testing session-update: several changes and a sign-in, one write - one Set-Cookie (one by one: two, the first deleted)
T{ s" /in-many" get  s" Set-Cookie: sid=" hits  s" /in-one" get  s" Set-Cookie: sid=" hits -> 2 1 }T
T{ s" /in-one" get  keep-sid  s" /who" with-sid body-of s" ann" s= -> true }T
T{ s" /failing" get body-of s" none" s= -> true }T   \ (its word failed: nothing written)
testing CSRF: the session's token sent back by a form or a header; a wrong one, or none, refused
s" /put?v=again" get keep-sid
create token 128 allot   variable token-n
: take-token ( -- )  s" /csrf" with-sid body-of {: a n :}  a token n move  n token-n ! ;
take-token
T{ token-n @ -> 86 }T   \ (masked: a pad and the token xor it)
create first-token 128 allot   token first-token 86 move
take-token
T{ token 86 first-token 86 s= -> false }T   \ (a new pad each time: other bytes, the same token)
: post-form ( field n -- a n )
    {: fa fn :}  fn 5 +  sid  fa fn
    s\" POST /form HTTP/1.1\r\nHost: t\r\nConnection: close\r\nContent-Type: application/x-www-form-urlencoded\r\nContent-Length: {}\r\nCookie: sid={s}\r\n\r\ncsrf={s}" format
    {: q qn :}  q qn fetch  q dispose ;
T{ token token-n @ post-form status-of -> 200 }T
T{ first-token 86 post-form status-of -> 200 }T
T{ s" wrong" post-form status-of -> 403 }T
: post-header ( -- a n )
    sid token token-n @
    s\" POST /form HTTP/1.1\r\nHost: t\r\nConnection: close\r\nContent-Length: 0\r\nCookie: sid={s}\r\nX-CSRF-Token: {s}\r\n\r\n" format
    {: q qn :}  q qn fetch  q dispose ;
T{ post-header status-of -> 200 }T
T{ s\" POST /form HTTP/1.1\r\nHost: t\r\nConnection: close\r\nContent-Length: 0\r\n\r\n" fetch status-of -> 403 }T
testing a session that has ended: not read (and deleted); the ended ones swept
: ended ( token n -- )   \ a session for the token that ended long ago
    sha256 >base64url {: ia in :}  s\" {\"data\":{\"v\":\"old\"},\"expires\":1}"  s" sessions" ia in db db-put 2drop ;
s" endedtoken" ended
T{ s" /get" s\" Cookie: sid=endedtoken\r\n" get-with body-of s" none" s= -> true }T
T{ s" sessions" s" endedtoken" sha256 >base64url db db-get -> false }T
s" ended1" ended  s" ended2" ended
T{ sessions sweep-sessions -> 2 }T
T{ s" sessions" s" ended1" sha256 >base64url db db-get -> false }T
T{ s" /get" with-sid body-of s" again" s= -> true }T   \ (a live one kept)
testing a session used with less than half its time left: it lasts again - its cookie set again too (else the browser
testing  drops it at its first Max-Age, however used)
: ending-soon ( token n -- )
    sha256 >base64url {: ia in :}  time-now 100 + s\" {{\"data\":{{\"v\":\"soon\"}},\"expires\":{}}}" format
    s" sessions" ia in db db-put 2drop ;
s" soontoken" ending-soon
T{ s" /get" s\" Cookie: sid=soontoken\r\n" get-with  2dup body-of s" soon" s=  -rot s" Set-Cookie: sid=soontoken;" has? -> true true }T

testing a store not Secure: its cookie without it
db <session-store> false >>secure constant plain-sessions
: plain ( req -- )  {: r :}  s" 1" s" v" r plain-sessions session session-string!  s" ok" r answer ;
s" /plain" ' plain site on-get
T{ s" /plain" get  2dup s" Max-Age=1209600" has?  -rot s" Secure" has? -> true false }T

testing a visitor with no session, shown a CSRF token (a sign-in form's): nothing written for it - the token is in a
testing  cookie of its own (__Host-sid-csrf), compared with what the form sends back
create anon 128 allot   variable anon-n   create anon-form 128 allot   variable anon-form-n
: keep-anon ( a n -- )   \ the visitor's cookie an answer set, kept (none: 0 bytes of it)
    {: a n :}  a n s" Set-Cookie: __Host-sid-csrf=" s-find {: at :}
    at 0< if  0 anon-n !  exit  then
    a n at 28 + n at - 28 - s-slice {: va vn :}
    va vn s" ;" s-find {: semi :}  semi 0< if  vn to semi  then
    va anon semi move  semi anon-n ! ;
: visit ( -- records sid-set? )   \ a form drawn for someone with no cookie at all: the records it added, a sid set?
    s" sessions" db db-count {: before :}
    s" /csrf" get {: a n :}  a n keep-anon  a n body-of {: ba bn :}  ba anon-form bn move  bn anon-form-n !
    s" sessions" db db-count before -  a n s" Set-Cookie: sid=" has? ;
T{ visit  anon-n @  anon-form-n @ -> 0 false 43 86 }T
T{ s" /csrf" get s" Path=/; HttpOnly; SameSite=Lax; Max-Age=1209600; Secure" has? -> true }T
: post-anon ( cookie n field n -- status )
    {: ca cn fa fn :}  fn 5 +  ca cn  fa fn
    s\" POST /form HTTP/1.1\r\nHost: t\r\nConnection: close\r\nContent-Type: application/x-www-form-urlencoded\r\nContent-Length: {}\r\nCookie: __Host-sid-csrf={s}\r\n\r\ncsrf={s}" format
    {: q qn :}  q qn fetch status-of  q dispose ;
T{ anon anon-n @  anon-form anon-form-n @  post-anon -> 200 }T
T{ s" 8sjiAvk503A1N4V431c7oiYArzsfBdsNCsP3WjuEY18"  anon-form anon-form-n @  post-anon -> 403 }T   \ (another's cookie)
T{ s" x"  anon-form anon-form-n @  post-anon -> 403 }T
T{ anon anon-n @  s" wrong"  post-anon -> 403 }T
testing ... the same token to a visitor who has the cookie (no cookie set again), and nothing written still
: again-with ( -- set-again? records )
    s" sessions" db db-count {: before :}
    anon anon-n @ s\" Cookie: __Host-sid-csrf={s}\r\n" format {: h hn :}  s" /csrf" h hn get-with {: a n :}  h dispose
    a n s" Set-Cookie" has?  a n body-of {: ba bn :}  ba anon-form bn move  bn anon-form-n !
    s" sessions" db db-count before - ;
T{ again-with -> false 0 }T
T{ anon anon-n @  anon-form anon-form-n @  post-anon -> 200 }T
testing ... its first value written: the session takes the visitor's token for its own (the form drawn before answers)
: first-write ( -- a n )   \ a value put by the visitor: the answer (its sid kept)
    anon anon-n @ s\" Cookie: __Host-sid-csrf={s}\r\n" format {: h hn :}  s" /put?v=cart" h hn get-with  h dispose  2dup keep-sid ;
T{ first-write s" Set-Cookie: sid=" has? -> true }T
T{ anon-form anon-form-n @ post-form status-of -> 200 }T   \ (by the sid alone now)
testing ... signing in: the visitor's token no one's, its cookie forgotten
: sign-in-with ( -- a n )
    sid  anon anon-n @  s\" Cookie: sid={s}; __Host-sid-csrf={s}\r\n" format {: h hn :}  s" /login?u=9" h hn get-with  h dispose  2dup keep-sid ;
T{ sign-in-with s" Set-Cookie: __Host-sid-csrf=; Path=/; HttpOnly; SameSite=Lax; Max-Age=0; Secure" has? -> true }T
T{ anon-form anon-form-n @ post-form status-of -> 403 }T
: post-both ( -- status )   \ the signed-in session's cookie, the visitor's old cookie and its form's token
    anon-form-n @ 5 +  sid  anon anon-n @  anon-form anon-form-n @
    s\" POST /form HTTP/1.1\r\nHost: t\r\nConnection: close\r\nContent-Type: application/x-www-form-urlencoded\r\nContent-Length: {}\r\nCookie: sid={s}; __Host-sid-csrf={s}\r\n\r\ncsrf={s}" format
    {: q qn :}  q qn fetch status-of  q dispose ;
T{ post-both -> 403 }T

testing require-user: paths under it only for a user signed in (401 else); require-csrf: changes only with the token
<router> constant members
: inside ( req -- )  {: r :}  s" inside" r answer ;
: change ( req -- )  {: r :}  s" changed" r answer ;
s" /login" ' login members on-get
s" /csrf" ' csrf members on-get
s" /members" ' inside members on-get
s" /change" ' change members on-post
s" /members" sessions members require-user
sessions members require-csrf
members 0 http-listen listener-port web-port !
T{ s" /members" get status-of -> 401 }T
T{ s" /login?u=9" get keep-sid  s" /members" with-sid body-of s" inside" s= -> true }T
take-token
: post-change ( field n -- status )
    {: fa fn :}  fn 5 +  sid  fa fn
    s\" POST /change HTTP/1.1\r\nHost: t\r\nConnection: close\r\nContent-Type: application/x-www-form-urlencoded\r\nContent-Length: {}\r\nCookie: sid={s}\r\n\r\ncsrf={s}" format
    {: q qn :}  q qn fetch status-of  q dispose ;
T{ token token-n @ post-change -> 200 }T
T{ s" nope" post-change -> 403 }T
: post-multipart ( field n -- status )   \ the token as an upload form's part
    {: fa fn | b :}  <bytes> to b
    s\" --B\r\nContent-Disposition: form-data; name=\"csrf\"\r\n\r\n" b b-append  fa fn b b-append
    s\" \r\n--B--\r\n" b b-append
    b b-length  sid
    s\" POST /change HTTP/1.1\r\nHost: t\r\nConnection: close\r\nContent-Type: multipart/form-data; boundary=B\r\nContent-Length: {}\r\nCookie: sid={s}\r\n\r\n" format
    {: h hn :}  h hn b b-data s+ {: q qn :}  q qn fetch status-of  q dispose  h dispose  b dispose ;
T{ token token-n @ post-multipart -> 200 }T
T{ s" nope" post-multipart -> 403 }T

test-summary
