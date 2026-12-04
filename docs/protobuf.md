# Protocol Buffers

`protobuf` reads and writes Protocol Buffers' wire format without a schema: a message is read as its fields - a
map from each field's number to its value - and written a field at a time onto bytes. What a value means (a signed
number, text, a message within, a packed run) is the schema's, so it is the reader's to say: the words give what
the wire says and the means to read it further. For a radio's frames (Meshtastic's), a device's, a service's that
speaks protobuf without gRPC.

```forth
USING: protobuf ;

\ writing: onto bytes, field by field
: frame ( -- b )
    <bytes> {: b :}
    150 1 b pb-varint  s" testing" 2 b pb-bytes  -5 3 b pb-sint  $deadbeef 4 b pb-fixed32  b ;
    \ 08 96 01  12 07 74 65 73 74 69 6e 67  18 09  25 ef be ad de

\ reading: the bytes (a b-data's, a string's) as a map
: show ( a n -- )
    pb-decode {: m :}
    1 m at drop .                  \ field 1, a varint: a number - 150
    2 m at drop string type        \ field 2, a length's bytes: a string (text is text already) - testing
    3 m at drop zigzag> .          \ field 3, a sint32: its sign back - -5
    4 m at drop .                  \ field 4, a fixed32 - 3735928559
    m pb-free ;                    \ (in a handler: nothing to free - the region lets it all go)

frame dup b-data show  dispose
```

A message within is a length's bytes too: `5 m at drop string pb-decode` reads it.

## Reading

- `pb-decode ( a n -- m )`: the message as a map, its keys the field numbers (`at`, `at!`, `key?`; `map-each` in
  the order the fields came). Each value by its wire type:
  - 0, a varint: the number - up to 64 bits as a cell, wrapping (int32 and int64's negative numbers come as ten
    bytes and read back as themselves; a uint64 past 2^63 reads as a negative cell; a bool is 0 or 1);
  - 1, fixed64: the eight bytes as a number, the first the least (fixed64, sfixed64, a double's bits);
  - 5, fixed32: the four bytes as a number, unsigned (fixed32; an sfixed32 or a float's bits are the reader's to
    sign);
  - 2, a length's bytes: a new string of them - text, bytes, a message within (`string pb-decode` it), a packed run
    (`string pb-packed`).

  A field said more than once: its last value (protobuf's rule for a field that isn't repeated). The text is `a n`:
  a string's (`string`), a buffer's (`b-data`), a slice's.
- `pb-repeated ( a n field -- l )`: every value of one field, in the order they came, as a list - a repeated
  field's (a repeated message's: each a string to decode).
- `pb-packed ( a n -- l )`: a packed run of varints - a repeated number field as proto3 writes it, one length's bytes
  of varints - as a list of its numbers. (A packed fixed32 or fixed64 run is `le>` four or eight bytes at a time.)
- `pb-free ( x -- )`: what `pb-decode`, `pb-repeated` or `pb-packed` gave let go, the strings in it too (a map's or a
  list's `dispose` lets go of it alone). Made in a handler or a `with-scratch`, it all goes as the region ends:
  `rescue` what is kept.
- `varint@ ( a n -- u len )`: the varint at the start of the text alone - its value and the bytes it took; len 0
  where it is cut short or runs past ten bytes (a varint's most; bits past the 64th, which only a tenth byte holds,
  let go). For a frame's own length prefix, or a field read by hand.
- `zigzag> ( u -- n )` and `>zigzag ( n -- u )`: sint32 and sint64's form, the sign in the lowest bit (0 -1 1 -2 as
  0 1 2 3): a sint field is `zigzag>` of what `pb-decode` gives.

What isn't a whole message is an error, nothing of it kept - `catch` it (`error-message` says which): a varint cut
short or over ten bytes, a length or a fixed field past the end, field number 0 or one past 2^29-1, a wire type of
none (6, 7), and groups (3, 4: protobuf's old form of a message within, which no current schema writes). A varint or
fixed64 with a reference's mark (a number from 4.6 to 5.8 million million million) is an error too: kept in a map or
a list it would name an object there (docs/forth.md, Objects), and what a stranger sends names none. `varint@` reads
one, as a number on the stack.

## Writing

Onto bytes (`<bytes>`; `b-data` or `b>string` what is written), a field at a time; its number is 1 to 2^29-1, an
error else.

- `pb-varint ( u field b -- )`: a varint field - uint32, uint64, int32, int64 (a negative number its ten bytes, as
  protobuf writes them), bool, enum.
- `pb-sint ( n field b -- )`: a zigzag varint field - sint32, sint64.
- `pb-fixed32 ( u field b -- )`: four bytes, its low 32 bits - fixed32, sfixed32, a float's bits.
- `pb-fixed64 ( u field b -- )`: eight bytes - fixed64, sfixed64, a double's bits.
- `pb-bytes ( a n field b -- )`: a length and the bytes - a string, bytes, a message within (written onto bytes of
  its own first: `inner b-data 3 b pb-bytes`), a packed run (varints written by `b-varint` onto bytes of their own).
- `b-varint ( u b -- )`: a varint alone, no key - a packed run's numbers, a frame's length prefix.
