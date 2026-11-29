\ templates.fs - HTML files compiled into Forth words as they load: HTML with holes, read at a glance by a person or a
\ model. Each a word ( v -- ) that adds its HTML to what is being built (html, build), its holes the fields of v.
\
\   <tr id="task-{id}">                       task-row.html: the word task-row ( v -- )
\     <td>{title}</td>
\     <td>{#if done}done{#else}open{/if}</td>
\   </tr>
\
\   templates views                           \ every .html in the folder views/ (beside this file), a word each
\   [: tasks task-table ;] html               ( -- s )
\
\ {name} a field of v (a JSON object: what json> gives), escaped - {a.b} a field of a field; {.} v itself;
\ {#each name}...{/each} each item of a list (the item inside), {#each} v's own; {#if name}...{#else}...{/if} the
\ field there and not false, null, 0, "" or empty; <task-row/> another template's word (or any word ( v -- )), given v
\ - a name with a hyphen, as a custom element's; {{ and }} braces. Nothing else: logic is Forth's, in words.
IN: html.templates
USING: html json system accessors ;

<PRIVATE
: path-part ( v a n -- x true | false )   \ one field of v
    {: v a n :}  v map? 0= if  false exit  then  a n v s-at ;
PRIVATE>

\ ---- what a template's word calls ----
\ the value at the path (a.b.c: a field of a field ...; "." v itself)
: (tpl-field) ( v path n -- x true | false )
    {: v a n | x at :}
    a n s" ." s= if  v true exit  then
    v to x
    begin
        a n s" ." s-find to at
        at 0< if  x a n path-part exit  then
        x a at path-part 0= if  false exit  then  to x
        a n at 1+ n s-slice  to n to a
    again ;
\ the value at the path as text, escaped: a string itself; a whole number in decimal; true as "true"; false, null and
\ none as nothing
: (tpl-url-hole) ( v path n -- )   \ a hole a URL attribute's value begins with: as url-attr= checks it
    (tpl-field) 0= if  exit  then  {: x :}
    x string? if  x string url-text exit  then
    x json-true = if  s" true" url-text exit  then   \ (as a hole anywhere else: an optional link's null is no error)
    x json-false =  x json-null = or if  exit  then
    x json-float instance? if  x value>> f>exact url-text exit  then
    x object? if  true s" template: a URL's hole is a list or an object" (abort")  then
    x number ;
: (tpl-hole) ( v path n -- )
    (tpl-field) 0= if  exit  then  {: x :}
    x string? if  x string text exit  then
    x json-true = if  s" true" text exit  then
    x json-false =  x json-null = or if  exit  then
    x json-float instance? if  x value>> f>exact text exit  then
    x object? if  true s" template: a hole's value is a list or an object (give a field of it)" (abort")  then
    x number ;
\ the value at the path there, and not false, null, 0, "" or an empty list
: (tpl-truthy) ( v path n -- flag )
    (tpl-field) 0= if  false exit  then  {: x :}
    x json-false =  x json-null = or  x 0= or if  false exit  then
    x string?  x list? or if  x length 0<>  exit  then
    true ;
\ the list at the path (none, or not a list: an empty one)
: (tpl-items) ( v path n -- l )
    (tpl-field) 0= if  { } exit  then  dup list? 0= if  drop { }  then ;

<PRIVATE
\ ---- compiling a template: its text into a Forth definition's ----
variable tpl-name   variable tpl-file   variable tpl-text   \ (what is being compiled: for its errors)
: line-at ( at -- n )   \ the template's line the byte at `at` is on
    {: at :}  tpl-text @ at head-slice [: 10 = ;] count 1+ ;
: tpl-error ( at a n -- )
    {: at a n :}  true  tpl-file @ string  at line-at  a n  s" template {s}:{}: {s}" format  (abort") ;

\ literal text as Forth that adds it: s\" ..." raw, in pieces s\" can hold
2000 constant piece-max
\ ---- where a hole is: the template's HTML read as a browser would, up to it ----
\ In text or a quoted attribute's value a hole is escaped; at the start of a URL attribute's value (href, src ...)
\ checked as a URL too; anywhere else - a tag's name, an unquoted value, an on* or style attribute, <script> or
\ <style> - escaping can't make it safe, and the template is refused as it compiles.
0 constant in-text      1 constant tag-opened   2 constant in-tag      3 constant attr-name   4 constant after-name
5 constant before-value 6 constant in-double    7 constant in-single   8 constant unquoted    9 constant in-comment
10 constant in-raw      11 constant end-tag     12 constant in-decl
variable html-state   variable raw-script   \ (in-raw: true inside <script>, false inside <style>)
<bytes> constant tag-name   16 constant tag-max     \ (the tag's name, its first 16 bytes, lower case)
<bytes> constant attr       32 constant attr-max    \ (the attribute's, its first 32)
variable value-start   variable prev1   variable prev2   variable prev3   \ (no byte of the value yet but what a
variable in-entity                                       \ browser drops before a URL; the bytes before; in an &...;)
: space? ( c -- flag )  {: c :}  c 32 =  c 9 = or  c 10 = or  c 13 = or  c 12 = or ;
: letter? ( c -- flag )  32 or [char] a [char] z 1+ within ;
: lower ( c -- c' )  dup [char] A [char] Z 1+ within if  32 or  then ;
: add-to ( c name max -- )  {: c name mx :}  name length mx < if  c lower name push  then ;
: start-attr ( c -- )  attr clear  attr attr-max add-to  attr-name html-state ! ;
: tag-is? ( a n -- flag )  tag-name b-data 2swap s= ;
: tag-ends ( -- )   \ a start tag's > : <script> and <style> hold raw text till their end tag
    s" script" tag-is? if  true raw-script !  in-raw html-state ! exit  then
    s" style" tag-is? if  false raw-script !  in-raw html-state ! exit  then
    in-text html-state ! ;
: ahead? ( a n i s sn -- flag )   \ s at i of the text (case ignored)
    {: a n i sa sn :}  i sn + n > if  false exit  then
    a n i sn s-slice s-lower {: l ln :}  l ln sa sn s=  l dispose ;
\ a byte of a quoted value: is the value still at its start - where a hole is a URL's beginning, and checked? A
\ browser drops the spaces and control characters before a URL, and reads &#9; as one of them: a character
\ reference there is passed over (one that is no blank only has the hole checked that needn't have been)
: entity-char? ( c -- flag )  {: c :}  c letter?  c [char] 0 [char] 9 1+ within or  c [char] # = or ;
: value-byte ( c -- )
    {: c :}  value-start @ 0= if  exit  then
    in-entity @ if
        c entity-char? if  exit  then
        false in-entity !  c [char] ; = if  exit  then
    then
    c [char] & = if  true in-entity !  exit  then
    c 32 > if  false value-start !  then ;
\ raw text's end tag at i (the < before it read): its name whole - </scriptx> is no </script>, and what follows it
\ is script still
: raw-ends? ( a n i -- flag )
    {: a n i :}  raw-script @ if  s" /script"  else  s" /style"  then {: ta tn :}
    a n i ta tn ahead? 0= if  false exit  then
    i tn + n >= if  true exit  then
    s\" >/ \t\n\r\x0c"  a n i tn + 1 s-slice  s-find 0>= ;
: step ( a n c i -- )   \ the text's byte c, at i, read
    {: a n c i :}
    html-state @ case
        in-text of  c [char] < = if  tag-name clear  tag-opened html-state !  then  endof
        tag-opened of
            c letter? if  c tag-name tag-max add-to  else
            tag-name empty? if
                c [char] / = if  end-tag html-state !  else  c [char] ! = if  in-decl html-state !  else
                in-text html-state !  then then
            else  c [char] > = if  tag-ends  else  in-tag html-state !  then  then then  endof
        in-tag of  c [char] > = if  tag-ends  else  c space?  c [char] / = or 0= if  c start-attr  then  then  endof
        attr-name of
            c [char] = = if  before-value html-state !  else  c [char] > = if  tag-ends  else
            c space? if  after-name html-state !  else  c [char] / = if  in-tag html-state !  else
            c attr attr-max add-to  then then then then  endof
        after-name of
            c [char] = = if  before-value html-state !  else  c [char] > = if  tag-ends  else
            c space? 0= if  c start-attr  then then then  endof
        before-value of
            true value-start !  false in-entity !
            c [char] " = if  in-double html-state !  else  c [char] ' = if  in-single html-state !  else
            c [char] > = if  tag-ends  else  c space? 0= if  unquoted html-state !  then then then then  endof
        in-double of  c [char] " = if  in-tag html-state !  else  c value-byte  then  endof
        in-single of  c [char] ' = if  in-tag html-state !  else  c value-byte  then  endof
        unquoted of  c space? if  in-tag html-state !  else  c [char] > = if  tag-ends  then  then  endof
        end-tag of  c [char] > = if  in-text html-state !  then  endof
        in-decl of
            c [char] - =  prev1 @ [char] - = and  prev2 @ [char] ! = and if  in-comment html-state !  else
            c [char] > = if  in-text html-state !  then  then  endof
        in-comment of   \ (ended by --> and, as a browser has it, by --!> too)
            c [char] > = if
                prev1 @ [char] - =  prev2 @ [char] - = and
                prev1 @ [char] ! =  prev2 @ [char] - = and  prev3 @ [char] - = and  or if  in-text html-state !  then
            then  endof
        in-raw of  c [char] < = if
            raw-script @  a n i 1+ s" !--" ahead? and if   \ (<!-- in a script: a browser's escaped states, where the
                i s" <!-- inside a <script> (a browser may read past its </script>: leave it out)" tpl-error  \  first
            then                                                                                             \  </script> may not end it)
            a n i 1+ raw-ends? if  end-tag html-state !  then  then  endof
    endcase
    prev2 @ prev3 !  prev1 @ prev2 !  c prev1 ! ;
: scan ( a n -- )  {: a n :}  a n >seq [: {: c i :}  a n c i step ;] each-index ;
: attr-is? ( a n -- flag )  attr b-data 2swap s= ;
: url-attr? ( -- flag )   \ an attribute whose value is a URL a browser follows or loads
    s" href src action formaction poster data cite background longdesc manifest codebase icon usemap xlink:href ping"
    s"  " s-split {: l :}  false  l [: string attr-is? or ;] each ;
\ how the hole here is written: 0 as text, 1 as a URL - else the template is refused, saying why
: hole-kind ( at -- 0 | 1 )
    {: at :}
    html-state @ {: st :}
    st in-text =  st in-comment = or  st in-decl = or if  0 exit  then
    st in-raw = if  at s" a hole inside <script> or <style> (give it data some other way: a data- attribute)" tpl-error  then
    st in-double =  st in-single = or 0= if
        at s\" a hole inside a tag but not in a quoted attribute value (write name=\"{x}\")" tpl-error  then
    attr b-data s" on" s-starts?   \ (onclick ...: script)
    s" style" attr-is? or  s" srcdoc" attr-is? or if
        at attr b-data s" a hole in {s}=: script, style or HTML there isn't made safe by escaping" format tpl-error  then
    url-attr? value-start @ and if  1 exit  then   \ (every hole before the value's first literal byte checked as a URL:
    0 ;                                         \  {#else}'s, the one after an empty one - a hole may give nothing)
: %quoted ( c -- )   \ a byte as s\" holds it
    {: c :}
    c [char] " =  c [char] \ = or if  [char] \ %c  c %c  exit  then
    c 10 = if  s\" \\n" %s  exit  then
    c 13 = if  s\" \\r" %s  exit  then
    c 9 = if  s\" \\t" %s  exit  then
    c 32 < if  c s" \x{02x}" format %s  exit  then
    c %c ;
: literal ( a n -- )
    {: a n | from :}
    a n scan
    begin  from n <  while
        s\" s\\\" " %s
        a n from piece-max s-slice >seq [: %quoted ;] each
        s\" \" html:raw " %s
        from piece-max + to from
    repeat ;

: path-char? ( c -- flag )
    {: c :}  c [char] a [char] z 1+ within  c [char] A [char] Z 1+ within or  c [char] 0 [char] 9 1+ within or
    c [char] _ = or  c [char] - = or  c [char] . = or ;
[: path-char? 0= ;] byte-class not-path
: ?path ( a n at -- )   \ a hole's path: letters, digits, _ - .
    {: a n at :}
    n 0= if  at s" an empty hole" tpl-error  then
    a n not-path s-marked n < if  at a n s" a hole's path is letters, digits, _ - and . (not {s})" format tpl-error  then ;

variable nesting   \ each blocks within each other: the item's local v0, v1 ...
: v ( -- )  nesting @ s" v{} " format {: s n :}  s n %s  s dispose ;   \ the value in scope
: path-arg ( a n -- )  {: a n :}  s\" s\" " %s  a n %s  s\" \" " %s ;

\ the blocks open (a list of their kinds: each, if, else) and where each began
create blocks 64 cells allot   create block-at 64 cells allot   variable nblocks
1 constant each-block   2 constant if-block   3 constant else-block
: open-block ( kind at -- )
    {: kind at :}
    nblocks @ 64 = if  at s" blocks within each other too deep" tpl-error  then
    kind blocks nblocks @ cells + !  at block-at nblocks @ cells + !  1 nblocks +! ;
: top-block ( -- kind )  nblocks @ 0= if  0  else  blocks nblocks @ 1- cells + @  then ;
: close-block ( -- )  -1 nblocks +! ;

\ A block's branches are read one after the other, but only one is written (or the body none, once, many times): so
\ where a hole is after a block is where each branch leaves it. The scan's state is kept as a block opens, put back
\ for {#else}, and at its end each way through must leave the HTML in one place - the same state, attribute and tag
\ (else refused: a hole after it could be in another place than the one it was checked for); a value's start is
\ where any branch may leave it. A block that opens inside a tag but outside a quoted value is refused outright.
8 constant snap-cells   56 constant snap-bytes   \ (state raw value-start entity prev1-3 attr-length; attr, tag-name)
create opened-snaps 64 snap-cells cells snap-bytes + * allot
create branch-snaps 64 snap-cells cells snap-bytes + * allot
create taken-else 64 cells allot
: snap-at ( base -- addr )  nblocks @ 1- snap-cells cells snap-bytes + * + ;
: snap ( addr -- )
    {: p :}  html-state @ p !  raw-script @ p cell+ !  value-start @ p 2 cells + !  in-entity @ p 3 cells + !
    prev1 @ p 4 cells + !  prev2 @ p 5 cells + !  prev3 @ p 6 cells + !
    attr length p 7 cells + !  attr b-data p snap-cells cells + swap move
    tag-name b-data p snap-cells cells + attr-max + swap move  tag-name length p snap-cells cells + attr-max + tag-max + c! ;
: unsnap ( addr -- )
    {: p :}  p @ html-state !  p cell+ @ raw-script !  p 2 cells + @ value-start !  p 3 cells + @ in-entity !
    p 4 cells + @ prev1 !  p 5 cells + @ prev2 !  p 6 cells + @ prev3 !
    attr clear  p snap-cells cells + p 7 cells + @ attr b-append
    tag-name clear  p snap-cells cells + attr-max +  p snap-cells cells + attr-max + tag-max + c@  tag-name b-append ;
: in-a-tag? ( state -- flag )   \ (the attribute and the tag's name matter only there)
    {: st :}  st in-text <>  st in-comment <> and  st in-raw <> and ;
: same-place? ( addr -- flag )   \ the scan now where it was then: its state, and in a tag its attribute and name
    {: p :}  p @ html-state @ =  p cell+ @ raw-script @ = and  0= if  false exit  then
    html-state @ in-a-tag? 0= if  true exit  then
    p snap-cells cells + p 7 cells + @  attr b-data  s=
    p snap-cells cells + attr-max +  p snap-cells cells + attr-max + tag-max + c@  tag-name b-data  s= and ;
: merged ( addr at -- )   \ a block's end: the way through it now, and the one kept, in one place - else refused
    {: p at :}
    p same-place? 0= if  at s" a block whose ways through leave the HTML in different places (a tag, an attribute or a quote opened or closed in one of them)" tpl-error  then
    p 2 cells + @ value-start @ or value-start !   \ (a value's start, if any way leaves it there)
    p 3 cells + @ in-entity @ <> if  false in-entity !  true value-start !  then
    p 4 cells + @ prev1 @ <> if  0 prev1 !  0 prev2 !  0 prev3 !  then ;
: block-may-open ( at -- )
    {: at :}  html-state @ {: st :}
    st in-text =  st in-double = or  st in-single = or  st in-raw = or  st in-comment = or  0= if
        at s" a block inside a tag, outside a quoted value (open it before the tag, or inside the value's quotes)" tpl-error
    then ;
: tag ( a n at -- )   \ {...}'s inside: a hole, or a block's start, else or end
    {: a n at :}
    a n s-trim to n to a
    a n s" #each" s-starts? if
        a n 5 n s-slice s-trim {: pa pn :}  pn 0= if  s" ." to pn to pa  then
        pa pn at ?path
        v pa pn path-arg  s" html.templates:(tpl-items) forth:[: " %s
        1 nesting +!  s" forth:{: " %s v s" :} " %s
        at block-may-open  each-block at open-block  opened-snaps snap-at snap exit
    then
    a n s" #if" s-starts? if
        a n 3 n s-slice s-trim {: qa qn :}  qa qn at ?path
        v qa qn path-arg  s" html.templates:(tpl-truthy) forth:if " %s
        at block-may-open  if-block at open-block  opened-snaps snap-at snap
        false taken-else nblocks @ 1- cells + ! exit
    then
    a n s" #else" s= if
        top-block if-block <> if  at s" {#else} with no {#if} open" tpl-error  then
        s" forth:else " %s
        branch-snaps snap-at snap  opened-snaps snap-at unsnap   \ (the else read from where the if began)
        true taken-else nblocks @ 1- cells + !
        else-block blocks nblocks @ 1- cells + ! exit
    then
    a n s" /each" s= if
        top-block each-block <> if  at s" {/each} with no {#each} open" tpl-error  then
        s" forth:;] forth:each " %s  -1 nesting +!
        opened-snaps snap-at at merged  close-block exit
    then
    a n s" /if" s= if
        top-block dup if-block <>  swap else-block <> and if  at s" {/if} with no {#if} open" tpl-error  then
        s" forth:then " %s
        taken-else nblocks @ 1- cells + @ if  branch-snaps  else  opened-snaps  then snap-at at merged  close-block exit
    then
    a n s" #" s-starts?  a n s" /" s-starts? or if  at a n s" no such block: {{{s}}}" format tpl-error  then
    a n at ?path
    at hole-kind {: url? :}
    v a n path-arg  url? if  s" html.templates:(tpl-url-hole) " %s  else  s" html.templates:(tpl-hole) " %s  then ;

\ a component: <name-with-hyphen/> at i - its length (0: none there)
: name-char? ( c -- flag )  {: c :}  c [char] a [char] z 1+ within  c [char] 0 [char] 9 1+ within or  c [char] - = or ;
' name-char? byte-class name-chars
[: 32 = ;] byte-class blanks
: component-at ( in i -- len )
    {: in i :}  in name-chars i 1+ span {: j :}   \ (where its name ends)
    [char] - in i 1+ index-from {: hyphen :}
    hyphen 0<  hyphen j >= or if  0 exit  then   \ (no hyphen in it: an element of HTML's)
    in blanks j span to j
    in string j 2 s-slice s" />" s= 0= if  0 exit  then
    j 2 + i - ;
: component ( name n at -- )
    {: a n at :}
    a n find-word 0= if  at a n s" <{s}/>: no word of that name (a template, or a word ( v -- ), defined before)" format tpl-error  then
    v a n %s  32 %c ;

\ the template's text as the body of a Forth definition ( v0 -- ): what it adds, a piece at a time
: ordinary? ( c -- flag )  {: c :}  c [char] { =  c [char] } = or  c [char] < = or  0= ;   ' ordinary? byte-class ordinary
: body ( a n -- )
    {: a n | in i from :}  a n >seq to in
    0 nblocks !  0 nesting !  in-text html-state !  0 prev1 !  0 prev2 !  0 prev3 !  false in-entity !
    begin  in ordinary i span to i   i n <  while   \ (at the next { } or <: the text up to it is as it is)
        i in nth {: c :}
        c [char] { =  if
            a n from i from - s-slice literal
            in i 1+ [char] { item-at? if
                s" {" literal  i 2 + to i  i to from
            else
                [char] } in i index-from {: j :}
                j 0< if  i s" a { not closed by }" tpl-error  then
                a n  i 1+  j i - 1-  s-slice  i tag
                j 1+ to i  i to from
            then
        else c [char] } =  if
            a n from i from - s-slice literal
            in i 1+ [char] } item-at? if  i 2 + to i  else  i 1+ to i  then
            s" }" literal  i to from
        else   \ (a <)
            in i component-at {: len :}
            len if
                a n from i from - s-slice literal
                a n  i 1+  len 3 -  s-slice s-trim  i component
                i len + to i  i to from
            else  i 1+ to i  then
        then then
    repeat
    a n from n s-slice literal
    nblocks @ if  block-at nblocks @ 1- cells + @  s" a block not closed (its {/...} missing)" tpl-error  then ;

\ the Forth text of the template's word: `: name ( v0 -- )  {: v0 :}  ... ;` (or `:noname ...` for is)
: (definition) ( text n name n noname? -- s )
    {: ta tn na nn noname? :}
    [:  noname? if  s" :noname ( v0 -- ) " %s  else  s" : " %s  na nn %s  s"  ( v0 -- ) " %s  then
        s" forth:{: v0 :} " %s  ta tn body  s" ; " %s ;] build ;
\ (atomically: the scan's state - where in the HTML, the blocks open - is the node's, not each handler's)
: compiling ( text n name n file n -- )   \ (what is being compiled, for errors)
    {: ta tn na nn fa fn :}
    na nn >string drop tpl-name !  fa fn >string drop tpl-file !  ta tn >string drop tpl-text ! ;
: definition ( text n name n file n noname? -- s )   \ (atomically: the names its errors give, and the scan, the node's)
    {: ta tn na nn fa fn noname? :}  [: ta tn na nn fa fn compiling  ta tn na nn noname? (definition) ;] atomically ;
: name-of ( path n -- name n )   \ its file's name without .html
    {: a n :}  a n s" /" s-find-last {: at :}
    a n at 1+ n s-slice {: fa fn :}
    fa fn s" .html" s-ends? if  fn 5 - to fn  then
    fa fn ;
: beside ( path n -- s len )   \ a path from the folder of the file being read (one from / as it is)
    {: a n :}  a n s" /" s-starts? if  a n >string exit  then
    source-dir s" /" s+  a n s+ ;
PRIVATE>

\ a template's word, defined from its text: name ( v -- ) in the current vocabulary
: template-text ( text n name n -- )
    {: ta tn na nn :}  ta tn na nn na nn false definition string evaluate ;
\ the template in the file (a path from the folder of the file being read): a word of the file's name, without .html
: template-file ( path n -- )
    {: pa pn :}  pa pn beside {: fa fn :}
    fa fn read-file {: ta tn :}
    fa fn name-of {: na nn :}
    ta tn na nn fa fn false definition string evaluate ;
\ every .html in the folder: a word each - all declared first, so one may use another whatever their order
: templates-in ( dir n -- )
    {: da dn | names :}  da dn beside {: fa fn :}
    fa fn dir-list [: string s" .html" s-ends? ;] filter to names
    names [: string name-of s" defer {s} ( v -- )" format evaluate ;] each
    names [: string {: ea en :}
        fa fn s" /" s+  ea en s+ {: pa pn :}
        pa pn read-file {: ta tn :}
        pa pn name-of {: na nn :}
        ta tn na nn pa pn true definition string evaluate   \ (:noname ... ; - its xt the deferred word's)
        na nn find-word >body ! ;] each ;
: template ( "path" -- )  parse-name template-file ;     \ template views/task-row.html
: templates ( "dir" -- )  parse-name templates-in ;      \ templates views
