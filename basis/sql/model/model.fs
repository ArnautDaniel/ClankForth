\ model.fs - a table's words from its declaration (Factor's db.tuples, lighter): rows are maps, as `sql-query` gives
\ them; a model says the table's key, its columns and their types (the parameters are declared as the columns are,
\ so an index on a varchar column is used), and a rowversion column if it has one. It maps onto a schema that is
\ there - no tables made or dropped. `sql-describe` (sql.describe) writes one from the table itself.
\
\   model task dbo.Tasks
\       key: TaskId int identity
\       column: Title nvarchar(200)
\       column: Status varchar(20)
\       column: Priority int
\       version: RowVer
\   end-model
\
\   7 db task-get ( -- row|0 )
\   s\" {\"where\":{\"Status\":\"open\"},\"sort\":[\"-Priority\"],\"limit\":50}" db task-find ( -- rows )
\   changes row db task-update ( -- saved? )   \ false: someone else changed it since it was read
\
\ Queries are jsondb's shape (docs/jsondb.md): where - a column's value, null, or {"op": value} with = != < <= > >=
\ in contains exists - sort ("-" first: descending), offset, limit. Every column named is checked against the model:
\ a query can't reach a column (or a table) the model doesn't name.
\
\ The db may be SQLite's too (`sqlite-open`'s, or a session of `sqlite-transaction`): the same words, its SQL - LIMIT
\ and OFFSET, RETURNING for the key it numbers (an INTEGER PRIMARY KEY), changes() for the rows changed. No
\ rowversion there: a model with `version:` is SQL Server's.
IN: sql.model
USING: actors json accessors sql sqlite calendar ;

