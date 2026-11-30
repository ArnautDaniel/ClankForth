\ zip and xml (basis/zip, basis/xml): a zip made - files deflated or stored, names UTF-8 - read back as a zip reader
\ reads it (its local headers, central directory and end); text escaped for XML
IN: test-zip
USING: tester system compression checksums.crc32 zip xml ;

: le16@ ( b i -- x )  {: b i :}  i b nth  i 1+ b nth 8 lshift or ;
: le32@ ( b i -- x )  {: b i :}  b i le16@  b i 2 + le16@ 16 lshift or ;
: big-text ( -- a n )  [: 2000 0 do  s" hello hello " %s  loop ;] build string ;
: made ( -- b )
    <zip> {: z :}
    big-text s" xl/sheet1.xml" z zip-add
    s" ab" s" tiny.txt" z zip-add
    s" " s" café/empty" z zip-add
    z zip-done ;
made constant zipped

testing the end record: three files, the central directory where it says; each record its signature
: end-at ( -- i )  zipped b-length 22 - ;
T{ zipped end-at le32@  zipped end-at 10 + le16@ -> $06054b50 3 }T
: central-at ( -- i )  zipped end-at 16 + le32@ ;
T{ zipped central-at le32@  zipped 0 le32@ -> $02014b50 $04034b50 }T
testing the first file deflated (smaller than its text), its CRC and size; the second stored (deflate no smaller)
T{ zipped 8 le16@  zipped 22 le32@  zipped 18 le32@ big-text nip < -> 8 24000 true }T
T{ zipped 14 le32@  big-text crc32 = -> true }T
: second-at ( -- i )  zipped 18 le32@  30 + 13 + ;   \ (past the first's header, name and data)
T{ zipped second-at le32@  zipped second-at 8 + le16@ -> $04034b50 0 }T
testing the first file's bytes inflated back as they were
: first-back ( -- flag )
    zipped b-data drop 30 13 + + zipped 18 le32@ 100000 inflate 0= if  false exit  then  big-text s= ;
T{ first-back -> true }T

testing xml-escaped: & < > " ' as entities, control bytes left out, tab and line ends kept
T{ s\" Tom & Jerry <3 \"x\" 'y' >" xml-escaped s" Tom &amp; Jerry &lt;3 &quot;x&quot; &apos;y&apos; &gt;" s= -> true }T
T{ s\" a\x01b\tc\nd" xml-escaped s\" ab\tc\nd" s= -> true }T
T{ s" plain" xml-escaped s" plain" s= -> true }T

test-summary
