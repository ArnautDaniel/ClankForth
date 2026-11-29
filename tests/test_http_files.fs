\ http.files (basis/http/files): a folder served, each file with its type and date; a 304; nothing outside it
IN: test-http-files
USING: tester actors net system calendar http http.files vocabs.webclient ;

[: 300000 0 do  i 251 mod %c  loop ;] build constant big-file   \ (300 KB, every byte there is in it)
: big ( -- a n )  big-file string ;
: setup ( -- )
    s" http-files-test" dir? 0= if  s" http-files-test" make-dir  then
    s" http-files-test/css" dir? 0= if  s" http-files-test/css" make-dir  then
    s" <h1>index</h1>" s" http-files-test/index.html" write-file
    s" body{}" s" http-files-test/css/site.css" write-file
    big s" http-files-test/big.bin" write-file
    s" secret" s" http-files-secret.txt" write-file
    s" http-files-test/.git" dir? 0= if  s" http-files-test/.git" make-dir  then
    s" [core]" s" http-files-test/.git/config" write-file  s" KEY=1" s" http-files-test/.env" write-file
    s" http-files-test/.well-known" dir? 0= if  s" http-files-test/.well-known" make-dir  then
    s" Contact: x" s" http-files-test/.well-known/security.txt" write-file ;
: cleanup ( -- )
    s" http-files-test/.git/config" delete-file  s" http-files-test/.git" delete-file  s" http-files-test/.env" delete-file
    s" http-files-test/.well-known/security.txt" delete-file  s" http-files-test/.well-known" delete-file
    s" http-files-test/css/site.css" delete-file  s" http-files-test/index.html" delete-file
    s" http-files-test/big.bin" delete-file
    s" http-files-test/css" delete-file  s" http-files-test" delete-file  s" http-files-secret.txt" delete-file ;
setup

<router> constant site
s" http-files-test" s" /static" site serve-files
: one-file ( req -- )  {: r :}  s" http-files-test/css/site.css" r respond-file ;
s" /one" ' one-file site on-get
site 0 http-listen listener-port web-port !

: modified-line ( -- s n )   \ an If-Modified-Since of the file's own date
    s" http-files-test/css/site.css" file-modified >http-date {: d dn :}
    d dn s\" If-Modified-Since: {s}\r\n" format  d dispose ;
: get-since ( path n -- a' n' )  modified-line {: m mn :}  m mn get-with  m dispose ;

