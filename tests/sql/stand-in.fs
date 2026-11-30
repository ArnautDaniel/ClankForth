\ a stand-in for SQL Server: TDS on a port of this machine, plain - its answers made up from what it is asked (the
\ tests of sql and sql.model load it), and an actor that runs a test's code and keeps what it gave
USING: actors net json accessors sql.tds sql ;
\ ---- the stand-in server: what it was asked, kept to look at ----
list constant asked                       \ each request's SQL (and an RPC's declarations after a |)
variable login-database                   \ the database it says the login is in (a string)
variable fail-login                       \ true: the login refused
shared-variable route-once                \ a port: the first login routed there, once (the test sets it: meant shared)
variable logins
variable fail-rollback                    \ true: a ROLLBACK fails, the transaction left open
variable last-txn                         \ the transaction the last request said it was in (0 none)
create login-token 2048 allot   variable login-token-n   \ the Entra token the last login gave (0 none)
variable busy-logins                      \ how many logins to refuse as a paused serverless database does (40613)
shared-variable die-next   shared-variable slow-next   \ (the test's, set for the server's next request) a request with DIE in it: its connection closed; with SLOW: its answer held
variable held   variable held-conn       \ ... till `release` (or `drop-held` closes that connection)
variable last-status                     \ the status byte of the last request's first packet (its reset bit)
variable rowcount-answer  1 rowcount-answer !   \ what SELECT @@ROWCOUNT says
variable checksum-answer   \ a watcher's look: the c its count comes with
variable looks             \ how many looks a watcher made (a request of several: each of its statements)
variable look-requests     \ ... in how many requests
variable items-answer      \ the c of a look at [Items] (the others': checksum-answer)
: says-database ( a n -- )  >string drop rescue-all login-database ! ;
s" stagingdb" says-database

: le16, ( x b -- )  {: x b :}  x 255 and b b-push  x 8 rshift 255 and b b-push ;
: le32, ( x b -- )  {: x b :}  x b le16,  x 16 rshift b le16, ;
: le64, ( x b -- )  {: x b :}  x b le32,  x 32 rshift b le32, ;
: b-varchar, ( a n b -- )  {: a n b :}  a n utf16-length b b-push  a n b utf16, ;
: us-varchar, ( a n b -- )  {: a n b :}  a n utf16-length b le16,  a n b utf16, ;
: token-with-length ( kind xt b -- )   \ a token whose 16-bit length comes first: xt ( b -- ) writes its body
    {: kind xt b :}  <bytes> {: t :}  t xt execute  kind b b-push  t b-length b le16,  t b-data b b-append  t dispose ;
: done, ( count b -- )  {: n b :}  $fd b b-push  $10 b le16,  0 b le16,  n b le64, ;
: env-database, ( a n b -- )
    {: a n b :}  $e3 [: {: t :}  1 t b-push  a n t b-varchar,  0 t b-push ;] b token-with-length ;
: env-txn, ( kind descriptor b -- )
    {: kind d b :}  $e3 [: {: t :}  kind t b-push  kind 8 = if  8 t b-push  d t le64,  0 t b-push  else  0 t b-push  8 t b-push  d t le64,  then ;] b token-with-length ;
: loginack, ( b -- )
    $ad [: {: t :}  1 t b-push  $74000004 t le32,  s" stand-in" t b-varchar,  0 t le32, ;] rot token-with-length ;
: error, ( number a n b -- )
    {: num a n b :}  $aa [: {: t :}  num t le32,  1 t b-push  16 t b-push  a n t us-varchar,  s" srv" t b-varchar,  0 t b-push  1 t le32, ;] b token-with-length ;
: route, ( port b -- )
    {: port b :}  $e3 [: {: t :}  20 t b-push
        <bytes> {: v :}  0 v b-push  port v le16,  s" 127.0.0.1" v us-varchar,
        v b-length t le16,  v b-data t b-append  v dispose  0 t le16, ;] b token-with-length ;
: int-result, ( n name n b -- )   \ one int column, one row
    {: x na nn b :}
    $81 b b-push  1 b le16,  0 b le32,  1 b le16,  $26 b b-push  8 b b-push  na nn b b-varchar,
    $d1 b b-push  8 b b-push  x b le64,  1 b done, ;
: text-result, ( a n name n b -- )   \ one nvarchar column, one row
    {: a n na nn b :}
    $81 b b-push  1 b le16,  0 b le32,  1 b le16,  $e7 b b-push  100 b le16,
    $09 b b-push  $04 b b-push  $d0 b b-push  0 b b-push  $34 b b-push   \ (its collation)
    na nn b b-varchar,
    $d1 b b-push  a n utf16-length 2* b le16,  a n b utf16,  1 b done, ;

: le16@ ( a -- x )  {: a :}  a c@  a 1+ c@ 8 lshift or ;

\ a result set of any shape: its columns ( "name" kind ) - kind 0 int, 1 nvarchar, 2 bit - then its rows' values
0 constant int-col   1 constant text-col   2 constant bit-col
: column, ( a n kind b -- )
    {: a n kind b :}  0 b le32,  1 b le16,
    kind int-col = if  $26 b b-push  8 b b-push  then
    kind text-col = if  $e7 b b-push  400 b le16,  $09 b b-push  $04 b b-push  $d0 b b-push  0 b b-push  $34 b b-push  then
    kind bit-col = if  $68 b b-push  1 b b-push  then
    a n b b-varchar, ;
: value, ( v kind b -- )   \ (a text value a string object)
    {: v kind b :}
    kind int-col = if  8 b b-push  v b le64,  then
    kind text-col = if  v string utf16-length 2* b le16,  v string b utf16,  then
    kind bit-col = if  1 b b-push  v 0<> 1 and b b-push  then ;
\ the SQL a request carries: a batch's text; an RPC's statement and its declarations, "stmt|decls"
: request-text ( type a n -- s )
    {: type a n :}  a n s-bytes drop to a
    type sql-batch-type = if  a 22 + n 22 - utf16> drop exit  then
    a 22 + 6 + {: p :}   \ (past the headers, the procedure's number and flags)
    p 10 + le16@ {: sl :}  p 12 + sl utf16> drop {: stmt :}   \ (a parameter: name, status, type, length, collation, its length)
    p 12 + sl + {: q :}  q 10 + le16@ {: dl :}  q 12 + dl utf16> drop {: decls :}
    stmt string s" |" s+ decls string s+ drop ;


\ sys.columns of a made-up dbo.Orders: name type max_length precision scale nullable is_identity is_key
: describe-row, ( name n type n len prec scale null? ident? key? b -- )
    {: na nn ta tn len prec sc nul id key b :}
    $d1 b b-push  na nn >string drop text-col b value,  ta tn >string drop text-col b value,
    len int-col b value,  prec int-col b value,  sc int-col b value,  nul bit-col b value,  id bit-col b value,  key int-col b value, ;
: describe-answer, ( b -- )
    {: b :}  $81 b b-push  8 b le16,
    s" name" text-col b column,  s" type" text-col b column,  s" max_length" int-col b column,  s" precision" int-col b column,
    s" scale" int-col b column,  s" nullable" bit-col b column,  s" is_identity" bit-col b column,  s" is_key" int-col b column,
    s" OrderId" s" int" 4 10 0 false true 1 b describe-row,
    s" Customer" s" nvarchar" 400 0 0 false false 0 b describe-row,
    s" Code" s" varchar" -1 0 0 true false 0 b describe-row,
    s" Total" s" decimal" 9 10 2 false false 0 b describe-row,
    s" Placed" s" datetime2" 8 27 7 true false 0 b describe-row,
    s" RowVer" s" timestamp" 8 0 0 false false 0 b describe-row,
    5 b done, ;
: one-reply ( s b -- )   \ what the stand-in answers a statement
    {: s b :}
    s string s" [count]" s-find 0>= if  rowcount-answer @ s" count" b int-result, exit  then
    s string s" @@ROWCOUNT" s-find 0>= if  rowcount-answer @ s" n" b int-result, exit  then
    s string s" fail" s-find 0>= if  208 s" Invalid object name 'nope'." b error,  0 b done, exit  then
    s string s" UPDATE" s-find 0>= if  3 b done, exit  then
    s string s" name" s-find 0>= if  s" ann" s" name" b text-result, exit  then
    42 s" answer" b int-result, ;
: reply-to ( s b -- )   \ what the stand-in answers a request
    {: s b :}
    s string s\" ;\n" s-find 0>=  s string s" [count]" s-find 0>=  s string s" SETS" s-find 0>= or  and if
        \ (several statements, sql-exec-all's or sql-sets': each answered as a request of its own; the declarations after |)
        s string s" |" s-find {: bar :}  s string  bar 0>= if  drop bar  then  >string drop {: stmts :}
        stmts string s\" ;\n" s-split [: {: piece :}  piece string nip if  piece b one-reply  then ;] each  exit
    then
    s string s" @@ROWCOUNT" s-find 0>= if  rowcount-answer @ s" n" b int-result, exit  then
    s string s" fail" s-find 0>= if  208 s" Invalid object name 'nope'." b error,  0 b done, exit  then
    s string s" BIGREPLY" s-find 0>= if   \ (an answer of 600 KB - 1500 rows of 200 characters: past a test's sql-response-max)
        $81 b b-push  1 b le16,  s" big" text-col b column,
        [: 200 0 do  [char] x %c  loop ;] build {: row :}
        <bytes> {: one :}  row text-col one value,   \ (the row encoded once: 1500 times in Forth was seconds threaded)
        1500 0 do  $d1 b b-push  one b-data b b-append  loop  1500 b done, exit  then
    s string s" USE " s-find 0>= if  s" prodCRSql1" b env-database,  0 b done, exit  then
    s string s" DIE" s-find 0>= if  true die-next !  then
    s string s" SLOW" s-find 0>= if  true slow-next !  then
    s string s" VARIANT" s-find 0>= if   \ (a column of a type the reader doesn't read: sql_variant)
        $81 b b-push  1 b le16,  0 b le32,  1 b le16,  $62 b b-push  16 b le32,  s" v" b b-varchar,  0 b done, exit
    then
    s string s" STRAY-AND-BACK" s-find 0>= if   \ (dynamic SQL's USE: to another database and back, in one reply)
        s" prodCRSql1" b env-database,  s" stagingdb" b env-database,  0 b done, exit
    then
    s string s" BEGIN TRANSACTION" s= if  8 $1122334455667788 b env-txn,  0 b done, exit  then
    s string s" COMMIT TRANSACTION" s= if  9 $1122334455667788 b env-txn,  0 b done, exit  then
    s string s" ROLLBACK" s-find 0>= if
        fail-rollback @ if  3903 s" The ROLLBACK TRANSACTION request failed." b error,  0 b done, exit  then
        10 $1122334455667788 b env-txn,  0 b done, exit
    then
    s string s" UPDATE" s-find 0>= if  3 b done, exit  then
    s string s" SCOPE_IDENTITY" s-find 0>= if  99 s" id" b int-result, exit  then
    s string s" AS c FROM" s-find 0>= if   \ (a watcher's looks: n and c for each statement - [Nope] is no table)
        1 look-requests +!
        s string s" [Nope]" s-find 0>= if  208 s" Invalid object name 'dbo.Nope'." b error,  0 b done, exit  then
        s string s" SELECT COUNT_BIG" s-split {: pieces :}
        pieces [: {: piece k :}  k if
            1 looks +!
            $81 b b-push  2 b le16,  s" n" int-col b column,  s" c" int-col b column,
            $d1 b b-push  5 int-col b value,
            piece string s" [Items]" s-find 0>= if  items-answer @  else  checksum-answer @  then  int-col b value,
            1 b done,
        then ;] each-index
        pieces [: dispose ;] each  pieces dispose  exit
    then
    s string s" sys.columns" s-find 0>= if  b describe-answer, exit  then
    s string s" COUNT_BIG" s-find 0>= if  5 s" n" b int-result, exit  then
    s string s" name" s-find 0>= if  s" ann" s" name" b text-result, exit  then
    42 s" answer" b int-result, ;

message release ( -- )     \ the held answer sent
message drop-held ( -- )   \ the held answer's connection closed instead
message stand-in-start ( -- )
message stand-in-start-tls ( cert key -- )   \ (TLS first, as TDS 8.0: the test certificate's)
variable stand-in-port   variable stand-in-tls-port
behaviour stand-in
    on stand-in-start ( -- )  0 listen-local listener-port stand-in-port ! ;
    on stand-in-start-tls ( cert key -- )
        {: c k :}  0 c string k string s" tls-listen" find-word execute listener-port stand-in-tls-port ! ;
    on net-accepted ( listener conn -- )  2drop ;
    on net-received ( conn -- )
        {: c :}
        begin
            c net-view {: in :}  in message-end {: used :}
            used 0>
        while
            <bytes> {: p :}  in used p message-payload {: type :}  1 in nth {: status :}  used c net-consume
            <bytes> {: out :}
            type prelogin-type = if  0 encrypt-not-supported 0 0 prelogin-payload b-data out b-append  then
            type login7-type = if
                1 logins +!  0 login-token-n !
                p b-data drop 27 + c@ $10 and if   \ (a FEDAUTH login: its token, from the FeatureExt block)
                    p b-data drop {: q :}  q 56 + le16@ {: ib :}  q ib + le16@ {: f :}
                    q f + 6 + le16@ {: tn :}  q f + 10 + tn utf16> {: t tl :}
                    t login-token tl 2048 min move  tl login-token-n !
                then
                busy-logins @ if  -1 busy-logins +!  40613 s" Database 'stagingdb' on server 'x' is not currently available." out error,  0 out done,
                else fail-login @ if  18456 s" Login failed for user 'sa'." out error,  0 out done,
                else route-once @ if  route-once @ out route,  0 route-once !  out loginack,  0 out done,
                else  login-database @ string out env-database,  out loginack,  0 out done,  then then then
            then
            type sql-batch-type =  type rpc-type = or if
                status last-status !
                p b-data drop 10 + @ last-txn !   \ (ALL_HEADERS: the transaction's descriptor)
                type p b-data request-text {: s :}  s string >string drop rescue-all asked push
                s out reply-to
            then
            reply-type out b-data 4096 packets {: pk :}
            die-next @ if  0 die-next !  c net-close  exit  then
            slow-next @ if  0 slow-next !  pk rescue-all held !  c held-conn !
            else  pk b-data c net-write  then
        repeat ;
    on net-closed ( conn -- )  drop ;
    on drop-held ( -- )  held-conn @ net-close ;
    on release ( -- )  held @ b-data held-conn @ net-write ;
end-behaviour
stand-in -1 s" stand-in" spawn constant server
server send stand-in-start
: settle ( -- )  10 0 do  10 net-poll drop  deliver  loop ;
settle

source-dir s" /asker.fs" s+ included

: config ( -- c )   \ to the stand-in, plain, the database "stagingdb"
    s" 127.0.0.1" s" sa" s" pw" s" stagingdb" sql-config sql-plain  stand-in-port @ swap sql-port ;
