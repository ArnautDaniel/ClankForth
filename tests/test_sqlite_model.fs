\ sql.model over SQLite (basis/sql/model, basis/sqlite): a table's words from its declaration against a SQLite
\ database - get, find (jsondb's query shape: where, sort, paging), count, insert (the key it numbers back), update
\ and delete checked by the old values, a form; a model with a rowversion refused
IN: test-sqlite-model
USING: tester json json.query accessors sqlite sql.model ;

s" :memory:" sqlite-open constant db
s" CREATE TABLE tasks (TaskId INTEGER PRIMARY KEY, Title TEXT NOT NULL, Status TEXT, Priority INTEGER, Done BOOLEAN)"
    0 db sqlite-exec drop
s" CREATE TABLE notes (NoteId TEXT PRIMARY KEY, Body TEXT)" 0 db sqlite-exec drop
s\" CREATE TABLE \"odd\"\"name\" (Id INTEGER PRIMARY KEY, \"Price]\" DECIMAL(10,2))" 0 db sqlite-exec drop

model task tasks
    key: TaskId integer identity
    column: Title text
    required
    column: Status text
    column: Priority integer
    column: Done boolean
end-model
model note notes
    key: NoteId text
    column: Body text
end-model
model priced odd"name
    key: Id integer identity
    column: Price] decimal(10,2)
end-model
model versioned tasks
    key: TaskId integer identity
    column: Title text
    version: RowVer
end-model

: row ( json n -- map )  json> ;
: titles ( rows -- s len )   \ their titles, joined by commas
    {: rows :}  [: rows [: {: r i :}  i if  [char] , %c  then  s" Title" r s-at drop string %s ;] each-index ;] build
    string  rows json-free ;

: field= ( key name n a n -- flag )   \ the row's field is that text
    {: k na nn a n :}  k db task-get {: r :}  na nn r s-at drop string a n s=  r json-free ;
: field ( key name n -- x )  {: k na nn :}  k db task-get {: r :}  na nn r s-at drop  r json-free ;

testing insert: the key SQLite numbers given back (RETURNING); the columns given, an identity key's left out
T{ s\" {\"Title\":\"write it\",\"Status\":\"open\",\"Priority\":3,\"TaskId\":77}" row db task-insert -> 1 }T
T{ s\" {\"Title\":\"test it\",\"Status\":\"open\",\"Priority\":5}" row db task-insert -> 2 }T
T{ s\" {\"Title\":\"ship it\",\"Status\":\"review\",\"Priority\":1}" row db task-insert -> 3 }T
T{ s\" {\"Title\":\"50%_off\",\"Status\":null,\"Priority\":2}" row db task-insert -> 4 }T
T{ s\" {\"NoteId\":\"n1\",\"Body\":\"hello\"}" row db note-insert string s" n1" s= -> true }T   \ (a key of its own: given back)

testing get: by its key; one not there 0
T{ 2 s" Title" s" test it" field= -> true }T
T{ 9 db task-get -> 0 }T

testing find: where (a value, an operator, null, in, contains - its % and _ as themselves), sort, paging
T{ s\" {\"where\":{\"Status\":\"open\"},\"sort\":[\"-Priority\"]}" db task-find titles s" test it,write it" s= -> true }T
T{ s\" {\"where\":{\"Priority\":{\">=\":2,\"<\":5}},\"sort\":[\"Title\"]}" db task-find titles s" 50%_off,write it" s= -> true }T
T{ s\" {\"where\":{\"Status\":null}}" db task-find titles s" 50%_off" s= -> true }T
T{ s\" {\"where\":{\"Status\":{\"in\":[\"review\",\"open\"]}},\"sort\":[\"TaskId\"]}" db task-find titles s" write it,test it,ship it" s= -> true }T
T{ s\" {\"where\":{\"Title\":{\"contains\":\"%_\"}}}" db task-find titles s" 50%_off" s= -> true }T
T{ s\" {\"where\":{\"Title\":{\"contains\":\"T I\"}}}" db task-find titles s" test it" s= -> true }T   \ (LIKE: no case)
T{ s\" {\"sort\":[\"TaskId\"],\"offset\":1,\"limit\":2}" db task-find titles s" test it,ship it" s= -> true }T
T{ s\" {\"sort\":[\"TaskId\"],\"offset\":3}" db task-find titles s" 50%_off" s= -> true }T
T{ s\" {\"limit\":0}" db task-find titles s" " s= -> true }T
T{ [: s\" {\"where\":{\"Secret\":1}}" db task-find ;] catch  error-message s" no column Secret" s-find 0> -> -1 true }T
testing ... in Forth (json.query), and counted
T{ [: s" open" s" Status" where$= ;] query db task-count-of -> 2 }T
T{ s\" {\"where\":{\"Status\":{\"exists\":true}}}" db task-count -> 3 }T

