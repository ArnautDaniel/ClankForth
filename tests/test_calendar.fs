\ calendar (basis/calendar): seconds since 1970 as dates and back, and HTTP's form of them
IN: test-calendar
USING: tester calendar ;

: is ( s len a n -- flag )  {: s sn a n :}  s sn a n s=  s dispose ;
testing days and dates: the epoch, leap days, before it
T{ 0 days>date -> 1970 1 1 }T
T{ 2000 2 29 date>days days>date -> 2000 2 29 }T
T{ 1969 12 31 date>days -> -1 }T
T{ 2024 3 1 date>days  2024 2 28 date>days - -> 2 }T
T{ 1900 3 1 date>days  1900 2 28 date>days - -> 1 }T
testing seconds as a date and time, with its weekday
T{ 0 seconds>date -> 1970 1 1 0 0 0 4 }T
T{ 784111777 seconds>date -> 1994 11 6 8 49 37 0 }T
T{ 1994 11 6 8 49 37 date>seconds -> 784111777 }T
T{ -1 seconds>date -> 1969 12 31 23 59 59 3 }T
testing HTTP dates: RFC 9110's example, both ways; what isn't one refused
T{ 784111777 >http-date s" Sun, 06 Nov 1994 08:49:37 GMT" is -> true }T
T{ s" Sun, 06 Nov 1994 08:49:37 GMT" http-date> -> 784111777 true }T
T{ s" Sunday, 06-Nov-94 08:49:37 GMT" http-date> -> false }T
T{ s" Sun, 06 Nox 1994 08:49:37 GMT" http-date> -> false }T

testing ISO 8601 / RFC 3339: written in UTC; read back - a date alone, a time, a fraction, Z or an offset
T{ 0 >iso-date s" 1970-01-01T00:00:00Z" s= -> true }T
T{ 1700000000 >iso-date s" 2023-11-14T22:13:20Z" s= -> true }T
T{ s" 2023-11-14T22:13:20Z" iso-date> -> 1700000000 true }T
T{ s" 2023-11-14" iso-date> -> 1699920000 true }T
T{ s" 2023-11-14T23:13:20+01:00" iso-date> -> 1700000000 true }T
T{ s" 2023-11-14T17:13:20-0500" iso-date> -> 1700000000 true }T
T{ s" 2023-11-14t22:13:20.123456z" iso-date> -> 1700000000 true }T
T{ s" 2023-11-14 22:13:20" iso-date> -> 1700000000 true }T
T{ s" 2023-13-01" iso-date> -> false }T
T{ s" 2023-11-14T22:13" iso-date> -> 1699999980 true }T   \ (a form's datetime-local: no seconds)
T{ s" 2023-11-14T22:1" iso-date> -> false }T
T{ s" 2023-11-14T22:13:2" iso-date> -> false }T
T{ s" 2023-11-14T22:13:20Q" iso-date> -> false }T
T{ s" not a date" iso-date> -> false }T
T{ s" 2023-11-14T22:13:20+01" iso-date> -> false }T   \ (an offset cut short: nothing read past the text's end)
T{ s" 2023-11-14T22:13:20+0" iso-date> -> false }T
T{ s" 2023-11-14T22:13:20+01:" iso-date> -> false }T
T{ 1700000000 >iso-date iso-date> -> 1700000000 true }T

testing what reads a date leaves nothing behind (text by its address is read as a sequence: in a region of its own)
: read-many ( -- left )
    objects {: before :}
    100 0 do  s" 2026-11-22T09:05:00Z" iso-date> 2drop  s" Sun, 22 Nov 2026 09:05:00 GMT" http-date> 2drop  s" not a date" iso-date> drop  loop
    objects before - ;
T{ read-many -> 0 }T

testing days before 0000-03-01: the day before the first of a year is the last of the one before
T{ -719528 days>date  -719529 days>date -> 0 1 1  -1 12 31 }T
T{ 0 1 1 date>days  -1 12 31 date>days  -2 3 1 date>days  -2 3 1 date>days days>date -> -719528 -719529 -720199  -2 3 1 }T
T{ -62167219200 >iso-date s" 0000-01-01T00:00:00Z" s=  s" 0000-01-01T00:00:00Z" iso-date> -> true -62167219200 true }T
testing a date there isn't - the 30th of February, the 31st of April, 24:00, an offset of +99:99: false
T{ s" 2026-02-30" iso-date>  s" 2026-04-31" iso-date>  s" 2024-02-29" iso-date> nip  s" 2026-02-29" iso-date> -> false false true false }T
T{ s" 2026-11-22T24:00:00Z" iso-date>  s" 2026-11-22T09:05:00+99:99" iso-date>  s" 2026-11-22T09:05:00+23:59" iso-date> nip -> false false true }T
T{ s" Sat, 99 Nov 2099 99:99:99 GMT" http-date>  s" Mon, 30 Feb 2026 09:05:00 GMT" http-date>  s" Sun, 22 Nov 2026 09x05:00 GMT" http-date> -> false false false }T
T{ 2024 2 days-in-month  2026 2 days-in-month  1900 2 days-in-month  2000 2 days-in-month  2026 11 days-in-month -> 29 28 28 29 30 }T
testing an HTTP date's year four digits (the year 905: 0905), and read back
T{ -33578468523 >http-date 2dup s" Thu, 10 Dec 0905 07:37:57 GMT" s=  -rot http-date> -> true -33578468523 true }T

testing iso-date?: a day as ISO 8601 writes one, and one there is
T{ s" 2026-02-28" iso-date?  s" 2024-02-29" iso-date?  s" 2026-02-29" iso-date?  s" 2026-13-01" iso-date? -> true true false false }T
T{ s" 2026-2-28" iso-date?  s" 2026/02/28" iso-date?  s" 2026-02-2x" iso-date?  s" " iso-date? -> false false false false }T

test-summary
