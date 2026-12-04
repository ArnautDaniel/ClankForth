\ protobuf.fs - Protocol Buffers' wire format, without a schema: a message read as its fields, and written.
\   s\" \x08\x96\x01" pb-decode ( -- m )   1 m at ( -- 150 true )
\   <bytes> {: b :}  150 1 b pb-varint  s" testing" 2 b pb-bytes  b b-data ( -- a n )
\ A message is fields one after another, each a key - its number and its wire type, as a varint - then its value: a
\ varint (0), eight bytes (1), a varint's length of bytes (2: text, bytes, a message within, a packed run), four bytes
\ (5). Without the schema a value is what the wire says - a number, or the bytes - and the reader says what it means:
\ a message within decoded again, a packed run by pb-packed, a sint by zigzag>.
IN: protobuf

<PRIVATE
10 constant varint-most        \ a varint's most bytes: 64 bits, 7 to a byte
$1fffffff constant field-most  \ protobuf's highest field number, 2^29 - 1
0 constant wire-varint
1 constant wire-fixed64
2 constant wire-bytes
3 constant wire-group-start    \ (groups, protobuf's old form of a message within: not read)
4 constant wire-group-end
5 constant wire-fixed32

\ the varint at `from`: its value and the bytes it took - 0 0 where it runs past the end or past ten bytes (bits
\ past the 64th, which only a tenth byte can say, are let go: a cell is what it is read into)
: seq-varint ( seq from -- u len )
    {: seq from | u :}
    varint-most 0 do
        from i +  seq length >= if  0 0 unloop exit  then
        from i + seq nth {: c :}
        c $7f and  i 7 * lshift  u or to u
        c $80 and 0= if  u i 1+ unloop exit  then
    loop  0 0 ;

\ n more bytes are there at `at` (n unsigned: a length read as a varint may be any 64 bits)
: need ( seq at n -- )  {: seq at n :}  n  seq length at -  u> abort" protobuf: a field runs past the end" ;
\ the varint at p and the place after it - an error where there is none whole
: varint ( seq p -- u p' )
    {: seq p :}  seq p seq-varint  dup 0= abort" protobuf: a varint cut short or over ten bytes"  p + ;
\ n bytes at p as a number, the first the least, and the place after them
: fixed ( seq p n -- u p' )  {: seq p n :}  seq p n need  seq p p n + le>  p n + ;
\ n bytes at p as a new string, and the place after them
: piece ( seq p n -- s p' )  {: seq p n :}  seq p n need  seq p p n + subseq  p n + ;
\ a number that will be kept in a map or a list is none with a reference's mark: it would name an object there
\ (dispose, rescue and >json would take it for one) - what a stranger sends names none (docs/forth.md, Objects)
: plain ( u -- u )  dup reference? abort" protobuf: a number with a reference's mark (read it with varint@)" ;

\ a field's key at p: its number, its wire type, the place after it
: key ( seq p -- field w p' )
    varint {: k q :}
    k 3 rshift  dup 0= abort" protobuf: field number 0"
    dup field-most u> abort" protobuf: a field number past 2^29-1"
    k 7 and  q ;
\ the value of wire type w at p, and the place after it: a number, or the bytes as a new string
: value ( seq p w -- v p' )
    {: seq p w :}
    w wire-group-start =  w wire-group-end =  or abort" protobuf: a group (wire type 3 or 4), not read"
    w wire-fixed32 > abort" protobuf: a wire type of none (6 or 7)"
    w wire-varint = if  seq p varint  swap plain swap  exit  then
    w wire-fixed64 = if  seq p 8 fixed  swap plain swap  exit  then
    w wire-bytes = if  seq p varint {: n q :}  seq q n piece  exit  then
    seq p 4 fixed ;   \ (wire-fixed32: the one left)
\ each field in turn, xt ( v field -- ) given its value and its number
: walk ( seq xt -- )
    {: seq xt | p :}
    begin  p seq length <  while
        seq p key {: f w q :}  seq q w value to p  f xt execute
    repeat ;
PRIVATE>

\ the varint at the start of the text: its value and the bytes it took - len 0 where it is cut short or runs past
\ ten bytes (a varint's most: bits past a cell's 64 let go). Nothing is kept, whatever it reads.
: varint@ ( a n -- u len )  {: a n | u len :}  [: a n >seq 0 seq-varint to len to u ;] with-scratch  u len ;

\ sint32 and sint64's form: zigzag, the sign in the lowest bit - 0 1 -1 2 -2 ... as 0 1 2 3 4 ..., so a small
\ negative number is a short varint too
: >zigzag ( n -- u )  dup 1 lshift  swap 63 arshift  xor ;
: zigzag> ( u -- n )  dup 1 rshift  swap 1 and negate  xor ;

\ the message as a map from each field's number to its value - a varint's or fixed64's number (64 bits as a cell),
\ a fixed32's (unsigned), a length's bytes as a new string (a message within: pb-decode it; a packed run:
\ pb-packed). A field said again: its last value (protobuf's rule for one field). A group, or a message not whole
\ (a varint cut short or over ten bytes, a length past the end, field number 0, a wire type of none): an error,
\ nothing kept - `catch` it.
: pb-decode ( a n -- m )
    {: a n | m :}  [: <map> to m  a n >seq [: m at! ;] walk  m rescue drop ;] with-scratch  m ;

\ every value of one field, in order, as a list (a repeated field's: each a number or a new string, as pb-decode
\ gives); errors as pb-decode's
: pb-repeated ( a n field -- l )
    {: a n field | l :}
    [: list to l  a n >seq [: field = if  l push  else  drop  then ;] walk  l rescue drop ;] with-scratch  l ;

\ a packed run of varints (a repeated number field's, as proto3 writes them: one length's bytes) as a list of its
\ numbers; one cut short is an error
: pb-packed ( a n -- l )
    {: a n | l :}
    [: list to l  a n >seq {: seq | p :}
       begin  p seq length <  while  seq p varint to p  plain l push  repeat
       l rescue drop ;] with-scratch  l ;

<PRIVATE
\ a value let go if it is a string (a number is none)
: free-value ( v -- )  dup string? if  dispose  else  drop  then ;
PRIVATE>

\ what pb-decode, pb-repeated or pb-packed gave let go, the strings in it too (a map's or a list's dispose lets go
\ of it alone) - for one made outside a region: in a handler or a with-scratch it all goes as the region ends
: pb-free ( x -- )
    {: x :}
    x map? if  x values {: vs :}  x dispose  vs [: free-value ;] each  vs dispose  exit  then
    x [: free-value ;] each  x dispose ;

\ writing: each field onto bytes (`<bytes>`; `b-data` or `b>string` what is written). A field's number is 1 to
\ 2^29-1, an error else.

\ u as a varint onto the bytes, 7 bits to a byte, the least first (a negative number its ten bytes: protobuf's int32
\ and int64 alike)
: b-varint ( u b -- )
    {: u b :}  u  begin  dup $7f u>  while  dup $7f and $80 or  b b-push  7 rshift  repeat  b b-push ;

<PRIVATE
\ the key of a field of number `field` and wire type w onto the bytes
: tag ( field w b -- )
    {: field w b :}
    field 1 <  field field-most u> or abort" protobuf: a field number is 1 to 2^29-1"
    field 3 lshift w or  b b-varint ;
\ the low n bytes of u onto the bytes, the least first
: b-le ( u n b -- )  {: u n b :}  n 0 ?do  u i 8 * rshift $ff and  b b-push  loop ;
PRIVATE>

\ a varint field: uint32, uint64, int32, int64, bool, enum
: pb-varint ( u field b -- )  {: u field b :}  field wire-varint b tag  u b b-varint ;
\ a zigzag varint field: sint32, sint64
: pb-sint ( n field b -- )  {: n field b :}  n >zigzag field b pb-varint ;
\ a four-byte field (its low 32 bits): fixed32, sfixed32, a float's bits
: pb-fixed32 ( u field b -- )  {: u field b :}  field wire-fixed32 b tag  u 4 b b-le ;
\ an eight-byte field: fixed64, sfixed64, a double's bits
: pb-fixed64 ( u field b -- )  {: u field b :}  field wire-fixed64 b tag  u 8 b b-le ;
\ a length's bytes: a string, bytes, a message within (written into bytes of its own: `b-data`), a packed run
: pb-bytes ( a n field b -- )  {: a n field b :}  field wire-bytes b tag  n b b-varint  a n b b-append ;
