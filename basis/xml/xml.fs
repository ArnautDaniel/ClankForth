\ xml.fs - text made safe for XML (a spreadsheet's cells, a document's runs): & < > " ' as entities, and the control
\ bytes XML 1.0 has no place for (all below 32 but tab, LF and CR) left out - one of them in a cell and Excel calls
\ the whole file broken.
\
\   s" Tom & Jerry <3" xml-escaped ( -- s len )      "Tom &amp; Jerry &lt;3"
\   [: s" <t>" %s  text n %xml  s" </t>" %s ;] build   (onto what is being built: no string of its own)
IN: xml

<PRIVATE
: plain? ( c -- flag )
    {: c :}  c 32 <  c 9 <> and  c 10 <> and  c 13 <> and  if  false exit  then
    s\" &<>\"'" >seq c swap contains? 0= ;
' plain? byte-class plain
: %entity ( c -- )   \ the byte that isn't plain, as XML has it (a control byte: nothing)
    {: c :}
    c [char] & = if  s" &amp;" %s exit  then   c [char] < = if  s" &lt;" %s exit  then
    c [char] > = if  s" &gt;" %s exit  then    c [char] " = if  s" &quot;" %s exit  then
    c [char] ' = if  s" &apos;" %s exit  then ;
PRIVATE>

\ the text, escaped, onto what is being built (build's)
: %xml ( a n -- )
    >seq {: in | at :}
    begin  at in length <  while
        in plain at span {: run :}
        run at > if  in at run %part  run to at
        else  at in nth %entity  at 1+ to at  then
    repeat ;
\ ... as a new string
: xml-escaped ( a n -- s len )  {: a n :}  [: a n %xml ;] build  dup length ;
\ what an XML file begins with
: xml-declaration ( -- a n )  s\" <?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" ;
