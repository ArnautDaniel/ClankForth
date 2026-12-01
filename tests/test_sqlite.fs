\ sqlite (basis/sqlite): SQLite built in - values in and out as their kinds, parameters by name, several statements
\ all or none, transactions, a lock another holds waited out by the clock (never on a worker), databases in files
\ and in memory; asked from handlers (each request a job) and at the prompt
IN: test-sqlite
USING: tester actors system json accessors sqlite ;

testing the version built in
T{ sqlite-version s" 3.54.1" s= -> true }T

s" :memory:" sqlite-open constant db
: q ( sql n -- rows )  0 db sqlite-query ;
: ex ( sql n -- n )  0 db sqlite-exec ;
: params ( json n -- map )  json> ;
: one-json ( sql n params -- s len )  db sqlite-one {: r :}  r >json  r json-free ;

: rows-n ( rows -- n )  {: r :}  r length  r json-free ;
: number-of ( sql n name n -- x )   \ a column of the first row: a number
    {: a n ca cn :}  a n 0 db sqlite-one {: r :}  ca cn r s-at drop  r json-free ;

testing tables made, rows put in: the rows changed (-1 when no statement writes; 0 for one that writes none)
T{ s" CREATE TABLE t (id INTEGER PRIMARY KEY, name TEXT NOT NULL, x REAL, b BLOB, n INTEGER)" ex -> 0 }T
T{ s" INSERT INTO t (name) VALUES ('ann'), ('bob')" ex -> 2 }T
T{ s" SELECT 1" ex -> -1 }T
T{ s" UPDATE t SET n = 1 WHERE name = 'nobody'" ex -> 0 }T
T{ s" UPDATE t SET n = 1" ex -> 2 }T

testing values read as their kinds: whole numbers, json-floats, strings, bytes, json-null
T{ s" SELECT 7 AS i, 2.5 AS f, 'hi' AS s, x'00ff' AS b, NULL AS z" 0 one-json
   s\" {\"i\":7,\"f\":2.5,\"s\":\"hi\",\"b\":\"0x00ff\",\"z\":null}" s= -> true }T
T{ s" SELECT -9223372036854775808 AS v" s" v" number-of -> -9223372036854775807 1- }T
T{ s" SELECT 9223372036854775807 AS v" s" v" number-of -> 9223372036854775807 }T
\ (a number that would pass for an object's reference: a float, as JSON's reading has it)
T{ s" SELECT 5000000000000000000 AS big" 0 one-json s\" {\"big\":5e+18}" s= -> true }T
T{ s" SELECT * FROM t WHERE 0" q rows-n -> 0 }T

testing parameters by name (: @ $), each kind; true and false as 1 and 0
T{ s" SELECT :a AS a, @b AS b, $c AS c" s\" {\"a\":1,\"b\":\"two\",\"c\":3.5}" params one-json
   s\" {\"a\":1,\"b\":\"two\",\"c\":3.5}" s= -> true }T
T{ s" SELECT :t AS t, :f AS f, :z AS z" s\" {\"t\":true,\"f\":false,\"z\":null}" params one-json
   s\" {\"t\":1,\"f\":0,\"z\":null}" s= -> true }T
: blob-back ( -- flag )   \ bytes in a BLOB, out as bytes
    <bytes> {: bs :}  s" abc" bs b-append  <map> {: m :}  bs s" v" m s-at!
    s" SELECT :v AS v, typeof(:v) AS k" m db sqlite-one {: r :}
    s" v" r s-at drop b-length 3 =  s" k" r s-at drop string s" blob" s= and  r json-free  m dispose  bs dispose ;
T{ blob-back -> true }T
: empty-blob ( -- flag )   \ an empty byte buffer: a blob still (X''), not text
    <bytes> {: bs :}  <map> {: m :}  bs s" v" m s-at!
    s" SELECT typeof(:v) AS k" m db sqlite-one {: r :}  s" k" r s-at drop string s" blob" s=  r json-free  m dispose  bs dispose ;
