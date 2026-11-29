\ sql (basis/sql): connections and a pool against a stand-in server speaking TDS (plain, on this machine) - logging
\ in, queries with parameters, errors, the database locked to the one configured (a login to another refused, a
\ USE closing the session), forbidden names, dry runs rolled back, transactions, a route to another server followed
IN: test-sql
USING: tester actors net json accessors sql.tds sql ;

\ (a pool made first: the actor numbered 0 - a number, not "none")
s" 127.0.0.1" s" sa" s" pw" s" stagingdb" sql-config sql-plain  1 swap sql-port  1 sql-pool constant first-pool
source-dir s" /sql/stand-in.fs" s+ included

config 2 sql-pool constant db

testing a server not there (the pool the actor numbered 0): the asker told, not left waiting
T{ [: s" SELECT 1" 0 first-pool sql-query ;] run  s" sql: no connection" failed-with? -> -1 true }T
testing a query: logged in, the rows as maps; a parameter sent with its declaration (sp_executesql)
T{ [: s" SELECT 42 AS answer" 0 db sql-query  first s" answer" rot s-at drop ;] run -> 42 }T
T{ [: s" SELECT name FROM t WHERE id = @id" s\" {\"id\":7}" json> db sql-one  s" name" rot s-at drop string s" ann" s= ;] run -> true }T
T{ asked last string s" SELECT name FROM t WHERE id = @id|@id bigint" s= -> true }T
T{ [: s" UPDATE t SET x = 1" 0 db sql-exec ;] run -> 3 }T
testing a list as a parameter: IN (@ids) sent as a parameter for each item (a name in quotes left); none as NULL
: in-sql ( -- a n )  s" SELECT name FROM t WHERE Id IN (@ids) AND Note = '@ids' AND n = @n" ;
T{ [: in-sql s\" {\"ids\":[3,5,8],\"n\":1}" json> db sql-query length ;] run -> 1 }T
: in-sent ( -- a n )  s" SELECT name FROM t WHERE Id IN (@ids__0, @ids__1, @ids__2) AND Note = '@ids' AND n = @n|@n bigint, @ids__0 bigint, @ids__1 bigint, @ids__2 bigint" ;
T{ asked last string in-sent s= -> true }T
T{ [: in-sql s\" {\"ids\":[],\"n\":1}" json> db sql-query length ;] run -> 1 }T
T{ asked last string s" SELECT name FROM t WHERE Id IN (SELECT NULL WHERE 1 = 0) AND Note = '@ids' AND n = @n|@n bigint" s= -> true }T   \ (NOT IN: every row)
: odd-sql ( -- a n )  s\" SELECT [@ids], \"@ids\", 'it''s @ids' FROM t -- @ids\n WHERE x IN (@ids) /* @ids */" ;
T{ [: odd-sql s\" {\"ids\":[1]}" json> db sql-query length ;] run -> 1 }T
: odd-sent ( -- a n )  s\" SELECT [@ids], \"@ids\", 'it''s @ids' FROM t -- @ids\n WHERE x IN (@ids__0) /* @ids */|@ids__0 bigint" ;
T{ asked last string odd-sent s= -> true }T   \ (in brackets, quotes and comments: left)
: too-many ( -- m )  <map> {: m :}  list {: l :}  2101 0 do  i l push  loop  l s" ids" m s-at!  m ;
T{ [: s" SELECT 1 WHERE 1 IN (@ids)" too-many db sql-query ;] run  s" 2101 parameters, more than SQL Server takes (2100)" failed-with? -> -1 true }T
T{ [: s" SELECT 42 AS answer" 0 db sql-query length ;] run -> 1 }T   \ (the connection goes on)
: typed-in ( -- a n )  s" SELECT name FROM t WHERE Code IN (@c)" ;
T{ [: typed-in s\" {\"c\":[\"a\",\"b\"]}" json> s\" {\"c\":\"varchar(20)\"}" json> db sql-reply-typed drop 0 ;] run -> 0 }T
T{ asked last string s" SELECT name FROM t WHERE Code IN (@c__0, @c__1)|@c__0 varchar(20), @c__1 varchar(20)" s= -> true }T
testing a list's items never take another parameter's place (a client's list beside the program's own filter): an
testing  error, nothing sent; nor a list inside the list
: clash-sql ( -- a n )  s" SELECT name FROM t WHERE Status IN (@s) AND Owner = @s__0" ;
T{ [: clash-sql s\" {\"s\":[\"x\",\"y\"],\"s__0\":\"me\"}" json> db sql-query ;] run  s" named as another parameter" failed-with? -> -1 true }T
T{ [: typed-in s\" {\"c\":[[\"a\",\"b\"]]}" json> db sql-query ;] run  s" a list inside a list parameter" failed-with? -> -1 true }T
T{ [: s" SELECT 42 AS answer" 0 db sql-query length ;] run -> 1 }T   \ (the connection goes on)

