\ crypto.totp (basis/crypto/totp): base32 (RFC 4648's examples), codes at RFC 6238's times (its SHA-1 vectors, at six
\ digits), a code typed checked - this step, the next, not one used before - and the otpauth URI
IN: test-crypto-totp
USING: tester system crypto.totp ;

testing base32, there and back (RFC 4648 section 10); either case, spaces and padding passed over; not base32: false
T{ s" foobar" >base32 s" MZXW6YTBOI" s= -> true }T
T{ s" f" >base32 s" MY" s= -> true }T
T{ s" MZXW6YTBOI" base32> drop s" foobar" s= -> true }T
T{ s" mzxw 6ytb oi==" base32> drop s" foobar" s= -> true }T
T{ s" MZXW1" base32> -> false }T   \ (1 is no base32 digit)

testing codes at RFC 6238's times (the secret "12345678901234567890"; its eight digits' last six)
: rfc-secret ( -- a n )  s" GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ" ;
T{ s" 12345678901234567890" >base32 rfc-secret s= -> true }T
T{ rfc-secret 59 totp-at  rfc-secret 1111111109 totp-at -> 287082 81804 }T
T{ rfc-secret 1234567890 totp-at  rfc-secret 2000000000 totp-at -> 5924 279037 }T
T{ s" not base32!" 59 totp-at -> -1 }T
T{ s" " 59 totp-at  s" MZXW6YTBOI" 59 totp-at -> -1 -1 }T   \ (empty, and 6 bytes: no secret)
T{ s" 000000" s" " 0 totp-verify -> false }T

testing a code checked: the step now (and one either side), its step given back; not one after `last` refused
: now-step ( -- n )  time-now 30 / ;
T{ rfc-secret totp-code nip -> 6 }T
T{ rfc-secret totp-code rfc-secret 0 totp-verify  swap now-step - abs 1 <= -> true true }T
: used ( -- step )  rfc-secret totp-code rfc-secret 0 totp-verify drop ;
T{ rfc-secret totp-code rfc-secret used totp-verify -> false }T   \ (the same code again: refused)
: wrong-refused? ( -- flag )   \ "000000" refused - unless it is the code now
    s" 000000" rfc-secret 0 totp-verify dup if  nip  then  0=  rfc-secret totp-code s" 000000" s=  or ;
T{ wrong-refused? -> true }T
T{ s" 12345" rfc-secret 0 totp-verify -> false }T   \ (not six digits)
: spaced ( -- s len )  rfc-secret totp-code {: c n :}  c n 0 3 s-slice s"  " s+  c n 3 3 s-slice s+ ;
T{ spaced rfc-secret 0 totp-verify nip -> true }T   \ ("123 456": as an app shows it)

testing a new secret: 32 base32 digits, 20 bytes; the otpauth URI for its QR code
T{ totp-secret  2dup nip  -rot base32> drop nip -> 32 20 }T
T{ s" JBSWY3DP" s" ann@example.org" s" Work Queue" totp-uri
   s" otpauth://totp/Work%20Queue:ann%40example.org?secret=JBSWY3DP&issuer=Work%20Queue&algorithm=SHA1&digits=6&period=30" s= -> true }T

testing nothing kept: a code made and checked, a time's code - what they make between let go
: checked ( -- )  rfc-secret totp-code {: c n :}  c n rfc-secret 0 totp-verify 2drop  c dispose ;
T{ objects  checked  rfc-secret 59 totp-at drop  objects swap - -> 0 }T

test-summary