testing update: saved if the row is as it was read (the old values of the columns changed); not if it changed since
: saved? ( changes n key -- flag )   \ the row read, then changed as `changes` says
    {: ca cn k :}  k db task-get {: r :}  ca cn row r db task-update  r json-free ;
T{ s\" {\"Status\":\"done\",\"Done\":true}" 1 saved? -> true }T
T{ 1 s" Status" s" done" field=  1 s" Done" field -> true 1 }T
: lost-update ( -- flag )   \ read; someone else changes it; the change made on what was read: refused
    2 db task-get {: r :}
    s" UPDATE tasks SET Status = 'taken' WHERE TaskId = 2" 0 db sqlite-exec drop
    s\" {\"Status\":\"mine\"}" row r db task-update  r json-free ;
T{ lost-update -> false }T
T{ s\" {}" 3 saved? -> true }T   \ (nothing changed: nothing sent)
T{ [: s\" {\"TaskId\":5}" 3 saved? ;] catch  error-message s" isn't the key" s-find 0> -> -1 true }T

testing delete: if it is as it was read
: deleted? ( key -- flag )  {: k :}  k db task-get {: r :}  r db task-delete  r json-free ;
T{ 3 deleted? -> true }T
T{ 3 db task-get -> 0 }T
T{ s\" {\"Body\":\"bye\"}" row s\" {\"NoteId\":\"n1\",\"Body\":\"hello\"}" row db note-update -> true }T

testing in a transaction: the model's words given the session
: two-in-one ( tx -- )
    {: tx :}  s\" {\"Title\":\"a\"}" row tx task-insert drop  s\" {\"Title\":\"b\"}" row tx task-insert drop ;
T{ ' two-in-one db sqlite-transaction  s" {}" db task-count -> 5 }T
: half-done ( tx -- )  {: tx :}  s\" {\"Title\":\"c\"}" row tx task-insert drop  true s" no" (abort") ;
T{ [: ['] half-done db sqlite-transaction ;] catch 0<>  s" {}" db task-count -> true 5 }T

testing a form: a SQLite type's values (integer, boolean); a boolean's 1 the same as on
: form-errors ( form n key -- changes errors )  {: fa fn k :}  fa fn row  k db task-get  task model-form ;
T{ s\" {\"Priority\":\"x\",\"Title\":\"\"}" 1 form-errors map-size swap map-size -> 2 0 }T
T{ s\" {\"Done\":\"on\",\"Priority\":\"3\"}" 1 form-errors map-size swap map-size -> 0 0 }T   \ (as the row has them)
: done-off ( -- n flag )   \ the errors, and Done changed to false
    s\" {\"Done\":\"off\"}" 1 form-errors map-size {: c n :}  n  s" Done" c s-at drop json-false = ;
T{ done-off -> 0 true }T

testing names with SQLite's quote or SQL Server's bracket in them: quoted as SQLite quotes ("", ] as it is)
T{ s\" {\"Price]\":12.5}" row db priced-insert -> 1 }T
T{ 1 db priced-get json-free -> }T
testing a decimal SQLite gives back as a number: the same as its text in a form ("12.50" is 12.5) - no change
: price-change ( text n -- n )   \ the changes a form of that price makes
    {: a n :}  [: s" Price]" %s ;] build {: k :}  <map> {: f :}  a n >string drop k string f s-at!
    f  1 db priced-get  priced model-form map-size {: c e :}  c map-size ;
T{ s" 12.50" price-change -> 0 }T
T{ s" 13" price-change -> 1 }T

testing a model with a rowversion: SQL Server's - refused here
T{ [: 1 db versioned-get ;] catch  error-message s" version: is SQL Server's" s-find 0> -> -1 true }T

db sqlite-close

test-summary