T{ empty-blob -> true }T
T{ [: s" SELECT 1" list db sqlite-query ;] catch  error-message s" a map of names" s-find 0> -> -1 true }T
T{ [: s" SELECT :nope" 0 db sqlite-query ;] catch  error-message s" sqlite: no value given for the parameter :nope" s= -> -1 true }T
T{ [: s" SELECT ?" 0 db sqlite-query ;] catch  error-message s" ? has none" s-find 0> -> -1 true }T
T{ [: s" SELECT :m" s\" {\"m\":{\"a\":1}}" params db sqlite-query ;] catch  error-message s" not a map" s-find 0> -> -1 true }T
testing a list as a parameter: bound as its JSON text, its items read back by json_each (R26-1)
T{ s" SELECT count(*) AS n FROM t WHERE name IN (SELECT value FROM json_each(:names))"
   s\" {\"names\":[\"ann\",\"zed\",\"bob\"]}" params one-json  s\" {\"n\":2}" s= -> true }T
T{ s" SELECT :l AS l" s\" {\"l\":[1,\"a\"]}" params one-json  s\" {\"l\":\"[1,\\\"a\\\"]\"}" s= -> true }T

testing errors thrown, SQLite's text
T{ [: s" SELECT * FROM missing" q ;] catch  error-message s" sqlite: no such table: missing" s= -> -1 true }T
T{ [: s" INSERT INTO t (name) VALUES (NULL)" ex ;] catch  error-message s" NOT NULL" s-find 0> -> -1 true }T

