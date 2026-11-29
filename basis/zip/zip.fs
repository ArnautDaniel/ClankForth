\ zip.fs - a zip file made (PKZIP's: what .xlsx, .docx and .zip are): files added, each deflated (or stored, if that
\ is no smaller), their names UTF-8.
\
\   <zip> {: z :}
\   s" <xml .../>" s" xl/workbook.xml" z zip-add     \ a file: its bytes, its name in the zip
\   z zip-done ( -- b )                               \ the zip's bytes (a byte buffer); z let go
\
\ Every file is dated 1980-01-01 (a zip's dates are local times with no zone: none is more right than another, and
\ the same files make the same zip). A zip of 65,535 files or 4 GB at most (no ZIP64).
IN: zip
USING: compression checksums.crc32 accessors ;

TUPLE: zip-file  data central count ;

<PRIVATE
$04034b50 constant local-signature   $02014b50 constant central-signature   $06054b50 constant end-signature
20 constant zip-version        \ 2.0: deflate
$0800 constant utf8-names      \ (bit 11: the names are UTF-8)
0 constant stored   8 constant deflated
0 constant dos-time   33 constant dos-date   \ 00:00, 1980-01-01 ((0 << 9) | (1 << 5) | 1)
65535 constant files-max
: le16 ( x b -- )  {: x b :}  x 255 and b b-push  x 8 rshift 255 and b b-push ;
: le32 ( x b -- )  {: x b :}  x b le16  x 16 rshift b le16 ;
\ what a local header and a central record share: version, flags, method, time, date, crc, sizes, name's length
: common ( method crc csize usize nlen b -- )
    {: m crc cs us nl b :}
    zip-version b le16  utf8-names b le16  m b le16  dos-time b le16  dos-date b le16
    crc b le32  cs b le32  us b le32  nl b le16  0 b le16 ;   \ (no extra field)
PRIVATE>

: <zip> ( -- z )  <bytes> <bytes> 0 <zip-file> ;
\ a file of these bytes under that name ("dir/file.xml": / between folders)
: zip-add ( a n name n z -- )
    {: a n na nn z | body m :}
    z count>> files-max >= abort" zip: 65,535 files at most"
    a n crc32 {: crc :}
    a n deflate {: d dn :}
    dn n < if  d dn  deflated  else  a n  stored  then  to m  {: ba bn :}
    z data>> b-length {: offset :}
    local-signature z data>> le32  m crc bn n nn z data>> common
    na nn z data>> b-append  ba bn z data>> b-append
    central-signature z central>> le32  zip-version z central>> le16  m crc bn n nn z central>> common
    0 z central>> le16  0 z central>> le16  0 z central>> le16  0 z central>> le32   \ (no comment; disk 0; attributes)
    offset z central>> le32  na nn z central>> b-append
    d dispose
    z count>> 1+ z swap >>count drop ;
\ the zip's bytes: what was added, its central directory and its end; z let go
: zip-done ( z -- b )
    {: z :}  z data>> {: b :}
    b b-length {: at :}  z central>> b-data b b-append  z central>> b-length {: size :}
    end-signature b le32  0 b le16  0 b le16  z count>> b le16  z count>> b le16
    size b le32  at b le32  0 b le16
    z central>> dispose  z dispose
    b ;
