\ forms.fs - a form checked against a schema, for a jsondb record: each field's text (a live view's submit, a form's
\ fields as a map) read as its kind - trimmed, a whole number, a flag, a date, an email, one of a list - and what is
\ wrong said for each field. sql.model's model-form, for records that are JSON.
\
\   form-schema task-form
\       field: title text  required  max: 200
\       field: priority int  min: 0  max: 5
\       field: done bool
\       field: due date
\       field: status choice open,claimed,done
\       validate: task-rules            \ ( record errors -- ): checks of the program's own, after the kinds
\   end-form-schema
\   form old task-form schema-form ( -- record errors )   \ old: the record as it was (0 for a new one)
\   errors map-size 0= if  record >json ... db-put  then
IN: jsondb.forms
USING: json accessors calendar ;

TUPLE: form-field  name kind required min max has-min has-max choices ;
TUPLE: schema-def  name fields validate ;

<PRIVATE
0 constant kind-text   1 constant kind-int   2 constant kind-bool   3 constant kind-date   4 constant kind-email
5 constant kind-choice
254 constant email-max   \ (RFC 5321's path, less its brackets)
variable defining
: ?defining ( -- s )  defining @ ?dup 0= abort" jsondb.forms: only between form-schema and end-form-schema" ;
: parsed ( -- a n )  parse-name dup 0= abort" jsondb.forms: a name expected" ;
: last-field ( -- f )  ?defining fields>> dup empty? abort" jsondb.forms: field: first" last ;
: no-kind ( a n -- kind )   \ (an error: no kind given back - the 0 only keeps every way's depth the same)
    s" jsondb.forms: no kind {s} (text int bool date email choice)" format true -rot (abort")  0 ;
: kind-named ( a n -- kind )
    {: a n :}
    a n s" text" s= if  kind-text exit  then  a n s" int" s= if  kind-int exit  then
    a n s" bool" s= if  kind-bool exit  then  a n s" date" s= if  kind-date exit  then
    a n s" email" s= if  kind-email exit  then  a n s" choice" s= if  kind-choice exit  then
    a n no-kind ;
PRIVATE>

\ ---- declaring ----
: form-schema ( "name" -- )
    parsed >string drop rescue-all {: name :}
    name list rescue-all 0 <schema-def> rescue-all {: s :}
    s name string s" constant {s}" format evaluate
    s defining ! ;
\ a field: its name, its kind - text, int, bool, date (2026-11-29), email, or choice and its words (a,b,c)
: field: ( "name" "kind" -- )
    parsed >string drop rescue-all {: name :}  parsed kind-named {: k :}  0 {: cs :}
    k kind-choice = if  parsed s" ," s-split rescue-all to cs  then
    name k false 0 0 false false cs <form-field> rescue-all ?defining fields>> push ;
: required ( -- )  last-field true >>required drop ;   \ the field declared last can't be left empty
\ the least a whole number may be; a text's fewest characters
: min: ( "n" -- )  parsed string>number 0= abort" jsondb.forms: min: a number" {: n :}  last-field n >>min true >>has-min drop ;
\ the most a whole number may be; a text's most characters
: max: ( "n" -- )  parsed string>number 0= abort" jsondb.forms: max: a number" {: n :}  last-field n >>max true >>has-max drop ;
\ ( record errors -- ): the schema's own checks, after each field's kind - field-error says what is wrong
: validate: ( "word" -- )
    parse-name 2dup find-word ?dup 0= if  s" jsondb.forms: no word {s} (defined before the schema)" format true -rot (abort")  then
    nip nip  ?defining swap >>validate drop ;
: end-form-schema ( -- )  ?defining drop  0 defining ! ;

\ ---- checking ----
\ what is wrong with a field, for a form to show beside it
: field-error ( msg n field n errors -- )  {: ma mn fa fn e :}  ma mn >string drop fa fn e s-at! ;

<PRIVATE
: has-min? ( f -- flag )  has-min>> ;   : least ( f -- n )  min>> ;
: has-max? ( f -- flag )  has-max>> ;   : most ( f -- n )  max>> ;
: range-msg ( f -- s len )
    {: f :}
    f has-min? f has-max? and if  f least f most s" from {} to {}" format exit  then
    f has-min? if  f least s" at least {}" format exit  then
    f most s" at most {}" format ;
: digit? ( c -- flag )  {: c :}  c [char] 0 >=  c [char] 9 <= and ;
' digit? byte-class digit-class
: digits-only? ( a n -- flag )  {: a n :}  n 0>  a n >seq digit-class 0 span n = and ;
\ a sign and digits only (not Forth's $3, 'A' or 3.): what a person typed; one past a cell "too large", not an error
: as-int ( a0 n0 f -- v true | msg n false )
    {: a0 n0 f | a n neg :}  a0 to a  n0 to n
    a n s" -" s-starts? to neg
    neg  a n s" +" s-starts? or if  a n 1 n 1- s-slice to n to a  then
    a n digits-only? 0= if  s" a whole number" false exit  then
    a n >seq 0 n 10 digits>number 0= if  s" too large" false exit  then
    neg if  negate  then  {: v :}
    f has-min? if  v f least < if  f range-msg false exit  then  then
    f has-max? if  v f most > if  f range-msg false exit  then  then
    v true ;
: as-text ( a n f -- v true | msg n false )
    {: a n f :}  a n utf8-length {: chars :}
    f has-max? if  chars f most > if  f most s" at most {} characters" format false exit  then  then
    f has-min? if  chars f least < if  f least s" at least {} characters" format false exit  then  then
    a n >string drop true ;
: as-bool ( a n -- v true | msg n false )
    {: a n :}  n 0= if  json-false true exit  then   \ (empty: off - a checkbox not ticked)
    a n s-lower {: l ln :}
    l ln s" on" s=  l ln s" true" s= or  l ln s" 1" s= or  l ln s" yes" s= or  if  json-true true exit  then
    l ln s" off" s=  l ln s" false" s= or  l ln s" 0" s= or  l ln s" no" s= or  if  json-false true exit  then
    s" on or off" false ;
: digits-at ( s from to -- u true | false )  10 digits>number ;
: as-date ( a n -- v true | msg n false )   \ 2026-11-29: a day there is
    {: a n :}  a n >string drop {: s :}
    n 10 <> if  s" a date (2026-11-29)" false exit  then
    a n 4 1 s-slice s" -" s=  a n 7 1 s-slice s" -" s= and 0= if  s" a date (2026-11-29)" false exit  then
    s 0 4 digits-at 0= if  s" a date (2026-11-29)" false exit  then  {: y :}
    s 5 7 digits-at 0= if  s" a date (2026-11-29)" false exit  then  {: mo :}
    s 8 10 digits-at 0= if  s" a date (2026-11-29)" false exit  then  {: d :}
    mo 1 13 within  d 1 >= and  if  d y mo days-in-month <=  else  false  then
    0= if  s" a date there is" false exit  then
    s true ;
: not-in-email? ( c -- flag )   \ a control character, a space, or one an address would need quoted for
    {: c :}  c 33 <  c 127 = or  s\" <>()[]\\,;:\"" >seq c swap index 0>= or ;
' not-in-email? byte-class not-email
: as-email ( a n -- v true | msg n false )   \ something@something.something - one @, a dot after it, none of not-email
    {: a n :}  a n s" @" s-find {: at :}
    n email-max >  at 1 < or  if  s" an email address" false exit  then
    a n not-email s-marked n < if  s" an email address" false exit  then
    a n at 1+ n at - 1- s-slice {: da dn :}
    da dn s" @" s-find 0>=  da dn s" ." s-find 1 < or  da dn s" ." s-ends? or  a n s"  " s-find 0>= or
    if  s" an email address" false exit  then
    a n >string drop true ;
: as-choice ( a n f -- v true | msg n false )
    {: a n f :}  f choices>> [: string a n s= ;] any? if  a n >string drop true exit  then
    [: s" one of: " %s  f choices>> [: {: c i :}  i if  s" , " %s  then  c string %s ;] each-index ;] build string
    false ;
\ a field's text as its kind's value - or what is wrong
: value-of ( a n f -- v true | msg n false )
    {: a0 n0 f :}  a0 n0 s-trim {: a n :}
    f kind>> kind-bool = if  a n as-bool exit  then
    n 0= if  f required>> if  s" required" false exit  then
        f kind>> kind-text = if  s" " >string drop  else  json-null  then  true exit
    then
    f kind>> {: k :}
    k kind-int = if  a n f as-int exit  then
    k kind-date = if  a n as-date exit  then
    k kind-email = if  a n as-email exit  then
    k kind-choice = if  a n f as-choice exit  then
    a n f as-text ;
: copy-of ( m -- m' )  ?dup if  >json json>  else  <map>  then ;   \ (the old record's: the caller's own kept)
PRIVATE>

\ the form (a map of field names to the text typed) against the schema, over the record as it was (0 for a new one):
\ the record with the form's fields read as their kinds - a field the form didn't send as it was (a required one
\ not there in a new record: "required") - and a map of each field that is wrong to its message. The record is new
\ (the old one as it was); a field's text that isn't a string (a list, from a name sent twice) is wrong too.
: schema-form ( form old schema -- record errors )
    {: form old sc | rec errors :}  old copy-of to rec  <map> to errors
    sc fields>> [: {: f :}
        f name>> string {: na nn :}
        na nn form s-at if  {: t :}
            t string? 0= if  s" one value" na nn errors field-error  exit  then
            t string f value-of if  na nn rec s-at!  else  na nn errors field-error  then
        else
            f required>>  na nn rec s-at dup if  nip  then  0= and  if  s" required" na nn errors field-error  then
        then ;] each
    sc validate>> ?dup if  {: xt :}  rec errors xt execute  then
    rec errors ;
