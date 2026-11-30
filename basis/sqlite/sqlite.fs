\ sqlite.fs - SQLite (3.54.1, built in) from actors: a database is a file (or one in memory), its connections a pool
\ the process shares - every node's actors may use one db - and each request a job on a worker thread, the actor
\ that asked waiting meanwhile, its node running the others. Rows are maps, as `sql`'s are. docs/sqlite.md.
\
\   s" app.db" sqlite-open constant db
\   s" CREATE TABLE IF NOT EXISTS tasks (id INTEGER PRIMARY KEY, title TEXT, done INTEGER)" 0 db sqlite-exec drop
\   ... in a handler:
\   s" SELECT id, title FROM tasks WHERE done = :done" s\" {\"done\":0}" json> db sqlite-query  ( -- rows )
\   s" INSERT INTO tasks (title, done) VALUES (:t, 0) RETURNING id" params db sqlite-one  ( -- row|0 )
\   [: {: tx :} ... tx sqlite-exec ... ;] db sqlite-transaction
\
\ A lock another holds (a writer's) isn't waited on by a worker: the request is undone and asked again after a
\ pause that doubles, 1 ms up to 50, for as long as `sqlite-busy-ms` - then "the database is locked".
IN: sqlite
USING: system json accessors ;

5000 value sqlite-busy-ms   \ a request kept from the database by another's lock this long fails

\ a database open (`sqlite-open`'s), or its connection kept for a transaction (`sqlite-transaction` gives its xt one)
TUPLE: sqlite-db  handle path ;
TUPLE: sqlite-session  handle db ;

<PRIVATE
0 constant op-run   1 constant op-begin   2 constant op-commit   3 constant op-rollback
50 constant pause-max-ms   \ (the longest pause between tries: a lock held for a moment is seen soon)
: handles ( db -- handle session )   \ a db's handle, and its session's (0: none)
    {: db :}  db sqlite-session instance? if  db db>> handle>> db handle>>  else  db handle>> 0  then ;
: try ( sql n params handle session op -- rows changes busy? )
    json-null json-true json-false json-float ['] <json-float> (sqlite-run) ;
: locked ( -- )  true sqlite-busy-ms s" sqlite: the database is locked (busy for {} ms)" format (abort") ;
\ a request, asked again while it is busy: its rows (a list of maps) and the rows it changed
: (request) ( sql n params db op -- rows changes )
    {: a n p db op | waited :}  1 {: pause :}
    db handles {: h s :}
    begin  a n p h s op try  while
        2drop  waited sqlite-busy-ms >= if  locked  then
        pause sleep-ms  waited pause + to waited  pause 2* pause-max-ms min to pause
    repeat ;
: as-thrown ( code -- x )   \ what a catch gave, to throw on: an error (-1) as its text
    dup -1 = if  drop  error-message >string drop  then ;
: rethrow ( code -- )   \ what a catch gave thrown on (an error, -1: its message again - `-1 throw` would say "thrown: -1")
    dup -1 = if  drop  true error-message (abort")  else  throw  then ;
: lists? ( params -- flag )   \ a list among its values
    {: p | any :}  p map? 0= if  false exit  then  p [: nip list? if  true to any  then ;] map-each  any ;
\ the parameters with each list's value as its JSON text - `IN (SELECT value FROM json_each(:ids))` reads it back
\ (a new map when one is a list: the caller's as it was)
: lists-as-json ( params -- params' )
    {: p | q :}  p lists? 0= if  p exit  then
    <map> to q  p [: {: k v :}  v list? if  v >json drop  else  v  then  k q at! ;] map-each  q ;
: lists-let-go ( params' params -- )   \ what lists-as-json made, freed (the caller's values left as they are)
    {: q p :}  q p = if  exit  then
    p [: {: k v :}  v list? if  k q at drop dispose  then ;] map-each  q dispose ;
: request ( sql n params db op -- rows changes )
    {: a n p db op :}  p lists-as-json {: q :}
    a n q db op ['] (request) 5 catch-n ?dup if  q p lists-let-go  rethrow  then
    q p lists-let-go ;
: op ( db op -- n )   \ a session's begin (its handle), commit, rollback
    {: db op :}  s" " 0 db op request  swap dispose ;
PRIVATE>

\ a database: a file's name (made if it isn't there; its journal WAL - readers beside a writer), a URI
\ ("file:data.db?mode=ro"), or ":memory:" (or "") - one in memory, every connection of the pool its, there till it
\ is closed
: sqlite-open ( path n -- db )  {: a n :}  a n (sqlite-open)  a n >string drop  <sqlite-db> ;
\ closed: its handle names nothing from now (a request in flight finishes first); a transaction left open rolled back
: sqlite-close ( db -- )  handle>> (sqlite-close) ;
\ how long a transaction may wait between its requests before it is rolled back (10 s) - behind the rollback of one
\ whose actor was killed, done as its task is let go: for one whose rollback couldn't be queued
: sqlite-session-idle-ms! ( ms db -- )  handle>> (sqlite-idle!) ;
\ the connections it opens, at most (32; 1 to 128) - one each for so many requests at once; past that a request
\ waits as for a lock. Lowered, those over it are closed as they come back.
: sqlite-connections! ( n db -- )  handle>> (sqlite-max!) ;
\ its connections open now
: sqlite-connections ( db -- n )  handle>> (sqlite-open-count) ;

\ the text's statements run (several: in a transaction of their own, all or none), with its parameters - a map of
\ names (without : @ $) to values, or 0: the rows of the last statement that gives any, a list of maps (each
\ column's name to its value). A SQL error is thrown, SQLite's text after "sqlite: ".
: sqlite-query ( sql n params db -- rows )  op-run request drop ;
\ its first row, or 0
: sqlite-one ( sql n params db -- row | 0 )
    sqlite-query {: rows :}  rows empty? if  0  else  rows first  then  rows dispose ;   \ (the list: not its rows)
\ the rows its last INSERT, UPDATE or DELETE changed (0 for another statement that writes; -1 if none writes)
: sqlite-exec ( sql n params db -- n )  op-run request  swap json-free ;
\ xt ( session -- ) run in a transaction (BEGIN IMMEDIATE: the write lock from its start) on one connection:
\ committed if it ends, rolled back if it throws (the error thrown on). Its requests take the session as their db;
\ given a session, xt runs in that transaction.
: sqlite-transaction ( xt db -- )
    {: xt db :}
    db sqlite-session instance? if  db xt execute exit  then
    db op-begin op  db <sqlite-session> {: tx :}
    [: tx xt execute  tx op-commit op drop ;] catch as-thrown {: e :}
    e if  [: tx op-rollback op drop ;] catch drop  then
    tx dispose
    e if  e throw  then ;
\ ... and a value given back: xt ( session -- x )
: sqlite-transaction> ( xt db -- x )  {: xt db | out :}  [: xt execute to out ;] db sqlite-transaction  out ;