TUPLE: model-column  name type required not-null fixed ;
\ a model: its name, its table ("dbo.Tasks"), its key column and whether the server numbers it (identity), its
\ columns (a list of model-column, the key first), its rowversion column (or 0); its hooks (xts, or 0): a form's
\ checks (validate:), and what follows a write (on-insert:, on-update:, on-delete: - an audit row's)
TUPLE: table-model  name table key identity columns version validate on-insert on-update on-delete ;

<PRIVATE
variable defining
: ?defining ( -- m )  defining @ ?dup 0= abort" sql.model: only between model and end-model" ;
: parsed ( -- s )  parse-name dup 0= abort" sql.model: a name or type expected" >string drop rescue-all ;
: add-column ( name type -- )  false false false <model-column> rescue-all ?defining columns>> push ;
: hook-named ( "word" -- xt )   \ (a hook's word, defined before)
    parse-name 2dup find-word ?dup 0= if  s" sql.model: no word {s} (defined before the model)" format true -rot (abort")  then
    nip nip ;
: model-error ( a n -- )  true -rot (abort") ;
PRIVATE>

\ ---- declaring ----
: model ( "name" "table" -- )
    parsed {: name :}  parsed {: table :}
    name table 0 false list rescue-all 0  0 0 0 0  <table-model> rescue-all {: m :}
    m name string s" constant {s}" format evaluate
    m defining ! ;
: key: ( "column" "type" -- )  parsed {: c :}  parsed {: t :}  ?defining c >>key drop  c t add-column ;
: identity ( -- )  ?defining true >>identity drop ;     \ the key numbered by the server: an insert gives it back
: column: ( "column" "type" -- )  parsed {: c :}  parsed {: t :}  c t add-column ;
: version: ( "column" -- )  ?defining parsed >>version drop ;   \ a rowversion: updates and deletes checked by it
\ the column declared last can't be left empty in a form (model-form: "required")
: required ( -- )  ?defining columns>> last  true >>required drop ;
\ the text column declared last is NOT NULL: left empty in a form it is "" (else empty text is NULL)
: not-null ( -- )  ?defining columns>> last  true >>not-null drop ;
\ the column declared last is never taken from a form (model-form passes it over): the program sets it - an owner,
\ a department - and a hand-made event can't move a row to another
: fixed ( -- )  ?defining columns>> last  true >>fixed drop ;
\ ( changes row errors -- ): a form's own checks, after its values' types - field-error says what is wrong
: validate: ( "word" -- )  ?defining hook-named >>validate drop ;
\ ( row key db -- ): after a row is put in - its db the write's (a transaction's: the audit row in it too)
: on-insert: ( "word" -- )  ?defining hook-named >>on-insert drop ;
\ ( changes row db -- ): after a row is saved (not when someone else's change refused it)
: on-update: ( "word" -- )  ?defining hook-named >>on-update drop ;
\ ( row db -- ): after a row is deleted
: on-delete: ( "word" -- )  ?defining hook-named >>on-delete drop ;

<PRIVATE
\ ---- SQL built (inside `build`) ----
task-variable lite   \ (the request is SQLite's: its SQL where the two differ)
: %quoted ( a n q n2 open close -- )   \ the identifier between open and close, the quote q in it doubled
    {: a n qa qn o c :}  o %c
    a n qa qn s-find 0< if  a n %s  else  a n >seq  qa qn >seq  qa qn qa qn s+ >seq  replace %  then
    c %c ;
: %name ( a n -- )   \ an identifier quoted: [Title] (a ] in it doubled) - SQLite's "Title" (a " doubled)
    lite @ if  s\" \"" [char] " [char] "  else  s" ]" [char] [ [char] ]  then  %quoted ;
: %table ( m -- )   \ dbo.Tasks as [dbo].[Tasks]
    table>> string {: a n :}
    a n s" ." s-find {: dot :}
    dot 0< if  a n %name exit  then
    a dot %name  [char] . %c  a n dot 1+ n s-slice %name ;
: same-name? ( a n a2 n2 -- flag )   \ case ignored, as SQL Server's names
    {: a n a2 n2 :}  a n s-lower {: x xn :}  a2 n2 s-lower {: y yn :}  x xn y yn s=  x dispose  y dispose ;
: column-named ( a n m -- col )   \ the model's column of that name, else an error
    {: a n m :}
    m columns>> [: name>> string a n same-name? ;] find
    0= if  a n m table>> string s" sql.model: no column {s} in {s}" format model-error  then ;
: key-column ( m -- col )  {: m :}  m key>> string m column-named ;
: version-select ( m -- )   \ the version as a number: CAST([RowVer] AS bigint) AS [RowVer]
    version>> string {: a n :}  s" CAST(" %s  a n %name  s"  AS bigint) AS " %s  a n %name ;
: select-list ( m -- )
    {: m | first? :}  true to first?
    m columns>> [: name>> string  first? 0= if  s" , " %s  then  false to first?  %name ;] each
    m version>> if  s" , " %s  m version-select  then ;

\ parameters: named p1, p2 ... - each declared as its column is
task-variable params   task-variable types   task-variable pcount   \ (each handler its own)
: sqlite? ( db -- flag )  {: db :}  db sqlite-db instance?  db sqlite-session instance? or ;
: fresh ( m db -- )
    {: m db :}  <map> params !  <map> types !  0 pcount !  db sqlite? lite !
    lite @  m version>> 0<> and if  s" sql.model: version: is SQL Server's rowversion - SQLite has none" true -rot (abort")  then ;
: %param ( v type n -- )   \ a value as a parameter: @pN into the SQL, it and its type into the maps
    {: v ta tn :}  1 pcount +!  pcount @ s" p{}" format {: pa pn :}
    v pa pn params @ s-at!  ta tn >string drop rescue pa pn types @ s-at!   \ (made in the build: kept past it)
    [char] @ %c  pa pn %s  pa dispose ;
: base-type ( col -- a n )   \ its type's name before any (, lower-cased: "nvarchar"
    type>> string {: a n :}  a n s" (" s-find {: at :}  at 0< if  n to at  then  a at s-lower ;
: type-in? ( a n list n -- flag )  {: a n la ln :}  la ln s"  " s-split [: string a n s= ;] any? ;
: type-numbers ( col -- a b | -1 -1 )   \ the numbers in its type's (...): (200) 200 -1; (10,2) 10 2; (max) or none -1 -1
    type>> string {: a n :}  a n s" (" s-find {: open :}
    open 0< if  -1 -1 exit  then
    a n open 1+ n s-slice {: ia in :}  ia in s" )" s-find to in
    ia in s" ," s-find {: comma :}
    comma 0< if  ia in string>number 0= if  drop -1  then  -1 exit  then
    ia comma string>number drop  ia in comma 1+ in s-slice  string>number drop ;
\ a text's length as its column counts it: an n-type's in UTF-16 units (an emoji is two), another's in bytes
: text-units ( a n col -- u )
    {: a n col :}  col base-type s" n" s-starts? if   \ (a character's first byte counts one - two, if it has four bytes)
        a n >seq 0 [: {: b :}  b $c0 and $80 <> if  1+  then  b $f0 >= if  1+  then ;] reduce
    else  n  then ;
\ a value as a parameter of its column's type - but one the type would change (2.5 as an int, a text longer than
\ the column: the server would round or cut it, and match another row) by its own
: col-param ( v col -- )
    {: v col :}
    v json-float instance? if  col base-type s" int bigint smallint tinyint decimal numeric money smallmoney" type-in? if
        v s" float" %param exit
    then then
    v string? if  col type-numbers drop {: most :}  most 0> if  v string col text-units most > if
        v s" nvarchar(max)" %param exit
    then then then
    v col type>> string %param ;
\ a value to write: refused if its column can't hold it (the server would cut it, and say it saved)
: fits! ( v col -- )
    {: v col :}  v string? 0= if  exit  then  col type-numbers drop {: most :}
    most 0>  v string col text-units most > and if
        col name>> string col type>> string s" sql.model: {s} longer than its {s}" format model-error
    then ;
: like-pattern ( s -- s' )   \ contains: %text%, its % _ [ \ escaped by \
    {: s :}  [: [char] % %c  s [: {: c :}
        c [char] % =  c [char] _ = or  c [char] [ = or  c [char] \ = or if  [char] \ %c  then  c %c ;] each  [char] % %c ;] build ;
: op? ( a n op n -- flag )  s= ;

\ one condition on a column: its operator and value
: compare ( v op n col -- )
    {: v oa on col | first? :}
    col name>> string %name
    oa on s" exists" op? if  v json-true = if  s"  IS NOT NULL"  else  s"  IS NULL"  then  %s exit  then
    v json-null = if
        oa on s" =" op? 0=  oa on s" !=" op? 0= and if  oa on s" sql.model: {s} null - only = and != take null" format model-error  then
        oa on s" !=" op? if  s"  IS NOT NULL"  else  s"  IS NULL"  then  %s exit
    then
    oa on s" =" op? if  s"  = " %s  v col col-param exit  then
    oa on s" !=" op? if  s"  <> " %s  v col col-param exit  then
    oa on s" <" op?  oa on s" <=" op? or  oa on s" >" op? or  oa on s" >=" op? or if
        32 %c  oa on %s  32 %c  v col col-param exit
    then
    oa on s" in" op? if
        v list? 0= if  s" sql.model: in takes a list" model-error  then
        v empty? if  s"  IN (NULL)" %s exit  then   \ (true of no row)
        s"  IN (" %s  true to first?
        v [: {: x :}  first? 0= if  s" , " %s  then  false to first?  x col col-param ;] each
        [char] ) %c exit
    then
    oa on s" contains" op? if
        s"  LIKE " %s  v like-pattern rescue s" nvarchar(4000)" %param  s"  ESCAPE '\'" %s exit
    then
    oa on s" sql.model: no operator {s} (= != < <= > >= in contains exists)" format model-error ;
task-variable joined   \ a condition written already: the next after AND
: and-next ( -- )  joined @ if  s"  AND " %s  else  s"  WHERE " %s  then  true joined ! ;
: where-clause ( q m -- )
    {: q m :}  false joined !
    q map? 0= if  exit  then
    s" where" q s-at 0= if  exit  then {: w :}
    w map? 0= if  s" sql.model: where is an object" model-error  then
    w [: {: k v :}
        k string m column-named {: col :}
        v map? if
            \ (an object of no operator is no condition: it would be every row's - selected, or deleted)
            v map-size 0= if  k string s" sql.model: {s}: a condition with no operator" format model-error  then
            v [: {: op x :}  and-next  x op string col compare ;] map-each
        else  and-next  v s" =" col compare  then
    ;] map-each ;
: order-clause ( q m paged? -- )
    {: q m paged? | first? :}  true to first?
    q map? if  s" sort" q s-at  else  false  then
    if  {: l :}
        l [: string {: a n :}
            first? if  s"  ORDER BY " %s  else  s" , " %s  then  false to first?
            a n s" -" s-starts? {: desc? :}
            desc? if  a n 1 n s-slice  else  a n  then  m column-named name>> string %name
            desc? if  s"  DESC" %s  then ;] each
    then
    first? paged? and if  s"  ORDER BY " %s  m key-column name>> string %name  then ;   \ (paging needs an order)
: number-of ( a n q -- n | -1 )   \ a whole number the query says (offset, limit), -1 if none
    {: a n q :}  q map? 0= if  -1 exit  then
    a n q s-at 0= if  -1 exit  then {: x :}
    x object? if  a n s" sql.model: {s} is a whole number" format model-error  then
    x 0< if  a n s" sql.model: {s} is 0 or more" format model-error  then
    x ;
: page-clause ( q -- )
    {: q :}  s" offset" q number-of {: off :}  s" limit" q number-of {: lim :}
    off 0< lim 0< and if  exit  then
    lite @ if  s"  LIMIT " %s  lim %n  s"  OFFSET " %s  off 0 max %n exit  then   \ (LIMIT -1: no limit)
    s"  OFFSET " %s  off 0 max %n  s"  ROWS" %s
    lim 0>= if  s"  FETCH NEXT " %s  lim %n  s"  ROWS ONLY" %s  then ;
: paged? ( q -- flag )  {: q :}  s" offset" q number-of 0>=  s" limit" q number-of 0>= or ;

: rows-of ( reply -- rows )  sets>> {: sets :}  sets empty? if  list  else  sets last rows>>  then ;
\ the SQL run, its parameters as made: the rows of its last result (SQLite's too: its last statement's that has any)
: run-rows ( sql db -- rows )
    {: s db :}  lite @ if  s string params @ db sqlite-query exit  then
    s string params @ types @ db sql-reply-typed rows-of ;
: no-value ( a n -- )  s" sql.model: the server's answer has no {s}" format model-error ;
: run-value ( sql name n db -- x )   \ ... a column of its one row (an error if it gave none)
    {: s a n db :}  s db run-rows {: rows :}
    rows empty? if  a n no-value  then
    a n rows first s-at 0= if  a n no-value  then ;
: touch ( m db -- )   \ the db's watcher told the table was written (sql.watch: SQL Server's)
    {: m db | w :}  lite @ if  exit  then  db sql-db-of watcher>> to w
    w nobody <> if  m table>> string >string drop w send sql-touched  then ;
: given ( a n row -- v )   \ a row's value of a column (null if it hasn't one)
    {: a n row :}  a n row s-at 0= if  json-null  then ;
: given-any-case ( a n row -- v )   \ ... its name in any case, as the columns' are
    {: a n row | v :}  json-null to v
    row [: {: k x :}  k string a n same-name? if  x to v  then ;] map-each  v ;
: %rowcount ( -- )   \ (after an UPDATE or a DELETE: the rows it changed, as n - SQLite's request says it itself)
    lite @ 0= if  s" ; SELECT @@ROWCOUNT AS n" %s  then ;
: run-count ( sql db -- n )   \ ... run: that n
    {: s db :}  lite @ if  s string params @ db sqlite-exec exit  then  s s" n" db run-value ;
: version? ( a n m -- flag )  {: a n m :}  m version>> if  a n m version>> string same-name?  else  false  then ;
: writable? ( col m -- flag )   \ a column an insert or update may set: not the key the server numbers, not the version
    {: col m :}  col name>> string m key>> string same-name?  m identity>> and if  false exit  then
    m version>> if  col name>> string m version>> string same-name? 0=  else  true  then ;
: settable? ( col m -- flag )   \ ... an update: not the key at all
    {: col m :}  col m writable?  col name>> string m key>> string same-name? 0= and ;
\ the check that a row is as it was read: its key, and its version - or, without one, the old values of the columns
\ changed
: old-values ( row m -- map )   \ the columns the row has (the key and the version left to as-read): those checked
    {: row m | o :}  <map> to o   \ (a delete without a version: as it was read, not changed since)
    m version>> if  o exit  then
    row [: {: k x :}  m columns>> [: name>> string k string same-name? ;] any? if
        k string m key>> string same-name? 0= if  x k string o s-at!  then
    then ;] map-each  o ;
: as-read ( changes row m -- )
    {: changes row m :}
    s"  WHERE " %s  m key-column {: kc :}  kc name>> string %name  s"  = " %s  kc name>> string row given kc col-param
    m version>> if
        s"  AND CAST(" %s  m version>> string %name  s"  AS bigint) = " %s
        m version>> string row given s" bigint" %param exit
    then
    changes [: drop string m column-named {: col :}
        col name>> string row given {: old :}
        s"  AND " %s
        old json-null = if  col name>> string %name  s"  IS NULL" %s
        else  col name>> string %name  s"  = " %s  old col col-param  then ;] map-each ;
PRIVATE>

\ ---- the words a model has (and each its own, named after it: task-get ...) ----
\ the row of that key, or 0
: model-get ( key m db -- row | 0 )
    {: k m db :}  m db fresh
    [: s" SELECT " %s  m select-list  s"  FROM " %s  m %table
        s"  WHERE " %s  m key-column {: kc :}  kc name>> string %name  s"  = " %s  k kc col-param ;] build
    db run-rows {: rows :}  rows empty? if  0  else  rows first  then ;
\ the rows a query (jsondb's shape, its text) finds
: model-select ( q m db -- rows )   \ the query a map (json.query's)
    {: q m db :}  m db fresh
    s" limit" q number-of 0= if  list exit  then   \ (none wanted: FETCH NEXT 0 is no SQL)
    [: s" SELECT " %s  m select-list  s"  FROM " %s  m %table
        q m where-clause  q m q paged? order-clause  q page-clause ;] build
    db run-rows ;
: model-find ( query n m db -- rows )  {: qa qn m db :}  qa qn json> m db model-select ;   \ ... its JSON text
\ how many rows its where finds
: model-count-of ( q m db -- n )
    {: q m db :}  m db fresh
    [: lite @ if  s" SELECT count(*) AS n FROM "  else  s" SELECT COUNT_BIG(*) AS n FROM "  then %s
        m %table  q m where-clause ;] build
    s" n" db run-value ;
: model-count ( query n m db -- n )  {: qa qn m db :}  qa qn json> m db model-count-of ;
\ a row put in: its columns the model has (an identity key and the version left to the server); its key
: model-insert ( row m db -- key )
    {: row m db | first? :}  m db fresh  true to first?
    [: s" INSERT INTO " %s  m %table
        list {: cols :}
        row [: drop string {: a n :}  a n m version? if  exit  then   \ (the version: the server's)
            a n m column-named {: col :}  col m writable? if  col cols push  then ;] map-each
        cols empty? if  s"  DEFAULT VALUES" %s
        else
            s"  (" %s  cols [: name>> string  first? 0= if  s" , " %s  then  false to first?  %name ;] each
            s" ) VALUES (" %s  true to first?
            cols [: {: col :}  first? 0= if  s" , " %s  then  false to first?
                col name>> string row given {: v :}  v col fits!  v col col-param ;] each
            [char] ) %c
        then
        m identity>> if
            lite @ if  s"  RETURNING " %s  m key>> string %name  s"  AS id" %s
            else  s" ; SELECT CAST(SCOPE_IDENTITY() AS bigint) AS id" %s  then
        then ;] build {: sql :}
    m identity>> if  sql s" id" db run-value  else  sql db run-rows drop  m key>> string row given-any-case  then {: key :}
    m db touch
    m on-insert>> ?dup if  {: xt :}  row key db xt execute  then
    key ;
\ a row read before (its key and version, or the old values) changed as `changes` says (a map of columns to
\ values): true if it was saved - false if it had changed since it was read (or is gone)
: model-update ( changes row m db -- saved? )
    {: changes row m db | first? :}  m db fresh  true to first?
    changes [: drop string m column-named m settable? 0= if  s" sql.model: an update sets a column that isn't the key or the version" model-error  then ;] map-each
    changes keys empty? if  true exit  then
    [: s" UPDATE " %s  m %table  s"  SET " %s
        changes [: {: k v :}  k string m column-named {: col :}
            first? 0= if  s" , " %s  then  false to first?
            col name>> string %name  s"  = " %s  v col fits!  v col col-param ;] map-each
        changes row m as-read  %rowcount ;] build
    db run-count {: n :}
    m db touch
    n 0>  m on-update>> and if  changes row db m on-update>> execute  then
    n 0> ;
\ a row read before deleted: true if it was - false if it had changed since it was read (or is gone)
: model-delete ( row m db -- deleted? )
    {: row m db :}  m db fresh
    [: s" DELETE FROM " %s  m %table  row m old-values row m as-read  %rowcount ;] build
    db run-count {: n :}
    m db touch
    n 0>  m on-delete>> and if  row db m on-delete>> execute  then
    n 0> ;

\ ---- a form: what a user typed, as the columns' values; what changed; what is wrong ----
\ a field's message in the errors (a map: field -> message), for a validate: word or the caller's own checks
: field-error ( msg n field n errors -- )  {: ma mn fa fn e :}  ma mn >string drop fa fn e s-at! ;

<PRIVATE
1 constant as-int   2 constant as-bit   3 constant as-decimal   4 constant as-float   5 constant as-text
6 constant as-date
4 constant money-scale
: class-of ( col -- class )
    base-type {: t tn :}
    t tn s" int bigint smallint tinyint integer" type-in? if  as-int exit  then   \ (integer: SQLite's)
    t tn s" bit boolean" type-in? if  as-bit exit  then
    t tn s" decimal numeric money smallmoney" type-in? if  as-decimal exit  then
    t tn s" float real double" type-in? if  as-float exit  then
    t tn s" date datetime datetime2 smalldatetime datetimeoffset" type-in? if  as-date exit  then
    as-text ;
\ a date's text as seconds since 1970 (2026-11-23, 2026-11-23T10:00, the server's 2026-11-23T10:00:00.000): how two
\ dates are compared - the same moment however it is written
: date-seconds ( a n -- s true | false )  iso-date> ;
: empty-text ( col -- v )   \ an empty text field's value: "" for a NOT NULL column, else NULL
    not-null>> if  s" " >string drop  else  json-null  then ;
: digits? ( a n -- flag )   \ all decimal digits (none: true)
    {: a n :}  a n scan-digits n = ;
\ decimal text as one form ("-12.5": no +, no leading zeros, no trailing ones after the point) - for comparing
: zeros-ahead ( seq -- n )   \ how many 0 digits it begins with
    {: s :}  s [: [char] 0 <> ;] find-index {: at :}  at 0< if  s length  else  at  then ;
: decimal-form ( a n -- s len )
    {: a n | made :}
    [: a n >seq {: num :}
       num " -" starts? {: neg :}
       neg  num " +" starts? or if  num 1 tail-slice to num  then
       num " ." split1 {: whole frac :}  frac 0= if  " " to frac  then
       whole  whole zeros-ahead  whole length 1- 0 max  min  tail-slice to whole   \ (one zero kept, if it is all there is)
       frac  frac length  frac reverse zeros-ahead -  head-slice to frac
       [: neg  whole " 0" seq=  frac empty? and  0= and if  [char] - %c  then
          whole %  frac empty? 0= if  [char] . %c  frac %  then ;] build rescue to made ;] with-scratch
    made string ;
\ a decimal's text checked: its digits, how many after the point (scale) and before (precision - scale)
: decimal-ok? ( a n col -- msg n true | false )
    {: a0 n0 col | p sc a n dot ilen flen :}
    col base-type s" money smallmoney" type-in? if  19 to p  money-scale to sc  else  col type-numbers to sc to p  then
    sc 0< if  0 to sc  then
    a0 to a  n0 to n
    a n s" -" s-starts?  a n s" +" s-starts? or if  a n 1 n s-slice to n to a  then   \ (its sign)
    a n s" ." s-find to dot  dot 0< if  n to dot  then
    dot to ilen  n dot - 1- 0 max to flen
    a ilen digits?  a n dot 1+ flen s-slice digits? and  ilen flen + 0> and
    dot n < if  flen 0> and  then
    0= if  s" a number" true exit  then
    flen sc > if  sc s" at most {} places after the point" format true exit  then
    p 0>  ilen p sc - > and if  p sc - s" at most {} digits before the point" format true exit  then
    false ;
\ the text as the column's value - trimmed; empty, NULL (a NOT NULL text column's: ""): the value, or the message
\ for what is wrong
: int-range ( col -- lo hi )   \ the whole numbers its type holds
    base-type {: t tn :}
    t tn s" tinyint" s= if  0 255 exit  then
    t tn s" smallint" s= if  -32768 32767 exit  then
    t tn s" int" s= if  -2147483648 2147483647 exit  then
    -9223372036854775807 1- 9223372036854775807 ;
\ a whole number as typed: a sign and digits only (not $10, %101, 'a': the Forth's), in its type's range
: whole-of ( a n col -- v true | msg n false )
    {: a n col | neg x :}
    a n s" -" s-starts? to neg
    neg  a n s" +" s-starts? or if  a n 1 n s-slice to n to a  then   \ (its sign)
    n 0=  a n digits? 0= or if  s" a whole number" false exit  then
    \ (its digits, as they are: string>number took none with a +, nor one a cell can't be trusted with - and its
    \  flag was dropped: such a number was saved as 0)
    a n >seq 0 n 10 digits>number 0= if  s" too large" false exit  then  to x
    neg if  x negate to x  then
    col int-range {: lo hi :}  x lo <  x hi > or if  lo hi s" from {} to {}" format false exit  then
    x true ;
: value-of ( a n col -- v true | msg n false )
    {: a0 n0 col | a n :}  a0 n0 s-trim to n to a
    col class-of {: cls :}
    n 0= if  col required>> if  s" required" false exit  then
        cls as-text = if  col empty-text  else  json-null  then  true exit
    then
    cls as-text = if   \ (its length checked)
        col type-numbers drop {: most :}
        most 0>  a n col text-units most > and if  most s" at most {} characters" format false exit  then
        a n >string drop true exit
    then
    cls as-date = if   \ (as typed: the server reads it - 2026-11-23, 2026-11-23T10:00)
        a n date-seconds 0= if  s" a date (2026-11-23)" false exit  then  drop
        a n >string drop true exit
    then
    cls as-int = if  a n col whole-of exit  then
    cls as-bit = if
        a n s-lower {: l ln :}
        l ln s" on true 1 yes" type-in? if  json-true true exit  then
        l ln s" off false 0 no" type-in? if  json-false true exit  then
        s" yes or no" false exit
    then
    cls as-decimal = if  a n col decimal-ok? if  false exit  then  a n >string drop true exit  then
    a n string>float 0= if  s" a number" false exit  then
    fdup fdup f- f0= 0= if  fdrop s" a number" false exit  then   \ (infinity, NaN: no number the server takes)
    <json-float> true ;
\ the form's value the same as the row's?
: same-value? ( new old col -- flag )
    {: v o col :}
    col class-of {: cls :}
    cls as-text = if   \ (NULL and "" the same: an empty field over a NULL changes nothing)
        v string? if  v string  else  s" "  then
        o string? if  o string  else  s" "  then  s= exit
    then
    cls as-bit = if   \ (NULL as no: "off" over a NULL changes nothing; SQLite's 1 a yes)
        v json-true =  o json-true =  o 1 = or = exit
    then
    v json-null =  o json-null = or if  v o = exit  then
    cls as-date = if
        o string? 0= if  false exit  then
        v string date-seconds 0= if  false exit  then  o string date-seconds 0= if  drop false exit  then  = exit
    then
    cls as-decimal = if   \ (SQLite's: a number, its digits compared)
        o string? if  o string  else  o json-float instance?  o object? 0= or 0= if  false exit  then  o >json  then
        decimal-form  v string decimal-form s= exit
    then
    cls as-float = if
        o json-float instance? 0= if  false exit  then
        v value>> o value>> f= exit
    then
    v string?  o string? and if  v string o string s= exit  then
    v o = ;
PRIVATE>

\ a form (a map of field names to the text typed: a live view's submit, form-params') against the row read before
\ (0: a new one): each column the form has - not the key the server numbers, nor the version, nor a fixed one - as
\ its type's value;
\ the changes (those not the row's already) and the errors (field -> message: "a whole number", "required", "at most
\ 200 characters" ... and the model's validate: word's). No errors: the changes are what model-update takes.
: model-form ( form row m -- changes errors )
    {: form row m | changes errors :}  <map> to changes  <map> to errors
    m columns>> [: {: col :}
        col m writable? 0= if  exit  then
        col fixed>> if  exit  then   \ (the program's to set, never a form's)
        col name>> string form s-at 0= if  exit  then {: text :}
        text string? 0= if  exit  then
        text string col value-of 0= if  col name>> string errors field-error  exit  then {: v :}
        row if  col name>> string row s-at  else  false  then  if  v swap col same-value? if  exit  then  then
        v col name>> string changes s-at!
    ;] each
    m validate>> ?dup if  {: xt :}  changes row errors xt execute  then
    changes errors ;

\ the model declared: its words, named after it - name-get name-find name-count name-insert name-update name-delete
: end-model ( -- )
    ?defining {: m :}
    m key>> 0= if  s" sql.model: a model needs a key: (its primary key)" model-error  then
    m name>> string {: a n :}
    a n a n s" : {s}-get ( key db -- row|0 ) {s} swap model-get ;" format evaluate
    a n a n s" : {s}-find ( query n db -- rows ) {s} swap model-find ;" format evaluate
    a n a n s" : {s}-count ( query n db -- n ) {s} swap model-count ;" format evaluate
    a n a n s" : {s}-select ( q db -- rows ) {s} swap model-select ;" format evaluate
    a n a n s" : {s}-count-of ( q db -- n ) {s} swap model-count-of ;" format evaluate
    a n a n s" : {s}-insert ( row db -- key ) {s} swap model-insert ;" format evaluate
    a n a n s" : {s}-update ( changes row db -- saved? ) {s} swap model-update ;" format evaluate
    a n a n s" : {s}-delete ( row db -- deleted? ) {s} swap model-delete ;" format evaluate
    0 defining ! ;
