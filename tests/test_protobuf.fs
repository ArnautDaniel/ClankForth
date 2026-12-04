\ protobuf (basis/protobuf): the wire format's own examples both ways, round trips, zigzag, packed runs, messages
\ within, and what isn't a whole message refused - nothing kept either way
IN: test-protobuf
USING: tester protobuf checksums ;

objects constant before

\ bytes written by xt ( b -- ) as hex, compared with the hex given
: writes? ( xt a n -- flag )
    {: xt ea en | b :}  <bytes> to b  b xt execute
    b b-data >hex {: s sn :}  s sn ea en s=  s dispose  b dispose ;
\ hex's bytes, a new string
: unhex ( a n -- s len )  hex> drop ;
\ the message in hex: field's number value, the map let go
: field-of ( a n field -- v true | false )
    {: a n field :}  a n unhex {: s sn :}  s sn pb-decode {: m :}  s dispose  field m at  m pb-free ;
\ the message in hex: field's text, compared
: text-of? ( a n field a2 n2 -- flag )
    {: a n field ta tn :}  a n unhex {: s sn :}  s sn pb-decode {: m :}  s dispose
    field m at if  string ta tn s=  else  false  then  m pb-free ;
\ the message in hex refused: decoded, an error
: refused? ( a n -- flag )
    unhex {: s sn :}  s sn [: pb-decode pb-free ;] 2 catch-n  s dispose  0<> ;
\ the list's items are the second's, both let go
: list= ( l l2 -- flag )  {: l l2 :}  l l2 seq=  l pb-free  l2 dispose ;