testing a file of the folder: its bytes, its type by its name, its date
T{ s" /static/css/site.css" get  2dup status-of -rot body-of s" body{}" s= -> 200 true }T
T{ s" /static/css/site.css" get  s" Content-Type: text/css" has? -> true }T
T{ s" /static/css/site.css" get  s" Last-Modified: " has? -> true }T
testing a folder: its index.html
T{ s" /static/" get body-of s" <h1>index</h1>" s= -> true }T
T{ s" /static" get  s" Content-Type: text/html" has? -> true }T
testing none there: 404; nothing outside the folder, however it is asked for
T{ s" /static/nope.txt" get status-of -> 404 }T
: long-path-status ( -- status )   \ (a path longer than the system takes: no file's - it was a failed handler, a 500)
    [: s" /static/" %s  5000 0 do  [char] a %c  loop ;] build {: p :}  p string get status-of  p dispose ;
T{ long-path-status -> 404 }T
T{ s" /static/../http-files-secret.txt" get status-of -> 404 }T
T{ s" /static/%2e%2e/http-files-secret.txt" get status-of -> 404 }T
T{ s" /static/css/..%2f..%2fhttp-files-secret.txt" get status-of -> 404 }T
testing a hidden file or folder (.git, .env: a deploy's leavings) not served - but .well-known is
T{ s" /static/.git/config" get status-of  s" /static/.env" get status-of  s" /static/%2eenv" get status-of -> 404 404 404 }T
T{ s" /static/.well-known/security.txt" get status-of -> 200 }T
testing If-Modified-Since: 304 with no body when the browser's copy is as late; an older one gets the file
T{ s" /static/css/site.css" get-since  2dup status-of -rot body-of nip -> 304 0 }T
T{ s" /static/css/site.css" s\" If-Modified-Since: Sun, 06 Nov 1994 08:49:37 GMT\r\n" get-with status-of -> 200 }T
testing an ETag (its size and time); If-None-Match naming it, or *: 304 - it decides, not the date; another's: the file
: css-mt ( -- n )  s" http-files-test/css/site.css" file-modified ;
: css-tag ( -- s len )  css-mt s\" W/\"6-{}\"" format ;
: inm ( tag n -- a n )  s\" If-None-Match: {s}\r\n" format {: h hn :}  s" /static/css/site.css" h hn get-with  h dispose ;
T{ s" /static/css/site.css" get  css-tag s" ETag: " 2swap s+ has? -> true }T
T{ css-tag inm status-of  s" *" inm status-of  s\" W/\"1-2\"" inm status-of -> 304 304 200 }T
: inm-and-old-date ( -- status )   \ (the tag matches, the date is older than the file: the tag decides)
    css-tag s\" If-None-Match: {s}\r\nIf-Modified-Since: Thu, 01 Jan 1970 00:00:00 GMT\r\n" format {: h hn :}
    s" /static/css/site.css" h hn get-with status-of  h dispose ;
T{ inm-and-old-date -> 304 }T
testing asset-url: a served file's URL with its version (time and size), answered with a year's caching; a path no
testing  folder serves, or no file, or one reaching out of it: as it is
: versioned ( -- s len )  css-mt s" /static/css/site.css?v={}-6" format ;
T{ s" /static/css/site.css" asset-url versioned s= -> true }T
T{ s" /elsewhere/site.css" asset-url s" /elsewhere/site.css" s=  s" /static/none.css" asset-url s" /static/none.css" s= -> true true }T
T{ s" /static/../http-files-secret.txt" asset-url s" /static/../http-files-secret.txt" s= -> true }T
T{ versioned get  s" Cache-Control: public, max-age=31536000, immutable" has? -> true }T
T{ s" /static/css/site.css" get  s" immutable" has? -> false }T
testing respond-file in a handler; mime-type
T{ s" /one" get body-of s" body{}" s= -> true }T
T{ s" a/b.PNG" mime-type s" image/png" s= -> true }T
T{ s" README" mime-type s" application/octet-stream" s= -> true }T
T{ s" app.js" mime-type s" text/javascript; charset=utf-8" s= -> true }T

testing a file longer than http-file-whole-max: sent a piece at a time, as it is - its bytes, its length said, the
testing  connection kept for the request after
100000 to http-file-whole-max
T{ s" /static/big.bin" get  2dup status-of -rot body-of big s= -> 200 true }T
: big-head ( -- a n )  s" /static/big.bin" get  2dup s\" \r\n\r\n" s-find 0 swap s-slice ;
T{ big-head s" Content-Length: 300000" has?  big-head s" Accept-Ranges: bytes" has?  big-head s" Transfer-Encoding" has? -> true true false }T
T{ s\" GET /static/big.bin HTTP/1.1\r\nHost: t\r\n\r\nGET /static/css/site.css HTTP/1.1\r\nHost: t\r\nConnection: close\r\n\r\n" fetch
   2dup s" body{}" s-ends?  -rot nip 300000 > -> true true }T
T{ s\" HEAD /static/big.bin HTTP/1.1\r\nHost: t\r\nConnection: close\r\n\r\n" fetch
   2dup status-of -rot  2dup s" Content-Length: 300000" has? -rot  body-of nip -> 200 true 0 }T

testing a part of a file (Range): 206, the bytes asked for and where they are of how many - from a place to another,
testing  from a place on, its last so many, more than it has (what it has); none of it there: 416
: part-of ( range n -- a n )  s\" Range: {s}\r\n" format {: h hn :}  s" /static/big.bin" h hn get-with  h dispose ;
T{ s" bytes=0-9" part-of  2dup status-of -rot  2dup body-of big drop 10 s= -rot  s" Content-Range: bytes 0-9/300000" has? -> 206 true true }T
T{ s" bytes=100000-199999" part-of body-of  big 100000 100000 s-slice s= -> true }T   \ (more than a piece)
T{ s" bytes=250000-" part-of  2dup status-of -rot body-of  big 250000 50000 s-slice s= -> 206 true }T
T{ s" bytes=-100" part-of  2dup body-of big 299900 100 s-slice s= -rot  s" Content-Range: bytes 299900-299999/300000" has? -> true true }T
T{ s" bytes=299990-400000" part-of  2dup body-of nip -rot  s" Content-Range: bytes 299990-299999/300000" has? -> 10 true }T
T{ s" bytes=300000-" part-of  2dup status-of -rot  s" Content-Range: bytes */300000" has? -> 416 true }T
T{ s" bytes=-0" part-of status-of -> 416 }T
testing a number longer than any length: a place past the end of any file - its first there, none of it (416); its
testing  last there, to the end; its last so many, all of it. Each was a cell wrapped round to another place, or a 500
T{ s" bytes=9223372036854775808-" part-of status-of  s" bytes=99999999999999999999999-" part-of status-of -> 416 416 }T
T{ s" bytes=299990-99999999999999999999999" part-of  2dup status-of -rot body-of nip -> 206 10 }T
T{ s" bytes=-18446744073709551615" part-of  2dup status-of -rot  2dup body-of nip -rot  s" Content-Range: bytes 0-299999/300000" has? -> 206 300000 true }T
testing what isn't one range of bytes - last before first, several, lines - is passed over: the whole file
T{ s" bytes=5-2" part-of status-of  s" bytes=0-1,5-6" part-of status-of  s" lines=1-2" part-of status-of -> 200 200 200 }T
T{ s" bytes=x-9" part-of body-of nip -> 300000 }T
testing a part of a short file (read whole, asked whole)
T{ s" /static/css/site.css" s\" Range: bytes=1-3\r\n" get-with  2dup status-of -rot body-of s" ody" s= -> 206 true }T
testing If-Range: the part only of the file the client has a part of (by its date); another's, the whole file
: if-range-of ( date n -- a n )
    s\" If-Range: {s}\r\nRange: bytes=0-9\r\n" format {: h hn :}  s" /static/big.bin" h hn get-with  h dispose ;
: big-date ( -- s n )  s" http-files-test/big.bin" file-modified >http-date ;
T{ big-date if-range-of status-of  s" Sun, 06 Nov 1994 08:49:37 GMT" if-range-of  2dup status-of -rot body-of nip -> 206 200 300000 }T
T{ s\" \"an-etag\"" if-range-of status-of -> 200 }T   \ (an entity tag: none are given here)
testing If-Range of another file's date, the part asked for one this file doesn't have: the whole file, not a 416
T{ s" /static/big.bin" s\" If-Range: Sun, 06 Nov 1994 08:49:37 GMT\r\nRange: bytes=400000-\r\n" get-with  2dup status-of -rot body-of nip -> 200 300000 }T
testing read-file-part (system's): so many bytes from a place - fewer where the file ends, none past it
T{ s" http-files-test/css/site.css" 1 3 read-file-part s" ody" s= -> true }T
T{ s" http-files-test/css/site.css" 4 100 read-file-part s" {}" s=  s" http-files-test/css/site.css" 6 10 read-file-part nip
   s" http-files-test/css/site.css" 100 10 read-file-part nip -> true 0 0 }T
T{ [: s" http-files-test/nope" 0 10 read-file-part ;] catch 0<>  [: s" http-files-test/css/site.css" -1 10 read-file-part ;] catch 0<> -> true true }T

testing a client that ends its sending once it has asked (a request, then a half-close): answered all the same - a
testing  short file, read while the handler waits, and a long one sent a piece at a time; neither was
behaviour half-closer
    on net-connected ( conn -- )  {: c :}  sending b-data c net-write  c net-shut ;
    on net-received ( conn -- )  {: c :}  c net-input reply b-append  c net-input nip c net-consume ;
    on net-closed ( conn -- )  drop  1 closed ! ;
end-behaviour
half-closer -1 s" half-closer" spawn constant half-client
: half-get ( path n -- a n )   \ what comes for the path, asked by a client that shuts its sending
    s\" GET {s} HTTP/1.1\r\nHost: t\r\nConnection: close\r\n\r\n" format {: s n :}
    sending b-clear  s n sending b-append  s dispose  reply b-clear  0 closed !
    half-client enter  web-port @ connect-to drop  leave-actor  500 polls  reply b-data ;
T{ s" /static/css/site.css" half-get  2dup status-of -rot body-of s" body{}" s= -> 200 true }T
T{ s" /static/big.bin" half-get  2dup status-of -rot body-of big s= -> 200 true }T

testing a client gone with most of a long file not yet sent (a download given up): its connection let go - it was
testing  kept, and tried again every round for ever. Seen where the system shows a process's open files; the
testing  client a process of its own, ended with the file still coming
: files-seen? ( -- flag )  s" /proc/self/fd" dir? ;
: open-count ( -- n )  s" /proc/self/fd" dir-list {: l :}  l length  l dispose ;
: long-file ( -- )  60 0 do  big s" http-files-test/long.bin" append-file  loop ;   \ (18 MB: more than a socket holds)
: leaver ( -- a n )   \ a client's program: the file asked for, a little of it read, the process ended
    s\" USING: actors net system ;\nbehaviour leaver\n  on net-connected ( conn -- )  s\\\" GET /static/long.bin HTTP/1.1\\r\\nHost: t\\r\\n\\r\\n\" rot net-write ;\n  on net-received ( conn -- )  net-input nip 100000 > if  0 exit-with  then ;\n  on net-closed ( conn -- )  drop  1 exit-with ;\nend-behaviour\nleaver -1 s\" leaver\" spawn enter  s\" 127.0.0.1\" 0 args nth string string>number drop connect drop  leave-actor\nserve\n" ;
\ (this program run again as the client - found by the shell, whose parent this is. Waited for by what is open
\ here, and the clock: its connection come - one more open than `base` - and gone again, or five seconds. So many
\ rounds were waited once: a client slower to start than they took was still there when the count was made.)
: leaves-early ( base -- )
    {: base | came deadline :}  ms-now 5000 + to deadline
    web-port @ s" $(readlink /proc/$PPID/exe) http-files-test/leave.fs -- {} > /dev/null 2>&1 &" format shell drop
    begin
        10 net-poll drop  deliver
        open-count base > if  true to came  then
        came  open-count base =  and   ms-now deadline >  or
    until ;
: settled ( -- )   \ what the tests above left closing, gone: the count the same for a quarter of a second
    {: | was since :}  open-count to was  ms-now to since
    500 0 do
        10 net-poll drop  deliver
        open-count was <> if  open-count to was  ms-now to since  then
        ms-now since - 250 > if  leave  then
    loop ;
: none-kept? ( -- flag )
    files-seen? 0= if  true exit  then
    leaver s" http-files-test/leave.fs" write-file
    settled  open-count {: base :}
    5 0 do  base leaves-early  loop
    open-count base =  dup 0= if  cr ." (open before: " base . ." after: " open-count . ." )"  then
    s" http-files-test/leave.fs" delete-file ;
long-file
T{ none-kept? -> true }T

testing a file put in the place of one being sent (a deploy's rename): the answer ends there, short of the length
testing  it said - it went on, the start of the old file and the end of the new as one, nothing said
shared-variable stalled   shared-variable taken   shared-variable stall-conn
behaviour staller   \ a client that takes nothing while it is stalled
    on net-connected ( conn -- )  {: c :}  c stall-conn !  65536 c net-input-max!  sending b-data c net-write ;
    on net-received ( conn -- )  {: c :}  stalled @ if  exit  then  c net-input nip  dup taken +!  c net-consume ;
    on net-closed ( conn -- )  drop  1 closed ! ;
end-behaviour
staller -1 s" staller" spawn constant stall-client
: go-on ( -- )   \ the client takes again: what it held, then what comes
    false stalled !  stall-client enter  stall-conn @ net-input nip  dup taken +!  stall-conn @ net-consume  leave-actor ;
: longer-file ( -- )  61 0 do  big s" http-files-test/new.bin" append-file  loop ;
: swapped ( -- taken )   \ the long file asked for, another put in its place with most of it still to go
    true stalled !  0 taken !  0 closed !
    sending b-clear  s\" GET /static/long.bin HTTP/1.1\r\nHost: t\r\nConnection: close\r\n\r\n" sending b-append
    stall-client enter  web-port @ connect-to drop  leave-actor
    50 0 do  10 net-poll drop  deliver  loop
    longer-file  s" http-files-test/new.bin" s" http-files-test/long.bin" rename-file
    go-on  3000 0 do  10 net-poll drop  deliver  closed @ if  leave  then  loop  taken @ ;
T{ swapped  dup 0>  swap 18000000 < -> true true }T
s" http-files-test/long.bin" delete-file
1048576 to http-file-whole-max

cleanup
test-summary
