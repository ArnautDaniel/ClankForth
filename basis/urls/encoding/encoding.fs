\ encoding.fs - URLs' %-escapes (RFC 3986): text taken out of a path or a query, and put into one.
\   s" a%20b+c" url-decode ( -- s len )  "a b c"        s" a b&c" url-encode ( -- s len )  "a%20b%26c"
IN: urls.encoding

<PRIVATE
32 constant space-char
\ every byte itself but + a space: a query's text through it (translate) before its escapes - %2B is a +
: plus-as-space ( -- table )  <bytes> {: t :}  256 0 do  i [char] + = if  space-char  else  i  then  t b-push  loop  t ;
plus-as-space " " like permanent constant plus-table
\ a new string: each %HH the byte, and (plus? set) each + a space; a % with no two hex digits kept as it is.
\ From one % to the next: what is between them added whole.
: decode ( a n plus? -- s len )
    {: a n plus? :}
    a n s" %" s-find 0<  a n s" +" s-find 0<  plus? 0= or  and if  a n >string exit  then   \ (nothing to decode: most)
    [: a n >seq {: in | at pct :}
       plus? if  in plus-table translate to in  then   \ (one pass in C: it was a quotation a byte, and a copy)
       begin  [char] % in at index-from to pct  pct 0>=  while
           in at pct %part
           pct 2 + n <  if  in  pct 1+  pct 3 +  16 digits>number  else  false  then
           if  %c  pct 3 + to at  else  [char] % %c  pct 1+ to at  then
       repeat
       in at n %part ;] build string ;
: unreserved? ( c -- flag )   \ kept as it is in a URL: letters, digits, - . _ ~
    {: c :}  c [char] a [char] z 1+ within  c [char] A [char] Z 1+ within or  c [char] 0 [char] 9 1+ within or
    c [char] - = or  c [char] . = or  c [char] _ = or  c [char] ~ = or ;
[: unreserved? 0= ;] byte-class reserved
: hex-digit ( n -- c )  dup 10 < if  [char] 0 +  else  [char] A + 10 -  then ;
: %escaped ( c -- )  [char] % %c  dup 4 rshift hex-digit %c  15 and hex-digit %c ;
PRIVATE>
: url-decode ( a n -- s len )  true decode ;     \ a query's: + is a space (a new string)
: path-decode ( a n -- s len )  false decode ;   \ a path's: + is itself
\ every byte but letters, digits and - . _ ~ as %HH (a new string): a query's value, or a path's segment
: url-encode ( a n -- s len )   \ (a run of bytes kept as they are, added whole; then one escaped - it was a `format`
    {: a n :}                       \  each, a string made and let go for every byte escaped)
    [: a n >seq {: in | at k :}
       begin  at n <  while
           a n at n at - s-slice reserved s-marked to k
           in at at k + %part  at k + to at
           at n < if  at in nth %escaped  at 1+ to at  then
       repeat ;] build string ;
