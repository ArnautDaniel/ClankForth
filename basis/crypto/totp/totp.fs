\ totp.fs - one-time codes as an authenticator app makes them (RFC 6238, TOTP: RFC 4226's HOTP of the time in 30 s
\ steps; HMAC-SHA1, six digits - what Google's, Microsoft's and every other app's QR codes say).
\
\   totp-secret ( -- s len )                     a new secret, base32: kept for the user, shown once as a QR code
\   secret n s" ann@example.org" s" Queue" totp-uri ( -- s len )   the otpauth:// URI the QR code holds
\   code n secret n last totp-verify ( -- step true | false )      a code typed: this step or the one before or
\                                                after; a step not after `last` refused (a code used twice)
IN: crypto.totp
USING: crypto system urls.encoding ;

<PRIVATE
" ABCDEFGHIJKLMNOPQRSTUVWXYZ234567" permanent constant digits   \ RFC 4648's base32
255 constant none
30 constant step-seconds
1000000 constant six-digits
20 constant secret-bytes    \ (160 bits: RFC 4226's length for HMAC-SHA1)
10 constant secret-least    \ (80 bits, the shortest apps make: a shorter one - "" for not enrolled - no secret at all)
\ each byte's value as a base32 digit (a letter in either case), or none
: digit-values ( -- s )
    {: | b :}  <bytes> to b  256 0 do  none b push  loop
    32 0 do  i  i digits nth  b nth!  loop
    26 0 do  i  i digits nth 32 or  b nth!  loop
    b " " like  b dispose ;
digit-values permanent constant values
: spaced? ( c -- flag )  {: c :}  c 32 =  c [char] - = or  c [char] = = or ;
\ an RFC 4226 code: the HMAC of the counter (eight bytes, the most first), four of its bytes from where its last
\ byte's low four bits say, the top bit off, mod a million
: hotp ( key n counter -- code )
    {: ka kn c | b :}  <bytes> to b  8 0 do  c 56 i 8 * - rshift 255 and b push  loop
    ka kn b b-data hmac-sha1 {: h hn :}
    h hn 1- hn be> 15 and {: at :}   \ (the last byte's low bits: where the four are)
    h at at 4 + be> $7fffffff and six-digits mod
    h dispose  b dispose ;
PRIVATE>

\ bytes as base32 (no padding: as an otpauth URI has it)
: >base32 ( a n -- s len )
    {: a n :}  [: a n >string drop  8 5 regroup  digits translate  rescue ;] with-scratch  dup length ;
\ base32 as its bytes (either case; spaces, dashes and padding passed over); false for what isn't base32
: base32> ( a n -- s len true | false )
    {: a n | out :}
    [: a n >seq [: spaced? 0= ;] filter  values translate {: v :}
       none v index 0< if  v 5 8 regroup rescue to out  then ;] with-scratch
    out 0= if  false exit  then  out dup length true ;

\ a new secret: 20 random bytes as base32 (32 letters and digits)
: totp-secret ( -- s len )  secret-bytes random-bytes {: r rn :}  r rn >base32  r dispose ;
\ the code at a time (seconds since 1970) for a secret (base32): a number below a million; -1 for a secret not base32,
\ or shorter than 10 bytes (an empty one: a user not enrolled - every code of it anyone could make)
: totp-at ( secret n seconds -- code )
    {: sa sn t :}  sa sn base32> 0= if  -1 exit  then  {: k kn :}
    kn secret-least < if  k dispose  -1 exit  then
    k kn t step-seconds / hotp  k dispose ;
<PRIVATE
: %six ( code -- )   \ six digits onto what is being built, leading zeros kept
    {: c :}  six-digits 10 /  begin  dup  while  c over / 10 mod [char] 0 + %c  10 /  repeat  drop ;
PRIVATE>
\ the code now, as six digits (leading zeros kept)
: totp-code ( secret n -- s len )  time-now totp-at {: c :}  [: c %six ;] build  dup length ;
\ a code typed (spaces passed over) against the secret: the step now, the one before or the one after (a clock a
\ little off, a code typed as it changed) - the step it matched, if that is after `last` (the step last signed in
\ with, 0 none: a code seen once - over a shoulder, in a log - can't be used again); false else
: totp-verify ( code n secret n last -- step true | false )
    {: ca cn sa sn last | found :}
    [:  time-now step-seconds / {: now :}
        ca cn >seq [: 32 <> ;] filter {: typed :}
        typed length 6 = if
            2 -1 do
                now i + {: st :}
                st last >  found 0= and if
                    sa sn st step-seconds * totp-at {: c :}
                    c 0>= if  [: c %six ;] build string  typed string same-bytes? if  st to found  then  then
                then
            loop
        then ;] with-scratch
    found if  found true  else  false  then ;
\ the otpauth:// URI an authenticator app reads from a QR code: the account (an email) under the issuer (the site)
: totp-uri ( secret n account n issuer n -- s len )
    {: sa sn aa an ia in :}
    ia in url-encode {: ie ien :}  aa an url-encode {: ae aen :}
    ie ien ae aen sa sn ie ien s" otpauth://totp/{s}:{s}?secret={s}&issuer={s}&algorithm=SHA1&digits=6&period=30" format
    ie dispose  ae dispose ;
