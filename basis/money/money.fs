\ money.fs - amounts as whole cents: exact from a decimal's text (SQL Server's money and decimal come as "125.0000"),
\ and back as text with thousands' commas - no float between, so nothing is a cent off.
\   s" 1234.5000" decimal>cents ( -- 123450 true )      123450 cents>text ( -- s len )  "1,234.50"
IN: money

<PRIVATE
100 constant cents-a-unit
: zeros? ( a n -- flag )  >seq [: [char] 0 = ;] all? ;
: digits? ( a n -- flag )  {: a n :}  a n string>int? if  drop true  else  false  then ;
PRIVATE>

\ a decimal's text as whole cents: a sign, digits, a point and up to two digits - more only if they are zeros
\ ("125.0000"); false for anything else (a third digit not 0 is no whole number of cents: not rounded away)
: decimal>cents ( a n -- n true | false )
    {: a0 n0 | a n neg whole frac :}  a0 n0 s-trim to n to a
    a n s" -" s-starts? to neg  neg if  a n 1 n 1- s-slice to n to a  then
    a n s" ." s-find {: dot :}
    dot 0< if  a n digits? 0= if  false exit  then  a n string>int to whole  0 to frac
    else
        a dot digits?  dot 0= or 0= if  false exit  then
        dot if  a dot string>int  else  0  then  to whole
        a n dot 1+ n dot - 1- s-slice {: fa fn :}
        fn 2 > if  fa fn 2 fn 2 - s-slice zeros? 0= if  false exit  then  2 to fn  then
        fn 0= if  0  else  fa fn digits? 0= if  false exit  then  fa fn string>int  fn 1 = if  10 *  then  then
        to frac
    then
    whole cents-a-unit * frac +  neg if  negate  then  true ;

\ cents as text: "1,234.50", "-0.05" - commas between thousands, two digits after the point
: cents>text ( n -- s len )
    {: n | units :}  n abs cents-a-unit / to units
    [:  n 0< if  [char] - %c  then
        units s" {}" format {: d dn :}
        dn 0 ?do  i if  dn i - 3 mod 0= if  [char] , %c  then  then  d dn i 1 s-slice %s  loop
        [char] . %c  n abs cents-a-unit mod  dup 10 < if  [char] 0 %c  then  %n ;] build  dup length ;