testing the spec's examples: 150 in field 1 is 08 96 01, "testing" in field 2 is 12 07 74 65 73 74 69 6e 67
T{ [: 150 1 rot pb-varint ;] s" 089601" writes? -> true }T
: testing-in-2 ( b -- )  {: b :}  s" testing" 2 b pb-bytes ;
T{ ' testing-in-2 s" 120774657374696e67" writes? -> true }T
T{ s" 089601" 1 field-of -> 150 true }T
T{ s" 120774657374696e67" 2 s" testing" text-of? -> true }T
T{ s" 089601" 2 field-of -> false }T
T{ s" " 1 field-of -> false }T

testing varint@: a value and the bytes it took; 0 for one cut short or over ten bytes
T{ s\" \x96\x01" varint@ -> 150 2 }T
T{ s\" \x96\x01\x05" varint@ -> 150 2 }T
T{ s\" \x00" varint@ -> 0 1 }T
T{ s\" \x7f" varint@ -> 127 1 }T
T{ s\" \x80\x01" varint@ -> 128 2 }T
T{ s\" \x96" varint@ nip -> 0 }T
T{ s" " varint@ nip -> 0 }T
T{ s\" \xff\xff\xff\xff\xff\xff\xff\xff\xff\xff\x01" varint@ nip -> 0 }T
T{ s\" \xff\xff\xff\xff\xff\xff\xff\xff\xff\x01" varint@ -> -1 10 }T
T{ objects  s\" \x96\x01" varint@ 2drop  objects swap - -> 0 }T

testing negative numbers: ten bytes, as int32 and int64 write them; back as they were
T{ [: -1 1 rot pb-varint ;] s" 08ffffffffffffffffff01" writes? -> true }T
T{ s" 08ffffffffffffffffff01" 1 field-of -> -1 true }T
T{ [: -2 1 rot pb-varint ;] s" 08feffffffffffffffff01" writes? -> true }T

testing zigzag: 0 -1 1 -2 as 0 1 2 3; sint written short
T{ 0 >zigzag  -1 >zigzag  1 >zigzag  -2 >zigzag -> 0 1 2 3 }T
T{ 0 zigzag>  1 zigzag>  2 zigzag>  3 zigzag> -> 0 -1 1 -2 }T
T{ 2147483647 >zigzag  -2147483648 >zigzag -> 4294967294 4294967295 }T
T{ $7fffffffffffffff >zigzag zigzag>  $8000000000000000 >zigzag zigzag> -> $7fffffffffffffff $8000000000000000 }T
T{ $7fffffffffffffff >zigzag  $8000000000000000 >zigzag -> -2 -1 }T
T{ [: -1 1 rot pb-sint ;] s" 0801" writes? -> true }T
T{ [: -64 1 rot pb-sint ;] s" 087f" writes? -> true }T

testing fixed32 and fixed64: little-endian, a fixed32 unsigned
T{ [: $deadbeef 5 rot pb-fixed32 ;] s" 2defbeadde" writes? -> true }T
T{ [: -1 1 rot pb-fixed32 ;] s" 0dffffffff" writes? -> true }T
T{ s" 0dffffffff" 1 field-of -> $ffffffff true }T
T{ [: $0102030405060708 2 rot pb-fixed64 ;] s" 110807060504030201" writes? -> true }T
T{ s" 110807060504030201" 2 field-of -> $0102030405060708 true }T
T{ s" 11feffffffffffffff" 2 field-of -> -2 true }T

testing a field said again: its last value, pb-repeated gives them all in order
T{ s" 08010802" 1 field-of -> 2 true }T
T{ s" 120161120162" 2 s" b" text-of? -> true }T
: repeated ( a n field -- l )  {: a n field :}  a n unhex {: s sn :}  s sn field pb-repeated  s dispose ;
: second-text? ( l a n -- flag )  {: l a n :}  1 l nth string a n s=  l pb-free ;
T{ s" 080112016108020808" 1 repeated { 1 2 8 } list= -> true }T
T{ s" 0801" 2 repeated list list= -> true }T
T{ s" 120161120162" 2 repeated s" b" second-text? -> true }T

testing packed: the spec's field 4 of 3 270 86942 is 22 06 03 8e 02 9e a7 05
: four-numbers ( b -- )
    {: b | p :}  <bytes> to p  3 p b-varint  270 p b-varint  86942 p b-varint
    p b-data 4 b pb-bytes  p dispose ;
T{ ' four-numbers s" 2206038e029ea705" writes? -> true }T
: packed-back ( a n -- l )
    {: a n | l :}  a n unhex {: s sn :}  s sn 4 pb-repeated {: r :}
    0 r nth string pb-packed to l  r pb-free  s dispose  l ;
T{ s" 2206038e029ea705" packed-back { 3 270 86942 } list= -> true }T
T{ s" " pb-packed list list= -> true }T
T{ s\" \x03\x8e" [: pb-packed pb-free ;] 2 catch-n 0<> -> true }T

testing a message within: decoded again from its bytes
: nested ( b -- )
    {: b | inner :}  <bytes> to inner  150 1 inner pb-varint
    inner b-data 3 b pb-bytes  inner dispose ;
T{ ' nested s" 1a03089601" writes? -> true }T
: inner-field ( -- v flag )
    s" 1a03089601" unhex {: s sn :}  s sn pb-decode {: m :}  s dispose
    3 m at drop string pb-decode {: in :}  1 in at  in pb-free  m pb-free ;
T{ inner-field -> 150 true }T

testing round trips: every kind written, read back
: message ( -- s len )
    {: | b :}  <bytes> to b
    300 1 b pb-varint  -5 2 b pb-sint  $deadbeef 3 b pb-fixed32  -2 4 b pb-fixed64
    s" hello" 5 b pb-bytes  s" world" 6 b pb-bytes  536870911 7 b pb-varint
    b b>string  b dispose ;
: round-trip ( -- a b c d flag e )
    {: | m :}  message {: s sn :}  s sn pb-decode to m  s dispose
    1 m at drop  2 m at drop zigzag>  3 m at drop  4 m at drop
    5 m at drop string s" hello" s=  6 m at drop string s" world" s= and
    7 m at drop  m pb-free ;
T{ round-trip -> 300 -5 $deadbeef -2 true 536870911 }T
: field-count ( -- n )  message {: s sn :}  s sn pb-decode {: m :}  s dispose  m map-size  m pb-free ;
T{ field-count -> 7 }T
testing pb-free: a map's strings let go with it; in a region, all of it with the region
: kept-by-free ( -- n )
    message {: s sn :}  objects {: was :}  s sn pb-decode pb-free  s sn 5 pb-repeated pb-free
    objects was -  s dispose ;
T{ kept-by-free -> 0 }T
: kept-by-scratch ( -- n )
    message {: s sn :}  objects {: was :}  [: s sn pb-decode drop ;] with-scratch  objects was -  s dispose ;
T{ kept-by-scratch -> 0 }T
: field-number-refused? ( field -- flag )
    {: field | b :}  <bytes> to b  1 field b [: pb-varint ;] 3 catch-n  b dispose  0<> ;
T{ 0 field-number-refused?  536870912 field-number-refused?  1 field-number-refused? -> true true false }T

testing what isn't a whole message: an error, nothing kept
T{ s" 0896" refused? -> true }T                       \ a varint cut short
T{ s" 08ffffffffffffffffffff01" refused? -> true }T   \ eleven bytes
T{ s" 1207746573" refused? -> true }T                 \ a length past the end
T{ s" 12ffffffffffffffffff01" refused? -> true }T     \ a length of 2^64-1
T{ s" 0001" refused? -> true }T                       \ field number 0
T{ s" 0b0c" refused? -> true }T                       \ a group
T{ s" 0e" refused? -> true }T                         \ wire type 6
T{ s" 0f" refused? -> true }T                         \ wire type 7
T{ s" 0d0102" refused? -> true }T                     \ a fixed32 cut short
T{ s" 09010203" refused? -> true }T                   \ a fixed64 cut short
T{ s" 089601120774657374" refused? -> true }T         \ good fields, then one cut short
T{ s" f8ffffff7f01" refused? -> true }T               \ a field number past 2^29-1
T{ s" 0896" refused? drop  error-message s" protobuf: a varint cut short" s-starts? -> true }T
T{ s" 0b0c" refused? drop  error-message s" protobuf: a group" s-starts? -> true }T

testing a number with a reference's mark: never kept in a map or a list, read by varint@
: marked-refused? ( -- flag )
    {: | b :}  <bytes> to b  $4000000000000001 1 b pb-varint
    b b-data >hex {: s sn :}  s sn refused?  s dispose  b dispose ;
T{ marked-refused? -> true }T
T{ s\" \x81\x80\x80\x80\x80\x80\x80\x80\x40" varint@ -> $4000000000000001 9 }T

T{ objects before - -> 0 }T

test-summary
