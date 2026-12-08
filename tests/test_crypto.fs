\ crypto (src/crypto.c): SHA-256 by FIPS 180's vectors, HMAC-SHA256 by RFC 4231's, PBKDF2-HMAC-SHA256 by RFC 7914's;
\ SHA-1, HMAC-SHA1 and PBKDF2-HMAC-SHA1 by FIPS 180's, RFC 2202's and RFC 6070's;
\ the system's random bytes; a comparison all the way. crypto.passwords and crypto.tokens on them.
IN: test-crypto
USING: tester crypto checksums base64 crypto.passwords crypto.tokens ;

: hex= ( s len a n -- flag )  {: s sn ea en :}  s sn >hex {: h hn :}  h hn ea en s=  h dispose  s dispose ;

testing SHA-256: FIPS 180-4's vectors (one block, none, two)
T{ s" abc" sha256 s" ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad" hex= -> true }T
T{ s" " sha256 s" e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855" hex= -> true }T
T{ s" abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq" sha256
   s" 248d6a61d20638b8e5c026930c3e6039a33ce45964ff2167f6ecedd419db06c1" hex= -> true }T
create million 1000000 allot  million 1000000 char a fill
T{ million 1000000 sha256 s" cdc76e5c9914fb9281a1c7e284d73e67f1809a48a497200e046d39ccc7112cd0" hex= -> true }T
testing HMAC-SHA256: RFC 4231's cases 2 (a short key) and 6 (a key longer than a block)
T{ s" Jefe" s" what do ya want for nothing?" hmac-sha256
   s" 5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843" hex= -> true }T
create long-key 131 allot  long-key 131 $aa fill
T{ long-key 131 s" Test Using Larger Than Block-Size Key - Hash Key First" hmac-sha256
   s" 60e431591ee0b67f0d8a26aacbf5b77f8e0bc6213728c5140546040f0ee37f54" hex= -> true }T
testing PBKDF2-HMAC-SHA256: RFC 7914's vectors (1 iteration; 4096, a key longer than a digest); out of bounds an error
T{ s" passwd" s" salt" 1 64 pbkdf2-sha256
   s" 55ac046e56e3089fec1691c22544b605f94185216dde0465e68b9d57c20dacbc49ca9cccf179b645991664b39d77ef317c71b845b1e30bd509112041d3a19783" hex= -> true }T
T{ s" password" s" salt" 4096 32 pbkdf2-sha256
   s" c5e478d59288c841aa530db6845c4c8d962893a001ce4e11a4963873aa98134a" hex= -> true }T
