\ checksums.crc32: CRC-32 by its check value - a suite of its own, for it is in every build (zlib's work where zlib
\ is, the system's own table where it is left out: the same answers), and SHA-1's suite is not
IN: test-checksums-crc32
USING: tester checksums.crc32 ;

testing CRC-32: its check value, the empty string's, carried on over pieces
T{ s" 123456789" crc32 -> $cbf43926 }T
T{ s" " crc32 -> 0 }T
T{ 0 s" 1234" crc32-more s" 56789" crc32-more -> $cbf43926 }T
T{ s" The quick brown fox jumps over the lazy dog" crc32 -> $414fa339 }T
T{ s" 123456789" crc32-hex  s" cbf43926" s= -> true }T

T{ s" a" crc32 -> $e8b7be43 }T
T{ s" abc" crc32 -> $352441c2 }T

test-summary