testing several statements: the last rows given; all or none (one failing undoes those before)
T{ s" INSERT INTO t (name) VALUES ('cy'); SELECT name FROM t ORDER BY id" q rows-n -> 3 }T
T{ [: s" INSERT INTO t (name) VALUES ('dee'); INSERT INTO t (name) VALUES (NULL)" ex ;] catch -> -1 }T
T{ s" SELECT count(*) AS n FROM t" 0 one-json s\" {\"n\":3}" s= -> true }T
\ (a BEGIN of the text's own is ended: the connection goes back to the pool in no transaction)
T{ [: s" BEGIN" ex ;] catch -> -1 0 }T
T{ s" INSERT INTO t (name) VALUES ('eve')" ex -> 1 }T
T{ s" DELETE FROM t WHERE name = 'eve'" ex -> 1 }T

testing a transaction: committed as it ends, rolled back as it throws (the error thrown on)
: add-fay ( tx -- )  {: tx :}  s" INSERT INTO t (name) VALUES ('fay')" 0 tx sqlite-exec drop ;
T{ ' add-fay db sqlite-transaction -> }T
T{ s" SELECT count(*) AS n FROM t" 0 one-json s\" {\"n\":4}" s= -> true }T
: none-inside ( tx -- )   \ (what it changed, seen inside it)
    {: tx :}  s" DELETE FROM t" 0 tx sqlite-exec drop
    s" SELECT count(*) AS n FROM t" 0 tx sqlite-one  s" n" rot s-at drop 0<> abort" rows left, inside" ;
T{ ' none-inside db sqlite-transaction -> }T
s" INSERT INTO t (name) VALUES ('ann'), ('bob'), ('cy')" ex drop
: changed-mind ( tx -- )  {: tx :}  s" DELETE FROM t" 0 tx sqlite-exec drop  true s" changed my mind" (abort") ;
T{ [: ['] changed-mind db sqlite-transaction ;] catch 0<>   \ (thrown on: its text)
   error-message s" changed my mind" s= -> true true }T
T{ s" SELECT count(*) AS n FROM t" 0 one-json s\" {\"n\":3}" s= -> true }T
: add-gus ( tx -- id )  {: tx :}  s" INSERT INTO t (name) VALUES ('gus') RETURNING id" 0 tx sqlite-one  s" id" rot s-at drop ;
T{ ' add-gus db sqlite-transaction> -> 4 }T
testing a session used after its transaction ended: told so
variable kept
T{ [: clone rescue-all kept ! ;] db sqlite-transaction -> }T   \ (a copy: as one sent to another actor)
T{ [: s" SELECT 1" 0 kept @ sqlite-query ;] catch  error-message s" the transaction is over" s-find 0> -> -1 true }T

testing a transaction idle past its time (its actor gone): rolled back, its lock let go
: abandoned ( -- )   \ a transaction begun and never ended - as an actor killed in it leaves one
    s" " 0 db handle>> 0 1 json-null json-true json-false json-float ['] <json-float> (sqlite-run) drop  swap dispose
    db <sqlite-session> kept !  s" INSERT INTO t (name) VALUES ('ghost')" 0 kept @ sqlite-exec drop ;
\ ((sqlite-run)'s op 1: a begin, its session's handle in place of changes)
50 db sqlite-session-idle-ms!
abandoned
100 sleep-ms
T{ s" INSERT INTO t (name) VALUES ('hal')" ex -> 1 }T   \ (the write lock had: the ghost's transaction gone)
T{ s" SELECT count(*) AS n FROM t WHERE name = 'ghost'" 0 one-json s\" {\"n\":0}" s= -> true }T
T{ [: s" SELECT 1" 0 kept @ sqlite-query ;] catch  error-message s" the transaction is over" s-find 0> -> -1 true }T
10000 db sqlite-session-idle-ms!

\ ---- from handlers: each request a job, the actor waiting, the node's others going on ----
message work ( xt -- )
variable result   variable worked
behaviour worker  on work ( xt -- )  execute result !  true worked ! ;  end-behaviour
worker -1 s" worker" spawn constant w
: settle ( -- )   \ (till its handler is over - a long answer's objects let go too, giving way as they go)
    5000 0 do  deliver  worked @  w busy? 0= and if  leave  then  1 sleep-ms  loop ;
: run ( xt -- x )  false worked !  w send work  settle  result @ ;

testing a query in a handler
: counted ( -- n )  s" SELECT count(*) AS n FROM t" 0 db sqlite-one  s" n" rot s-at drop ;
T{ ' counted run -> 5 }T
: in-tx ( -- n )  [: {: tx :}  s" UPDATE t SET n = 2" 0 tx sqlite-exec ;] db sqlite-transaction> ;
T{ ' in-tx run -> 5 }T

testing a lock held: a writer kept out waits by the clock - the holder's requests (on the workers) going on meanwhile
message hold ( ms -- )
variable holding   \ (the holder's first write done: the write lock its - what the writer below is sent after)
behaviour holder  on hold ( ms -- )  {: ms :}
    [: {: tx :}  s" UPDATE t SET n = 3" 0 tx sqlite-exec drop  true holding !
        ms sleep-ms  s" UPDATE t SET n = 4" 0 tx sqlite-exec drop ;]
    db sqlite-transaction ;  end-behaviour
holder -1 s" holder" spawn constant h
\ the holder sent its hold, and the lock taken - not a turn or two later and hoped (its write is a worker's job: on a
\ slow machine the writer's could reach SQLite first, find no lock, and the test read nothing)
: hold-taken ( ms -- )  0 holding !  h send hold  5000 0 do  deliver  holding @ if  leave  then  1 sleep-ms  loop ;
message write ( -- )
variable wrote   variable write-took
behaviour writer  on write ( -- )  ms-now {: t0 :}  s" UPDATE t SET n = 5" 0 db sqlite-exec wrote !  ms-now t0 - write-took ! ;  end-behaviour
writer -1 s" writer" spawn constant wr
: until-wrote ( -- )  5000 0 do  deliver  wrote @ if  leave  then  1 sleep-ms  loop ;
0 wrote !  300 hold-taken  wr send write  until-wrote
T{ wrote @  write-took @ 200 > -> 5 true }T
T{ s" SELECT count(*) AS n FROM t WHERE n = 5" 0 one-json s\" {\"n\":5}" s= -> true }T   \ (after the holder's 4)
testing ... held longer than sqlite-busy-ms: the database is locked
variable failed
behaviour impatient  on write ( -- )
    [: s" UPDATE t SET n = 6" 0 db sqlite-exec drop ;] catch if  error-message >string drop rescue-all failed !  then  true wrote ! ;
end-behaviour
impatient -1 s" impatient" spawn constant imp
100 to sqlite-busy-ms
0 failed !  0 wrote !  600 hold-taken  imp send write  until-wrote
T{ failed @ string s" sqlite: the database is locked (busy for 100 ms)" s= -> true }T
5000 to sqlite-busy-ms
1000 sleep-ms  deliver   \ (the holder done)

testing an actor killed in its transaction: rolled back as its task is let go - its write lock let go at once,
testing  not after the idle time
60000 db sqlite-session-idle-ms!
message begin-and-wait ( -- )
variable began
behaviour doomed-writer  on begin-and-wait ( -- )
    [: {: tx :}  s" INSERT INTO t (name) VALUES ('doomed')" 0 tx sqlite-exec drop  true began !  100000 sleep-ms ;]
    db sqlite-transaction ;  end-behaviour
doomed-writer -1 s" doomed" spawn constant doomed
: until-began ( -- )  5000 0 do  deliver  began @ if  leave  then  1 sleep-ms  loop ;
: kept-out-ms ( -- ms )   \ a write at the prompt: how long it was kept out
    ms-now  s" INSERT INTO t (name) VALUES ('after')" ex drop  ms-now swap - ;
false began !  doomed send begin-and-wait  until-began
T{ began @ -> true }T
doomed kill  deliver
T{ kept-out-ms 1000 < -> true }T
T{ s" SELECT count(*) AS n FROM t WHERE name = 'doomed'" 0 one-json s\" {\"n\":0}" s= -> true }T
testing ... and one whose request was running as it was killed: rolled back as that request ends
message slow-in-tx ( -- )
behaviour slow-writer  on slow-in-tx ( -- )
    [: {: tx :}  true began !  s" INSERT INTO t (name) SELECT 'slow' FROM (WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM c WHERE x < 300000) SELECT x FROM c) LIMIT 1" 0 tx sqlite-exec drop
       100000 sleep-ms ;] db sqlite-transaction ;  end-behaviour
slow-writer -1 s" slow" spawn constant slow
false began !  slow send slow-in-tx  until-began  slow kill  deliver
T{ kept-out-ms 2000 < -> true }T
T{ s" SELECT count(*) AS n FROM t WHERE name = 'slow'" 0 one-json s\" {\"n\":0}" s= -> true }T
testing ... and many transactions ended in one task first: each one's end given back, the last killed still let go
message many-then-wait ( -- )
behaviour many-writer  on many-then-wait ( -- )
    20 0 do  [: {: tx :}  s" UPDATE t SET n = 8 WHERE 0" 0 tx sqlite-exec drop ;] db sqlite-transaction  loop
    [: {: tx :}  s" INSERT INTO t (name) VALUES ('many')" 0 tx sqlite-exec drop  true began !  100000 sleep-ms ;]
    db sqlite-transaction ;  end-behaviour
many-writer -1 s" many" spawn constant many
false began !  many send many-then-wait  until-began  many kill  deliver
T{ kept-out-ms 1000 < -> true }T
s" DELETE FROM t WHERE name = 'after'" ex drop
10000 db sqlite-session-idle-ms!

testing many askers at once, each its own connection (up to the database's 32), every answer right
message ask ( i -- )
variable answers   variable answered
behaviour asker  on ask ( i -- )  {: i :}  <map> {: m :}  i s" i" m s-at!
    s" SELECT :i * 2 AS v" m db sqlite-one  s" v" rot s-at drop  answers +!  1 answered +! ;  end-behaviour
0 answers !  0 answered !
: askers ( -- )  40 0 do  asker -1 s" asker" spawn  i swap send ask  loop ;
askers
: until-answered ( -- )  5000 0 do  deliver  answered @ 40 = if  leave  then  1 sleep-ms  loop ;
until-answered
T{ answered @  answers @ -> 40 1560 }T

testing a limit on a database's connections: more askers than it wait their turn, every answer right
s" :memory:" sqlite-open constant ldb
2 ldb sqlite-connections!
variable most-open
behaviour limited-asker  on ask ( i -- )  {: i :}  <map> {: m :}  i s" i" m s-at!
    s" SELECT :i * 2 AS v" m ldb sqlite-one  s" v" rot s-at drop  answers +!
    [: ldb sqlite-connections most-open @ max most-open ! ;] atomically  1 answered +! ;  end-behaviour
: limited-askers ( -- )  40 0 do  limited-asker -1 s" limited-asker" spawn  i swap send ask  loop ;
0 answers !  0 answered !  0 most-open !
limited-askers  until-answered
T{ answered @  answers @  most-open @ 2 <= -> 40 1560 true }T
testing ... raised, and lowered: those over it closed as they come back
8 ldb sqlite-connections!
0 answers !  0 answered !  0 most-open !  limited-askers  until-answered
T{ answered @  most-open @ 8 <= -> 40 true }T
1 ldb sqlite-connections!
T{ s" SELECT 1 AS v" 0 ldb sqlite-one json-free  ldb sqlite-connections -> 1 }T
T{ [: 0 ldb sqlite-connections! ;] catch  error-message s" 1 to 128" s-find 0> -> -1 true }T
T{ [: 129 ldb sqlite-connections! ;] catch -> -1 }T
ldb sqlite-close

testing a long answer made into maps (giving way as it goes): every row there
: long ( -- n )  s" WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM c WHERE x < 20000) SELECT x FROM c" 0 db sqlite-query
    {: r :}  r length  r last s" x" rot s-at drop  + ;
T{ ' long run -> 40000 }T

testing a database in a file: WAL, its rows there when it is opened again; closed, its handle names nothing
: path ( -- a n )  s" clankforth-sqlite-test.db" ;
: wipe ( -- )  path file-exists? if  path delete-file  then
    path s" -wal" s+ 2dup file-exists? if  delete-file  else  2drop  then
    path s" -shm" s+ 2dup file-exists? if  delete-file  else  2drop  then ;
wipe
path sqlite-open constant fdb
T{ s" PRAGMA journal_mode" 0 fdb sqlite-one >json s\" {\"journal_mode\":\"wal\"}" s= -> true }T
T{ s" CREATE TABLE k (v TEXT); INSERT INTO k VALUES ('kept')" 0 fdb sqlite-exec -> 1 }T
fdb sqlite-close
T{ [: s" SELECT 1" 0 fdb sqlite-query ;] catch  error-message s" sqlite: the database is closed" s= -> -1 true }T
path sqlite-open constant fdb2
T{ s" SELECT v FROM k" 0 fdb2 sqlite-one >json s\" {\"v\":\"kept\"}" s= -> true }T
testing the same file opened twice: two pools, each seeing the other's commits - and reading beside its open write
path sqlite-open constant fdb3
T{ s" INSERT INTO k VALUES ('again')" 0 fdb3 sqlite-exec -> 1 }T
: read-beside ( tx -- n )   \ fdb2 reads while fdb3's transaction holds a write
    {: tx :}  s" INSERT INTO k VALUES ('not yet')" 0 tx sqlite-exec drop
    s" SELECT count(*) AS n FROM k" 0 fdb2 sqlite-one  s" n" rot s-at drop ;
T{ ' read-beside fdb3 sqlite-transaction> -> 2 }T
T{ s" SELECT count(*) AS n FROM k" 0 fdb2 sqlite-one  s" n" rot s-at drop -> 3 }T
fdb3 sqlite-close
fdb2 sqlite-close
wipe
testing what isn't a database: said as it is opened
s" not a database, just text, long enough to be read as a header and refused by SQLite's check" path write-file
T{ [: path sqlite-open ;] catch  error-message s" not a database" s-find 0> -> -1 true }T
wipe

testing an in-memory URI: refused - each connection of the pool would have a database of its own
T{ [: s" file::memory:" sqlite-open ;] catch  error-message s" say :memory:" s-find 0> -> -1 true }T
T{ [: s" file:x?mode=memory" sqlite-open ;] catch -> -1 }T

testing two in-memory databases: each its own
s" :memory:" sqlite-open constant db2
T{ [: s" SELECT * FROM t" 0 db2 sqlite-query ;] catch -> -1 }T
db2 sqlite-close

testing nothing left of the requests: objects as they were (what they gave let go)
: requests ( -- )
    s" SELECT * FROM t" q json-free  s" UPDATE t SET n = 7" ex drop  ['] add-fay db sqlite-transaction
    s" SELECT :a AS a" s\" {\"a\":\"text\"}" params {: p :}  p db sqlite-one json-free  p json-free
    [: s" SELECT * FROM missing" q ;] catch drop  [: ['] changed-mind db sqlite-transaction ;] catch dispose   \ (the error's text: the catcher's)
    s" SELECT 1 WHERE 0" 0 db sqlite-one drop
    s" SELECT value FROM json_each(:l)" s\" {\"l\":[1,2]}" params {: l :}  l db sqlite-query json-free
    [: s" SELECT :l, :nope" l db sqlite-query ;] catch drop  l json-free ;   \ (a list's JSON text let go, thrown or not)
requests   \ (once first: what a first use makes for good - a word's compiled text)
T{ objects  requests  objects swap - -> 0 }T
db sqlite-close

test-summary