T{ s" p" s" s" 0 32 ' pbkdf2-sha256 catch nip nip nip nip nip nip -> -1 }T
T{ s" p" s" s" 1 0 ' pbkdf2-sha256 catch nip nip nip nip nip nip -> -1 }T
testing AES-256-GCM: the GCM spec's test cases 13 (nothing, a zero key) and 15; the tag checked (R26-5)
: unhex ( a n -- s len )  hex> drop ;
: k15 ( -- s len )  s" feffe9928665731c6d6a8f9467308308feffe9928665731c6d6a8f9467308308" unhex ;
: iv15 ( -- s len )  s" cafebabefacedbaddecaf888" unhex ;
: p15 ( -- s len )  s" d9313225f88406e5a55909c5aff5269a86a7a9531534f7da2e4c303d8a318a721c3c0c95956809532fcf0e2449a6b525b16aedf5aa0de657ba637b391aafd255" unhex ;
: c15 ( -- s len )  s" 522dc1f099567d07f47f37a32a84427d643a8cdcbfe5c0c97598a2bd2555d1aa8cb08e48590dbb3da7b08b1056828838c5f61e6393ba7a0abcc9f662898015ad" unhex ;
: t15 ( -- s len )  s" b094dac5d93471bdec1a502270e3cc6c" unhex ;
create zeros32 32 allot  zeros32 32 0 fill
T{ zeros32 32 zeros32 12 s" " aes-gcm-encrypt  s" 530f8afbc74536b9a963b4f1c4cb738b" hex=  rot dispose -> 0 true }T
T{ k15 iv15 p15 aes-gcm-encrypt  t15 s=  >r  c15 s=  r> -> true true }T
T{ k15 iv15 c15 t15 aes-gcm-decrypt  >r  p15 s=  r> -> true true }T
: flipped ( -- s len )  s" b194dac5d93471bdec1a502270e3cc6c" unhex ;   \ (a tag one bit off)
T{ k15 iv15 c15 flipped aes-gcm-decrypt -> false }T
T{ zeros32 32 iv15 c15 t15 aes-gcm-decrypt -> false }T
: round-trip ( -- flag )  k15 iv15 s" round trip" aes-gcm-encrypt {: c cn t tn :}  k15 iv15 c cn t tn aes-gcm-decrypt drop  s" round trip" s= ;
T{ round-trip -> true }T
T{ zeros32 16 iv15 s" x" ' aes-gcm-encrypt catch  nip nip nip nip nip nip -> -1 }T   \ (a key not 32 bytes: an error)
T{ k15 zeros32 16 s" x" ' aes-gcm-encrypt catch  nip nip nip nip nip nip -> -1 }T   \ (an IV not 12)
T{ k15 iv15 c15 zeros32 8 ' aes-gcm-decrypt catch  nip nip nip nip nip nip nip nip -> -1 }T   \ (a tag not 16)
testing SHA-1: FIPS 180's vectors (one block, none, two, a million a's)
T{ s" abc" sha1 s" a9993e364706816aba3e25717850c26c9cd0d89d" hex= -> true }T
T{ s" " sha1 s" da39a3ee5e6b4b0d3255bfef95601890afd80709" hex= -> true }T
T{ s" abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq" sha1
   s" 84983e441c3bd26ebaae4aa1f95129e5e54670f1" hex= -> true }T
T{ million 1000000 sha1 s" 34aa973cd4c4daa4f61eeb2bdbad27316534016f" hex= -> true }T
testing HMAC-SHA1: RFC 2202's cases 2 (a short key) and 6 (a key longer than a block)
T{ s" Jefe" s" what do ya want for nothing?" hmac-sha1 s" effcdf6ae5eb2fa2d27416d5f184df9c259a7c79" hex= -> true }T
T{ long-key 80 s" Test Using Larger Than Block-Size Key - Hash Key First" hmac-sha1
   s" aa4ae5e15272d00e95705637ce8a3b55ed402112" hex= -> true }T
testing PBKDF2-HMAC-SHA1: RFC 6070's vectors (1, 2 and 4096 iterations; a key longer than a digest)
T{ s" password" s" salt" 1 20 pbkdf2-sha1 s" 0c60c80f961f0e71f3a9b524af6012062fe037a6" hex= -> true }T
T{ s" password" s" salt" 2 20 pbkdf2-sha1 s" ea6c014dc72d6f8ccd1ed92ace1d41f0d8de8957" hex= -> true }T
T{ s" password" s" salt" 4096 20 pbkdf2-sha1 s" 4b007901b765489abead49d926f721d065a429c1" hex= -> true }T
T{ s" passwordPASSWORDpassword" s" saltSALTsaltSALTsaltSALTsaltSALTsalt" 4096 25 pbkdf2-sha1
   s" 3d2eec4fe41c849b80c8d83662c0e44a8b291a964cf2f07038" hex= -> true }T
T{ s" p" s" s" 0 20 ' pbkdf2-sha1 catch nip nip nip nip nip nip -> -1 }T
testing an ASP.NET Identity 2 hash (made by Python's hashlib): its password, not another; not of the form, false
: v2-hash ( -- a n )  s" AAABAgMEBQYHCAkKCwwNDg/UWACWdUIHigknKcLi6xkd45Y0F6jeV7yCfhMjAjLM7Q==" ;
T{ s" Hunter2!" v2-hash aspnet-v2-ok? -> true }T
T{ s" hunter2!" v2-hash aspnet-v2-ok? -> false }T
T{ s" correct horse" s" AAABAgMEBQYHCAkKCwwNDg+d2FbDdriytxO2vgdAVMuIpGVW4BGF6o0NJn8znGUhaQ==" aspnet-v2-ok? -> true }T
T{ s" Hunter2!" s" AQAAAAEAACcQAAAAEJ4" aspnet-v2-ok? -> false }T   \ (a V3 hash's start: not V2)
T{ s" Hunter2!" s" not base64!" aspnet-v2-ok? -> false }T
T{ v2-hash rehash? -> true }T   \ (signed in: kept again as hash-password's)
testing random-bytes: so many, not the same twice; out of bounds an error
T{ 32 random-bytes nip -> 32 }T
T{ 16 random-bytes 16 random-bytes same-bytes? -> false }T
T{ 0 random-bytes nip -> 0 }T
T{ -1 ' random-bytes catch nip -> -1 }T
testing same-bytes?: equal, a byte off, a length off
T{ s" token" s" token" same-bytes? -> true }T
T{ s" token" s" tokeN" same-bytes? -> false }T
T{ s" token" s" toke" same-bytes? -> false }T
T{ s" " s" " same-bytes? -> true }T

testing passwords: hashed with a salt of their own, checked back, wrong ones refused, old hashes known
1000 to password-iterations
: hashed ( -- a n )  s" correct horse" hash-password ;
variable kept-a   variable kept-n   hashed kept-n ! kept-a !
: kept ( -- a n )  kept-a @ kept-n @ ;
T{ kept s" pbkdf2-sha256$1000$" s-starts? -> true }T
T{ s" correct horse" kept check-password -> true }T
T{ s" correct horsE" kept check-password -> false }T
T{ s" " kept check-password -> false }T
T{ hashed kept s= -> false }T   \ (each its own salt)
T{ s" x" s" pbkdf2-sha256$1000$nope" check-password -> false }T
T{ s" x" s" md5$1$AAAA$AAAA" check-password -> false }T
T{ s" x" s" pbkdf2-sha256$zz$AAAA$AAAA" check-password -> false }T
T{ s" x" s" pbkdf2-sha256$1000$!!$AAAA" check-password -> false }T
T{ kept rehash? -> false }T
2000 to password-iterations
T{ kept rehash? -> true }T
T{ s" correct horse" kept check-password -> true }T   \ (its own iterations: still right)
600000 to password-iterations

testing tokens: random tokens, UUIDs (version 4, its variant), values signed and checked
T{ random-token nip -> 43 }T
T{ random-token random-token s= -> false }T
T{ 8 random-hex nip -> 16 }T
: uuid-ok? ( a n -- flag )
    {: a n :}  n 36 <> if  false exit  then
    a n >seq {: u :}  8 u nth [char] - =  14 u nth [char] 4 = and
    19 u nth  " 89ab" contains?  and ;
T{ uuid4 uuid-ok? -> true }T
T{ uuid4 uuid4 s= -> false }T
variable signed-a   variable signed-n   s" user=7;exp=1700000000" s" server key" sign signed-n ! signed-a !
: signed ( -- a n )  signed-a @ signed-n @ ;
T{ signed s" user=7;exp=1700000000." s-starts? -> true }T
T{ signed s" server key" unsign  -rot s" user=7;exp=1700000000" s= -> true true }T
T{ signed s" other key" unsign -> false }T
: tampered ( -- a n )   \ (its sixth byte another)
    signed >seq [: {: c i :}  i 5 = if  [char] 8  else  c  then ;] map-index string ;
T{ tampered s" server key" unsign -> false }T
T{ s" no dot here" s" server key" unsign -> false }T
T{ s" " s" k" sign s" k" unsign rot drop -> 0 true }T

testing check-password of a kept hash whose iterations are no number a cell holds, or more than any of ours: false
T{ s" pw" s" pbkdf2-sha256$99999999999999999999$AA==$AA==" check-password -> false }T
T{ s" pw" s" pbkdf2-sha256$999999999999$AA==$AA==" check-password -> false }T   \ (hours of work asked for: not done)
T{ s" pw" s" pbkdf2-sha256$$10$AA==$AA==" check-password  s" pw" s" pbkdf2-sha256$1.5$AA==$AA==" check-password -> false false }T

testing uuid4's version and variant: its 15th character 4, its 20th one of 8 9 a b - a hundred times
: uuid-shaped? ( a n -- flag )  {: a n :}  a n 14 1 s-slice s" 4" s=  s" 89ab" a n 19 1 s-slice s-find 0>= and  n 36 = and ;
: well-formed ( -- flag )  true  100 0 do  uuid4 2dup uuid-shaped? rot dispose nip and  loop ;
T{ well-formed -> true }T

testing AES-128-CCM: RFC 3610's packet vector 1 (a tag of 8); a tag of 4; the header checked, not encrypted
: kccm ( -- s len )  s" c0c1c2c3c4c5c6c7c8c9cacbcccdcecf" unhex ;
: nccm ( -- s len )  s" 00000003020100a0a1a2a3a4a5" unhex ;
: hccm ( -- s len )  s" 0001020304050607" unhex ;
: pccm ( -- s len )  s" 08090a0b0c0d0e0f101112131415161718191a1b1c1d1e" unhex ;
T{ kccm nccm hccm pccm 8 aes-ccm-seal
   s" 588c979a61c663d2f066d0c2c0f989806d5f6b61dac38417e8d12cfdf926e0" hex= -> true }T
: sealed4 ( -- s len )  kccm nccm hccm pccm 4 aes-ccm-seal ;
T{ sealed4 nip -> 27 }T
T{ kccm nccm hccm sealed4 4 aes-ccm-open  >r  pccm s=  r> -> true true }T
T{ kccm nccm s" another header" sealed4 4 aes-ccm-open -> false }T                  \ (the header changed)
: bent ( -- s len )  s" 598c979a61c663d2f066d0c2c0f989806d5f6b61dac38417e8d12cfdf926e0" unhex ;   \ (its first bit)
T{ kccm nccm hccm bent 8 aes-ccm-open -> false }T                                    \ (the text changed)
T{ zeros32 16 nccm hccm sealed4 4 aes-ccm-open -> false }T                           \ (another key)
T{ kccm nccm hccm s" abc" 4 aes-ccm-open -> false }T                                 \ (shorter than its tag)
T{ kccm nccm s" " s" " 4 aes-ccm-seal nip -> 4 }T                                    \ (nothing sealed: its tag alone)
T{ kccm nccm s" " kccm nccm s" " s" " 4 aes-ccm-seal 4 aes-ccm-open  >r nip r> -> 0 true }T
T{ zeros32 32 nccm hccm pccm 4 ' aes-ccm-seal catch nip nip nip nip nip nip nip nip nip -> -1 }T   \ (a key not 16 bytes)
T{ kccm nccm hccm pccm 3 ' aes-ccm-seal catch nip nip nip nip nip nip nip nip nip -> -1 }T         \ (a tag of 3)

testing ECDSA P-256: RFC 6979's key and its signature of "sample" checked; a key's own signature; what isn't its
: d256 ( -- s len )  s" c9afa9d845ba75166b5c215767b1d6934e50c3db36e89b127b8a622b120f6721" unhex ;
: q256 ( -- s len )
    s" 60fed4ba255a9d31c961eb74c6356d68c049b8923b61fa6ce669622e60f29fb67903fe1008b8bc99a41ae9e95628bc64f2f1b20c2d7e9f5177a3c294d4462299" unhex ;
: sig256 ( -- s len )
    s" efd48b2aacb6a8fd1140dd9cd45e81d69d2c877b56aaf991c34d0ea84eaf3716f7cb1c942d657c41d436c7a1b6e29f65f3e900dbb9aff4064dc4ab2f843acda8" unhex ;
T{ d256 ecdsa-p256-public  q256 s= -> true }T
T{ s" sample" sig256 q256 ecdsa-p256-verify -> true }T
T{ s" simple" sig256 q256 ecdsa-p256-verify -> false }T
: signed? ( a n -- flag )  {: a n :}  a n d256 q256 ecdsa-p256-sign {: s sn :}  sn 64 =  a n s sn q256 ecdsa-p256-verify and ;
T{ s" drone 7 is down" signed? -> true }T
: fresh-key-signs? ( -- flag )
    ecdsa-p256-keypair {: d dn q qn :}  s" an order" d dn q qn ecdsa-p256-sign {: s sn :}
    dn 32 =  qn 64 = and  s" an order" s sn q qn ecdsa-p256-verify and  s" an order" s sn q256 ecdsa-p256-verify 0= and ;
T{ fresh-key-signs? -> true }T
T{ s" sample" sig256 zeros32 32 ecdsa-p256-verify -> false }T        \ (a key of the wrong length)
T{ s" sample" zeros32 32 q256 ecdsa-p256-verify -> false }T          \ (a signature of the wrong length)
: off-curve ( -- s len )   \ (q256, its first bit changed)
    s" 61fed4ba255a9d31c961eb74c6356d68c049b8923b61fa6ce669622e60f29fb67903fe1008b8bc99a41ae9e95628bc64f2f1b20c2d7e9f5177a3c294d4462299" unhex ;
T{ s" sample" sig256 off-curve ecdsa-p256-verify -> false }T         \ (a key that is no point of the curve)

test-summary