testing a SQL error: thrown, its text the server's (the connection goes on)
T{ [: s" SELECT * FROM fail" 0 db sql-query ;] run  s" Invalid object name 'nope'. (208, line 1)" failed-with? -> -1 true }T
T{ [: s" SELECT 42 AS answer" 0 db sql-query length ;] run -> 1 }T

testing the database locked: a USE statement never sent; a reply that went to another database (and back, as a batch
testing  of dynamic SQL may) dropped, its session closed
T{ [: s" USE prodCRSql1" 0 db sql-exec ;] run  s" a USE statement" failed-with? -> -1 true }T
T{ [: s\" select 1;\n  use [prodCRSql1]" 0 db sql-exec ;] run  s" a USE statement" failed-with? -> -1 true }T
T{ [: s" SELECT 1 AS reused, 2 AS user_count" 0 db sql-query length ;] run -> 1 }T   \ (use as part of a word: fine)
T{ [: s" USE/**/prodCRSql1" 0 db sql-exec ;] run  s" a USE statement" failed-with? -> -1 true }T
T{ [: s\" USE\"prodCRSql1\"" 0 db sql-exec ;] run  s" a USE statement" failed-with? -> -1 true }T
T{ [: s\" select 1 -- then\nUSE--x\nprodCRSql1" 0 db sql-exec ;] run  s" a USE statement" failed-with? -> -1 true }T
T{ [: s" SELECT 'do not use this' AS note" 0 db sql-query length ;] run -> 1 }T   \ (use in a text: none)
T{ [: s" SELECT 1 /* use prodCRSql1 */" 0 db sql-query length ;] run -> 1 }T        \ (... nor in a comment)
T{ [: s" SELECT 1 /* STRAY-AND-BACK */" 0 db sql-exec ;] run  s" database changed to prodCRSql1" failed-with? -> -1 true }T
T{ [: s" SELECT 42 AS answer" 0 db sql-query length ;] run -> 1 }T   \ (a new connection, in the right database)
testing a login to another database than the one configured: refused, never used
s" master" says-database
config 1 sql-pool constant wrong-db
T{ [: s" SELECT 42 AS answer" 0 wrong-db sql-query ;] run  s" logged in to master, not stagingdb" failed-with? -> -1 true }T
s" stagingdb" says-database
testing a login refused: the server's words
true fail-login !
config 1 sql-pool constant refused-db
T{ [: s" SELECT 1" 0 refused-db sql-query ;] run  s" login failed: Login failed for user 'sa'." failed-with? -> -1 true }T
false fail-login !

testing a forbidden database: SQL naming it refused before it is sent (in any case)
config s" prodCRSql1" rot sql-forbid 1 sql-pool constant guarded
asked length constant before
T{ [: s" SELECT * FROM PRODCRSQL1.dbo.Orders" 0 guarded sql-query ;] run  s" forbids" failed-with? -> -1 true }T
T{ asked length -> before }T   \ (nothing sent)
T{ [: s" SELECT 42 AS answer" 0 guarded sql-query length ;] run -> 1 }T

