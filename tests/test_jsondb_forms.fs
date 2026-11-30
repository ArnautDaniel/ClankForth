\ jsondb.forms (basis/jsondb/forms): a form against a schema - each kind read and checked, what is wrong said for
\ each field, a field not sent as it was, required, the schema's own checks
IN: test-jsondb-forms
USING: tester json jsondb.forms ;

: no-urgent-done ( record errors -- )   \ (the schema's own: a done task has no priority above 3)
    {: r e :}  s" done" r json-bool@ 0= if  exit  then  0= if  exit  then
    s" priority" r json-int@ 0= if  exit  then  3 > if  s" not above 3 once done" s" priority" e field-error  then ;
form-schema task-form
    field: title text  required  max: 10
    field: priority int  min: 0  max: 5
    field: done bool
    field: due date
    field: email email
    field: status choice open,claimed,done
    validate: no-urgent-done
end-form-schema

: checked ( form-json n old -- record errors )  {: a n old :}  a n json> old task-form schema-form ;
: err ( errors field n -- a n )  {: e fa fn :}  fa fn e s-at if  string  else  s" "  then ;

testing a whole form: each field its kind's value - text trimmed, a number, a flag, a date, an email, a choice
: good ( -- a n )  s\" {\"title\":\"  Fix it \",\"priority\":\"2\",\"done\":\"on\",\"due\":\"2026-11-29\",\"email\":\"a@b.org\",\"status\":\"open\"}" ;
T{ good 0 checked  map-size  swap >json s\" {\"title\":\"Fix it\",\"priority\":2,\"done\":true,\"due\":\"2026-11-29\",\"email\":\"a@b.org\",\"status\":\"open\"}" s= -> 0 true }T

testing what is wrong, each field its message
: bad ( -- a n )  s\" {\"title\":\"far too long a title\",\"priority\":\"9\",\"done\":\"maybe\",\"due\":\"2026-02-30\",\"email\":\"no at sign\",\"status\":\"gone\"}" ;
T{ bad 0 checked nip map-size -> 6 }T
T{ bad 0 checked nip  s" title" err s" at most 10 characters" s= -> true }T
T{ bad 0 checked nip  s" priority" err s" from 0 to 5" s= -> true }T
T{ bad 0 checked nip  s" done" err s" on or off" s= -> true }T
T{ bad 0 checked nip  s" due" err s" a date there is" s= -> true }T
T{ bad 0 checked nip  s" email" err s" an email address" s= -> true }T
T{ bad 0 checked nip  s" status" err s" one of: open, claimed, done" s= -> true }T
T{ s\" {\"priority\":\"two\",\"due\":\"29/11/2026\"}" 0 checked nip  dup s" priority" err s" a whole number" s=  swap s" due" err s" a date (2026-11-29)" s= -> true true }T

testing required: a new record without it, or it emptied; an old record's kept when the form doesn't send it
T{ s\" {\"priority\":\"1\"}" 0 checked nip  s" title" err s" required" s= -> true }T
T{ s\" {\"title\":\"   \"}" 0 checked nip  s" title" err s" required" s= -> true }T
: old-rec ( -- m )  s\" {\"title\":\"Old\",\"priority\":4,\"owner\":\"ann\"}" json> ;
T{ s\" {\"priority\":\"1\"}" old-rec checked map-size  swap >json s\" {\"title\":\"Old\",\"priority\":1,\"owner\":\"ann\"}" s= -> 0 true }T
testing a field emptied: not required, null (text: ""); a checkbox not ticked (empty, or "off"): false
T{ s\" {\"title\":\"x\",\"priority\":\"\",\"email\":\"\",\"done\":\"\"}" 0 checked drop  >json s\" {\"title\":\"x\",\"priority\":null,\"done\":false,\"email\":null}" s= -> true }T   \ (the schema's order)
testing a name sent twice (a list): wrong; the schema's own check, after the kinds
T{ s\" {\"title\":[\"a\",\"b\"]}" 0 checked nip  s" title" err s" one value" s= -> true }T
T{ s\" {\"title\":\"x\",\"priority\":\"5\",\"done\":\"on\"}" 0 checked nip  s" priority" err s" not above 3 once done" s= -> true }T

testing a whole number as a person types it: a sign and digits - not Forth's $3, 'A' or #4; one past a cell "too large"
: prio ( text n -- a n )   \ the message for priority, "" if none
    {: a n :}  [: s\" {\"title\":\"x\",\"priority\":\"" %s  a n %s  s\" \"}" %s ;] build string  0 checked nip  s" priority" err ;
T{ s" $3" prio s" a whole number" s=  s" 'A'" prio s" a whole number" s=  s" #4" prio s" a whole number" s= -> true true true }T
T{ s" 18446744073709551619" prio s" too large" s= -> true }T
T{ s" +4" prio nip  s" -0" prio nip -> 0 0 }T
T{ s\" {\"title\":\"x\",\"priority\":\"+4\"}" 0 checked drop  s" priority" rot json-int@ drop -> 4 }T
testing a bound of -1 (it was kept as 0: none)
form-schema neg-form
    field: t int  min: -1  max: -1
end-form-schema
: t-err ( text n -- a n )
    {: a n :}  [: s\" {\"t\":\"" %s  a n %s  s\" \"}" %s ;] build string json> 0 neg-form schema-form nip  s" t" err ;
T{ s" -1000" t-err s" from -1 to -1" s=  s" 99" t-err s" from -1 to -1" s=  s" -1" t-err nip -> true true 0 }T
testing an email: no control character, space, or what an address would quote (a header's line put in it, markup)
: email-err ( text n -- a n )
    {: a n :}  [: s\" {\"title\":\"x\",\"email\":\"" %s  a n %s  s\" \"}" %s ;] build string  0 checked nip  s" email" err ;
T{ s\" a\\r\\nBcc:x@b.c" email-err s" an email address" s=  s" <script>@b.c" email-err s" an email address" s= -> true true }T
T{ s" ann.lee+q@example.org" email-err nip -> 0 }T

testing a schema said wrong: an error as it is read
T{ [: s" form-schema f2  field: x float  end-form-schema" evaluate ;] catch 0<> -> true }T
0 jsondb.forms.private:defining !

test-summary
