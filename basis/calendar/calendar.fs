\ calendar.fs - dates from the clock's seconds (UTC, the proleptic Gregorian calendar), and the web's form of them.
\   time-now >http-date ( -- s len )  "Sun, 06 Nov 1994 08:49:37 GMT"
\   s" Sun, 06 Nov 1994 08:49:37 GMT" http-date> ( -- seconds true )
IN: calendar

86400 constant seconds-per-day
3600 constant seconds-per-hour
60 constant seconds-per-minute

<PRIVATE
719468 constant epoch-shift       \ days from 0000-03-01 to 1970-01-01 (H. Hinnant's civil-date algorithms)
146097 constant days-per-era      \ 400 years
4 constant epoch-weekday          \ 1970-01-01 was a Thursday (0 Sunday)
: weekday-name ( n -- a n )  3 * s" SunMonTueWedThuFriSat" drop + 3 ;
: month-name ( n -- a n )  1- 3 * s" JanFebMarAprMayJunJulAugSepOctNovDec" drop + 3 ;
PRIVATE>

\ the date of a day counted from 1970-01-01
: days>date ( days -- year month day )
    {: days | z era doe yoe doy mp d m y :}
    days epoch-shift + to z
    z days-per-era / to era   \ (`/` rounds down, as the algorithm's eras need: no step back for days before 0000-03-01)
    z era days-per-era * - to doe
    doe  doe 1460 / -  doe 36524 / +  doe 146096 / -  365 / to yoe
    doe  365 yoe *  yoe 4 / +  yoe 100 / - -  to doy
    5 doy * 2 + 153 / to mp
    doy  153 mp * 2 + 5 / -  1+ to d
    mp 10 < if  mp 3 +  else  mp 9 -  then to m
    yoe era 400 * +  m 2 <= if  1+  then to y
    y m d ;

\ the day counted from 1970-01-01 of a date
: date>days ( year month day -- days )
    {: y m d | era yoe doy doe :}
    m 2 <= if  y 1-  else  y  then to y
    y 400 / to era   \ (rounded down)
    y era 400 * - to yoe
    m 2 > if  m 3 -  else  m 9 +  then  153 *  2 +  5 /  d +  1- to doy
    yoe 365 *  yoe 4 / +  yoe 100 / -  doy + to doe
    era days-per-era *  doe +  epoch-shift - ;

\ seconds since 1970 as the date and time (UTC); the weekday 0 for Sunday
: seconds>date ( s -- year month day hour minute second weekday )
    {: s | days rest :}
    s seconds-per-day /  s seconds-per-day mod 0< if  1-  then to days
    s days seconds-per-day * - to rest
    days days>date
    rest seconds-per-hour /  rest seconds-per-hour mod seconds-per-minute /  rest seconds-per-minute mod
    days epoch-weekday + 7 mod  dup 0< if  7 +  then ;

\ the date and time as seconds since 1970
: date>seconds ( year month day hour minute second -- s )
    {: y mo d h mi s :}  y mo d date>days seconds-per-day *  h seconds-per-hour * +  mi seconds-per-minute * +  s + ;

\ the days of a month of a year (February's 29 in a leap year)
: leap-year? ( year -- flag )  {: y :}  y 4 mod 0=  y 100 mod 0<> and  y 400 mod 0= or ;
: days-in-month ( year month -- n )
    {: y m :}  m 2 = if  y leap-year? if  29  else  28  then exit  then
    m 4 =  m 6 = or  m 9 = or  m 11 = or if  30  else  31  then ;

<PRIVATE
\ a date and a time of day there can be: no 30th of February, no 24:00 (a 60th second is a leap second's)
: date-there? ( y mo d -- flag )  {: y mo d :}  mo 1 13 within  d 1 >= and  if  d y mo days-in-month <=  else  false  then ;
: time-there? ( h mi s -- flag )  {: h mi s :}  h 24 <  mi 60 < and  s 61 < and ;
PRIVATE>

\ seconds since 1970 as HTTP has them (RFC 9110's IMF-fixdate): a new string (its year four digits: 0905)
: >http-date ( s -- s len )
    seconds>date {: y mo d h mi s wd :}
    wd weekday-name  d  mo month-name  y h mi s  s" {s}, {02d} {s} {04d} {02d}:{02d}:{02d} GMT" format ;

<PRIVATE
: imf-date ( a n -- s true | false )
    {: a n | mo :}
    n 29 <> if  false exit  then
    a n 3 2 s-slice s" , " s= 0=  a n 25 4 s-slice s"  GMT" s= 0= or  if  false exit  then
    s" JanFebMarAprMayJunJulAugSepOctNovDec" a n 8 3 s-slice s-find {: at :}   \ (one look: twelve compares, each with
    at 0<  at 3 mod 0<> or if  false exit  then  at 3 / 1+ to mo                \  a slice, were half its time)
    a n >seq {: in :}
    in 7 32 item-at?  in 11 32 item-at? and  in 16 32 item-at? and
    in 19 [char] : item-at? and  in 22 [char] : item-at? and  0= if  false exit  then
    in 12 16 10 digits>number 0= if  false exit  then  {: y :}
    in 5 7 10 digits>number 0= if  false exit  then  {: d :}
    in 17 19 10 digits>number 0= if  false exit  then  {: h :}
    in 20 22 10 digits>number 0= if  false exit  then  {: mi :}
    in 23 25 10 digits>number 0= if  false exit  then  {: s :}
    y mo d date-there?  h mi s time-there?  and 0= if  false exit  then
    y mo d h mi s date>seconds true ;
PRIVATE>
\ an IMF-fixdate read back; false for text that isn't one
: http-date> ( a n -- s true | false )  [: imf-date ;] with-scratch ;   \ (what reading it made, let go)

\ seconds since 1970 as ISO 8601 / RFC 3339 has them, in UTC: "2026-11-22T09:05:00Z" - JSON's dates, a log's
: >iso-date ( s -- s len )
    seconds>date drop {: y mo d h mi s :}
    y mo d h mi s  s" {04d}-{02d}-{02d}T{02d}:{02d}:{02d}Z" format ;

<PRIVATE
: two ( in at -- u true | false )  dup 2 + 10 digits>number ;   \ two decimal digits there
: iso-date ( a n -- s true | false )
    {: a n | h mi s at off :}
    n 10 < if  false exit  then
    a n >seq {: in :}
    in 0 4 10 digits>number 0= if  false exit  then  {: y :}
    in 4 [char] - item-at?  in 7 [char] - item-at?  and 0= if  false exit  then
    in 5 two 0= if  false exit  then  {: mo :}
    in 8 two 0= if  false exit  then  {: d :}
    y mo d date-there? 0= if  false exit  then
    10 to at
    at n < if
        at in nth {: t :}  t [char] T <>  t [char] t <> and  t 32 <> and if  false exit  then   \ (T, or a space as RFC 3339 allows)
        n at 6 + < if  false exit  then
        in at 3 + [char] : item-at? 0= if  false exit  then
        in at 1+ two 0= if  false exit  then  to h
        in at 4 + two 0= if  false exit  then  to mi
        at 6 + to at
        in at [char] : item-at? if   \ (its seconds - a form's 10:00 has none)
            at 3 + n > if  false exit  then
            in at 1+ two 0= if  false exit  then  to s
            at 3 + to at
        then
        h mi s time-there? 0= if  false exit  then
        in at [char] . item-at? if  a n at 1+ n s-slice scan-digits  at 1+ +  to at  then   \ (a fraction of a second: dropped)
        at n < if
            at in nth {: z :}
            z [char] Z =  z [char] z = or if  at 1+ to at
            else z [char] + =  z [char] - = or if
                at 3 + n > if  false exit  then   \ (its hours there: the sign and two digits)
                in at 1+ two 0= if  false exit  then  {: oh :}
                at 3 + to at
                in at [char] : item-at? if  at 1+ to at  then
                at 2 + n > if  false exit  then   \ (its minutes there)
                in at two 0= if  false exit  then  {: om :}
                at 2 + to at
                oh 24 <  om 60 < and 0= if  false exit  then   \ (no +99:99)
                oh seconds-per-hour *  om seconds-per-minute * +  z [char] - = if  negate  then  to off
            else  false exit  then then
        then
        at n <> if  false exit  then
    then
    y mo d h mi s date>seconds  off -  true ;
PRIVATE>

\ an ISO 8601 / RFC 3339 date read back: "2026-11-22", "2026-11-22T09:05:00" (or "2026-11-22T09:05", a form's),
\ with seconds' fraction (dropped), and
\ Z or an offset (+01:00, -0500) - none: UTC; false for text that isn't one
: iso-date> ( a n -- s true | false )  [: iso-date ;] with-scratch ;   \ (what reading it made, let go)

\ the text is a day as ISO 8601 writes one - 2026-11-29 - and a day there is (2026-02-30 isn't)
: iso-date? ( a n -- flag )
    {: a n :}  n 10 <> if  false exit  then
    a n 4 1 s-slice s" -" s=  a n 7 1 s-slice s" -" s= and 0= if  false exit  then
    a n >seq {: s :}
    s 0 4 10 digits>number 0= if  false exit  then  {: y :}
    s 5 7 10 digits>number 0= if  false exit  then  {: mo :}
    s 8 10 10 digits>number 0= if  false exit  then  {: d :}
    mo 1 13 within  d 1 >= and  if  d y mo days-in-month <=  else  false  then ;