testing a dry run: each request in a transaction rolled back after; a COMMIT refused
config sql-dry-run 1 sql-pool constant dry
asked list-clear
T{ [: s" UPDATE t SET x = 1" 0 dry sql-exec ;] run -> 3 }T
T{ asked length  0 asked nth string s" BEGIN TRANSACTION" s=  2 asked nth string s" ROLLBACK" s-find 0>= -> 3 true true }T
T{ [: s" UPDATE t SET x = 1; COMMIT" 0 dry sql-exec ;] run  s" COMMIT in a dry run" failed-with? -> -1 true }T
T{ [: s" ROLLBACK; UPDATE t SET x = 1" 0 dry sql-exec ;] run  s" ROLLBACK in a dry run" failed-with? -> -1 true }T   \ (it would end the dry run's own transaction: what follows kept)

testing a transaction: begun, its requests on its connection, committed; one that throws rolled back
asked list-clear
: exec-two ( tx -- )  {: tx :}  s" UPDATE a SET x = 1" 0 tx sql-exec drop  s" UPDATE b SET y = 2" 0 tx sql-exec drop ;
T{ [: ['] exec-two db sql-transaction 0 ;] run -> 0 }T
T{ asked length  0 asked nth string s" BEGIN TRANSACTION" s=  3 asked nth string s" COMMIT TRANSACTION" s= -> 4 true true }T
asked list-clear
: then-fails ( tx -- )  {: tx :}  s" UPDATE a SET x = 1" 0 tx sql-exec drop  s" SELECT * FROM fail" 0 tx sql-exec drop ;
T{ [: ['] then-fails db sql-transaction 0 ;] run  s" Invalid object name" failed-with? -> -1 true }T
T{ asked last string s" ROLLBACK" s-find 0>= -> true }T

testing a database resuming (Azure serverless: 40613): its logins tried again after a wait, doubling; given up after
testing  sql-retries, the error said
20 to sql-retry-ms
2 busy-logins !  0 logins !
config 1 sql-pool constant resuming
T{ [: s" SELECT 42 AS answer" 0 resuming sql-query length ;] run  logins @ -> 1 3 }T
100 busy-logins !  2 to sql-retries
config 1 sql-pool constant paused
T{ [: s" SELECT 1" 0 paused sql-query ;] run  s" not currently available. (40613" failed-with? -> -1 true }T
0 busy-logins !  8 to sql-retries  1000 to sql-retry-ms

testing a connection free for sql-idle-ms: closed (a serverless database pauses only with none open); the next ask
testing  opens another
100 to sql-idle-ms
config 1 sql-pool constant idling
T{ [: s" SELECT 42 AS answer" 0 idling sql-query length ;] run -> 1 }T
0 logins !
T{ settle settle settle  [: s" SELECT 42 AS answer" 0 idling sql-query length ;] run  logins @ -> 1 1 }T
60000 to sql-idle-ms

testing a caller's values: given as parameters, still the caller's after (a message takes what it carries: a copy
testing  goes) - asked of a pool and in a transaction
: churn ( -- )  200 0 do  s" ZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZ" >string drop drop  <map> drop  loop ;   \ (freed memory used again)
: intact? ( v a n -- flag )  rot dup string? 0= if  drop 2drop false exit  then  string s= ;
: kept-value ( -- flag )
    s" ann" >string drop {: v :}  <map> {: m :}  v s" name" m s-at!
    s" SELECT name FROM t WHERE n = @name" m db sql-query drop  churn
    v s" ann" intact?  s" name" m s-at drop s" ann" intact? and ;
T{ ' kept-value run -> true }T
: kept-in-tx ( -- flag )
    s" ann" >string drop {: v :}  <map> {: m :}  v s" name" m s-at!
    [: {: tx :}  s" SELECT name FROM t WHERE n = @name" m tx sql-query drop ;] db sql-transaction  churn
    v s" ann" intact? ;
T{ ' kept-in-tx run -> true }T
testing a transaction whose rollback fails: its connection not lent again with the transaction open - rolled back on
testing  its return, or closed
true fail-rollback !
T{ [: ['] then-fails db sql-transaction 0 ;] run drop  -> }T
false fail-rollback !
T{ [: s" SELECT 42 AS answer" 0 db sql-query length ;] run  last-txn @ -> 1 0 }T
T{ [: s" SELECT 42 AS answer" 0 db sql-query length ;] run  last-txn @ -> 1 0 }T
testing a transaction begun by hand and left open: rolled back as its connection is given back
asked list-clear
T{ [: s" BEGIN TRANSACTION" 0 db sql-exec drop  s" SELECT 42 AS answer" 0 db sql-query length ;] run  last-txn @ -> 1 0 }T
T{ asked [: string s" ROLLBACK" s-find 0>= ;] any? -> true }T

testing several at once (sql-query-all): out together on as many connections as the pool has, the answers in order
config 3 sql-pool constant wide
: five ( -- )
    s" SELECT 42 AS answer" 0 sql-also  s" SELECT name FROM a" 0 sql-also  s" SELECT 42 AS answer" 0 sql-also
    s" SELECT name FROM b" 0 sql-also  s" SELECT 42 AS answer" 0 sql-also ;
: answers ( lists -- a n )   \ each list's first row's value, as text: "42 ann 42 ann 42"
    {: ls :}  [: ls [: {: rows :}  rows first {: r :}
        s" answer" r s-at if  %n  else  s" name" r s-at drop string %s  then  32 %c ;] each ;] build string ;
variable many
0 logins !
T{ [: ['] five wide sql-query-all rescue-all many !  0 ;] run  many @ answers s" 42 ann 42 ann 42 " s=  logins @ -> 0 true 3 }T
: one-fails ( -- )  s" SELECT 42 AS answer" 0 sql-also  s" SELECT * FROM fail" 0 sql-also  s" SELECT name FROM c" 0 sql-also ;
T{ [: ['] one-fails wide sql-query-all ;] run  s" Invalid object name" failed-with? -> -1 true }T
T{ [: ['] five wide sql-query-all length ;] run -> 5 }T   \ (its connections all given back)
: in-tx ( tx -- )  {: tx :}  ['] five tx sql-query-all rescue-all many ! ;
T{ [: ['] in-tx wide sql-transaction 0 ;] run  many @ answers s" 42 ann 42 ann 42 " s= -> 0 true }T   \ (one connection: in turn)

testing a pool whose free connections all closed (its timers' map emptied): a timer after - a login tried again -
testing  doesn't kill it
100 to sql-idle-ms  20 to sql-retry-ms
config 1 sql-pool constant emptied
T{ [: s" SELECT 42 AS answer" 0 emptied sql-query length ;] run -> 1 }T
settle settle settle   \ (its connection free too long: closed, its entry taken out of the map)
1 busy-logins !
T{ [: s" SELECT 42 AS answer" 0 emptied sql-query length ;] run -> 1 }T   \ (a login refused, tried again on a timer)
T{ [: s" SELECT 42 AS answer" 0 emptied sql-query length ;] run -> 1 }T
0 busy-logins !  60000 to sql-idle-ms  1000 to sql-retry-ms

testing a route: the first login sent on to another server (Azure's gateway), followed
stand-in-port @ route-once !
0 logins !
config 1 sql-pool constant routed
T{ [: s" SELECT 42 AS answer" 0 routed sql-query length ;] run  logins @ -> 1 2 }T

testing TLS first (TDS 8.0's order): the handshake, its certificate checked by the host's name, then PRELOGIN, the
testing  login and a query inside it - a build with TLS (the stand-in behind tls-listen)
: start-tls ( -- )
    source-dir s" /tls/cert.pem" s+ drop {: cert :}  source-dir s" /tls/key.pem" s+ drop {: key :}
    cert key server send stand-in-start-tls  settle
    cert string s" tls-ca!" find-word execute ;
start-tls
: strict-config ( -- c )  s" localhost" s" sa" s" pw" s" stagingdb" sql-config  stand-in-tls-port @ swap sql-port ;
: strict-answer ( -- n )   \ (42: through TLS)
    [: s" SELECT 42 AS answer" 0 strict-config 1 sql-pool sql-query  first s" answer" rot s-at drop ;] run ;
T{ strict-answer -> 42 }T
: long-sql ( -- s len )   \ (past one TDS packet: 10,000 characters, 20 KB of UTF-16)
    [: s" SELECT 42 AS answer /* " %s  10000 0 do  [char] x %c  loop  s"  */" %s ;] build string ;
: strict-long ( -- n )   \ (several packets, a TLS record each)
    [: long-sql 0 strict-config 1 sql-pool sql-query length ;] run ;
T{ strict-long -> 1 }T
T{ [: long-sql 0 db sql-query length ;] run -> 1 }T   \ (plain too)
: wrong-name ( -- flag )   \ (the certificate doesn't name 127.0.0.2: refused, said why)
    [: s" 127.0.0.2" s" sa" s" pw" s" stagingdb" sql-config  stand-in-tls-port @ swap sql-port 1 sql-pool
        {: db :}  s" SELECT 1" 0 db sql-query ;] run drop  s" TLS: the certificate" failed-with? ;
T{ wrong-name -> true }T

testing a reply it can't read (a column of sql_variant): the asker told why at once, not after sql-timeout-ms
T{ [: s" SELECT VARIANT" 0 db sql-query ;] run  s" a type not read" failed-with? -> -1 true }T
T{ [: s" SELECT 42 AS answer" 0 db sql-query length ;] run -> 1 }T

testing an asker gone mid-query: its connection back in the pool of itself (a pool of one goes on)
config 1 sql-pool constant lone
message ask-alone ( xt -- )
behaviour lone-asker  on ask-alone ( xt -- )  catch drop ;  end-behaviour
lone-asker -1 s" lone-asker" spawn constant goner
: slow-query ( -- )  s" SELECT 42 AS answer SLOW" 0 lone sql-query drop ;
' slow-query goner send ask-alone  settle settle
goner kill  settle  server send release  settle settle
T{ [: s" SELECT 42 AS answer" 0 lone sql-query length ;] run -> 1 }T

testing one waiting for a connection isn't told another's error: the held one's connection closed, the waiter's
testing  request on a new one
lone-asker -1 s" holder" spawn constant holder
' slow-query holder send ask-alone  settle settle
0 done !  [: s" SELECT 42 AS answer" 0 lone sql-query length ;] asking send ask  settle
server send drop-held
: waited ( -- )  300 0 do  10 net-poll drop  deliver  done @ if  leave  then  loop ;
T{ waited  done @  result @ -> true 1 }T

testing a round of more requests than connections gives its connection back between waves: one waiting meanwhile
testing  is served before the round's next request, not after the round
shared-variable first-done
: slow-round ( -- )
    [: s" SELECT 42 AS answer SLOW" 0 sql-also  s" SELECT 42 AS answer" 0 sql-also  s" SELECT 42 AS answer" 0 sql-also ;]
    lone sql-query-all drop  first-done @ 0= if  1 first-done !  then ;
lone-asker -1 s" rounder" spawn constant rounder
' slow-round rounder send ask-alone  settle settle
0 done !  [: s" SELECT 42 AS answer" 0 lone sql-query length  first-done @ 0= if  2 first-done !  then ;] asking send ask  settle
server send release
T{ waited  first-done @ -> 2 }T
settle settle

testing sql-query-all whose connection dies: the error said (not "no actor"), the others given back - the next goes on
: with-a-death ( -- )   s" SELECT 1 DIE" 0 sql-also  s" SELECT 42 AS answer" 0 sql-also  s" SELECT 42 AS answer" 0 sql-also ;
T{ [: ['] with-a-death db sql-query-all ;] run  s" no actor" failed-with? -> -1 false }T
: three ( -- )   s" SELECT 42 AS answer" 0 sql-also  s" SELECT 42 AS answer" 0 sql-also  s" SELECT 42 AS answer" 0 sql-also ;
T{ [: ['] three db sql-query-all length ;] run -> 3 }T

testing a connection lent again: its next request asks the server to reset the session (no borrower's SET left)
T{ [: s" SELECT 42 AS answer" 0 lone sql-query drop  s" SELECT 42 AS answer" 0 lone sql-query drop  0 ;] run drop
   last-status @ 8 and -> 8 }T

testing bytes as a parameter through the pool: still bytes (varbinary), not their JSON's text
: bin-param ( -- m )  <map> {: m :}  <bytes> {: b :}  1 b b-push  2 b b-push  b s" b" m s-at!  m ;
T{ [: s" SELECT 42 AS answer WHERE @b IS NOT NULL" bin-param db sql-query length ;] run -> 1 }T
T{ asked last string s" @b varbinary(8000)" s-find 0>= -> true }T

testing one list said twice: its items' names made again, not refused as another parameter's
T{ [: s" SELECT name FROM t WHERE a IN (@ids) OR b IN (@ids)" s\" {\"ids\":[1,2]}" json> db sql-query length ;] run -> 1 }T
T{ asked last string s" SELECT name FROM t WHERE a IN (@ids__0, @ids__1) OR b IN (@ids__0, @ids__1)|@ids__0 bigint, @ids__1 bigint" s= -> true }T
testing an answer past sql-response-max: failed, saying so (the connection's own limit above it - not waited for till
testing  sql-timeout-ms, as one past the connection's limit was)
200000 to sql-response-max
config 1 sql-pool constant small-pool
T{ [: s" SELECT BIGREPLY" 0 small-pool sql-query ;] run  s" longer than sql-response-max" failed-with? -> -1 true }T
67108864 to sql-response-max

testing a pool's counts: each request (a query, sql-query-all's each, a transaction's own) one more; waits counted
variable requests-before
: three-requests ( -- n )   \ (run in the asker: its own word, not a quotation of a word's locals)
    db sql-requests requests-before !
    s" SELECT 42 AS answer" 0 db sql-query drop
    [: s" SELECT 42 AS answer" 0 sql-also  s" SELECT 42 AS answer" 0 sql-also ;] db sql-query-all drop
    db sql-requests requests-before @ - ;
T{ ' three-requests run  db sql-waited-ms 0>= -> 3 true }T

testing sql-transaction>: its word's value given back, committed
: in-transaction ( -- x )  [: {: tx :}  s" UPDATE t SET x = 1" 0 tx sql-exec ;] db sql-transaction> ;
T{ ' in-transaction run -> 3 }T

testing sql-exec-all: statements with parameters of their own (the same name in each) as one batch - each count
: both-updates ( -- )
    s" UPDATE t SET x = @v" s\" {\"v\":1}" json> sql-also  s" UPDATE t SET y = @v" s\" {\"v\":2}" json> sql-also ;
: exec-all ( -- counts )  ['] both-updates db sql-exec-all ;
: counts-ok ( -- flag )  exec-all {: l :}  l length 2 =  l [: 1 = ;] all? and ;
T{ ' counts-ok run -> true }T
T{ asked last string s" @v_s0" s-find 0>=  asked last string s" @v_s1" s-find 0>= -> true true }T
: exec-all-tx ( -- n )  [: {: tx :}  ['] both-updates tx sql-exec-all length ;] db sql-transaction> ;
T{ ' exec-all-tx run -> 2 }T
T{ [: [: ;] db sql-exec-all length ;] run -> 0 }T
testing sql-sets: each SELECT's rows by the name it was given
: named-sets ( -- m )
    [: s" SELECT name FROM t SETS" s" people" sql-set  s" SELECT 42 AS answer" s" numbers" sql-set ;] 0 db sql-sets ;
: first-of ( m name n col n -- x )  {: m na nn ca cn :}  na nn m s-at drop first  ca cn rot s-at drop ;
: sets-read ( -- flag )
    named-sets {: m :}  m keys length 2 =  m s" people" s" name" first-of string s" ann" s= and
    m s" numbers" s" answer" first-of 42 = and ;
T{ ' sets-read run -> true }T
T{ [: s" x" s" y" sql-set ;] catch 0<> -> true }T   \ (outside sql-sets' xt: an error)

test-summary
