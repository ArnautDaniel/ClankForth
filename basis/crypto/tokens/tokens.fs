\ tokens.fs - what a server gives out that no one may guess or forge: random tokens (a session's id, a CSRF token, a
\ link to reset a password), UUIDs, and values signed with a key (HMAC-SHA256) - a cookie that can't be changed.
\   random-token ( -- s len )  43 characters, 256 bits    uuid4 ( -- s len )  "3f2a...-4...-8..."
\   s" user=7" key sign ( -- s len )  "user=7.<mac>"    signed key unsign ( -- s len true | false )
IN: crypto.tokens
USING: crypto base64 checksums ;

<PRIVATE
32 constant token-bytes
16 constant uuid-bytes
8 constant variant-at   \ (the UUID's byte holding its variant)
46 constant dot
PRIVATE>

\ 256 random bits as the URL form of base64 (a new string): an id no one guesses - a session's, a CSRF token's
: random-token ( -- s len )  token-bytes random-bytes {: s n :}  s n >base64url  s dispose ;
\ so many random bytes as hex digits (a new string)
: random-hex ( n -- s len )  random-bytes {: s n :}  s n >hex  s dispose ;

\ a random UUID (RFC 9562, version 4): 8-4-4-4-12 hex digits (a new string). Its version (4) is its 13th digit and
\ its variant (binary 10) the top of its 17th: those written as they are, the random bits round them as they came
: uuid4 ( -- s len )
    uuid-bytes random-bytes {: r rn :}  r rn >hex {: h hn :}
    variant-at r nth 4 rshift 3 and {: v :}   \ (the variant's digit: 8 9 a b)
    [:  h hn 0 8 s-slice %s  [char] - %c  h hn 8 4 s-slice %s  [char] - %c
        [char] 4 %c  h hn 13 3 s-slice %s  [char] - %c
        v 2 < if  [char] 8 v +  else  [char] a v + 2 -  then %c  h hn 17 3 s-slice %s  [char] - %c
        h hn 20 12 s-slice %s ;] build {: s :}
    r dispose  h dispose  s string ;

\ the text with its MAC by the key after a dot (a new string): a value given out that comes back as it was, or is
\ known not to (a cookie's: the user it is for, an expiry). Not secret - signed: put nothing in it to hide.
: sign ( a n key n -- s len )
    {: a n ka kn :}
    ka kn a n hmac-sha256 {: m mn :}  m mn >base64url {: b bn :}
    a n b bn s" {s}.{s}" format  m dispose  b dispose ;
\ the text a sign gave, if its MAC is the key's (false: changed, or signed by another key)
: unsign ( s n key n -- a n true | false )
    {: sa sn ka kn :}  sa sn s" ." s-find-last {: at :}   \ (the MAC after the last dot: the text may have its own)
    at 0< if  false exit  then
    sa at ka kn sign {: t tn :}
    t tn sa sn same-bytes?  t dispose
    if  sa at true  else  false  then ;
