/* The crypto vocabulary: what a web server's secrets need - SHA-256 (FIPS 180-4), HMAC-SHA256 (RFC 2104),
 * PBKDF2-HMAC-SHA256 (RFC 8018: a password's hash, slow on purpose), and HMAC-SHA1, PBKDF2-HMAC-SHA1 for another
 * system's password hashes (ASP.NET Identity's); AES-256-GCM (a secret kept encrypted); bytes from a secure random
 * source; RS256 signatures (RFC 8017's PKCS#1 v1.5 over SHA-256, what OpenID Connect's tokens are signed with); and a comparison that takes as long
 * whatever the bytes. The work is OpenSSL's (the machine's SHA instructions where there are; a constant-time power
 * for a private key): what is here is its words, their limits, and the signature's padding. Every host has it
 * (USING: crypto ;). Docs: docs/libraries.md, "crypto". */
#include "forth_internal.h"

#include <stdlib.h>
#include <string.h>

#include <openssl/bn.h>
#include <openssl/evp.h>
#include <openssl/hmac.h>
#include <openssl/rand.h>

#define SHA256_DIGEST 32       /* bytes a digest */
#define DIGEST_MAX EVP_MAX_MD_SIZE
#define RANDOM_MAX (1 << 20)   /* random-bytes: at most this many at once */
#define PBKDF2_LENGTH_MAX 1024 /* a derived key's bytes, at most */
#define PBKDF2_ITERATIONS_MAX 100000000L   /* (more: a mistake - it would hold the node for minutes) */
#define AES256_KEY 32          /* AES-256-GCM: a key's bytes ... */
#define GCM_IV 12              /* ... its IV's (NIST SP 800-38D's: 96 bits) ... */
#define GCM_TAG 16             /* ... and its tag's, whole */

static const uint8_t *bytes_arg(Forth *f, size_t *n, const char *word) {   /* ( a n -- ) */
    Cell len = forth_pop(f), a = forth_pop(f);

    return (const uint8_t *)forth_string_arg(f, a, len, word, n);
}
static void push_bytes(Forth *f, const uint8_t *p, size_t n) {   /* ( -- s len ) a new string */
    forth_push(f, (Cell)forth_new_string(f, (const char *)p, n));
    forth_push(f, (Cell)n);
}

/* ---- digests and MACs ---- */

static void digest_word(Forth *f, const EVP_MD *md, const char *word) {   /* ( a n -- s len ) */
    size_t n;
    const uint8_t *p = bytes_arg(f, &n, word);
    uint8_t out[DIGEST_MAX];
    unsigned len;

    forth_worked(f, n, WORK_HASHED);
    if (EVP_Digest(p, n, out, &len, md, NULL) != 1) {
        forth_error(f, "%s: no memory for it", word);
    }
    push_bytes(f, out, len);
}
/* sha256 ( a n -- s len ) the 32-byte digest, a new string */
static void p_sha256(Forth *f, Word *w) { (void)w; digest_word(f, EVP_sha256(), "sha256"); }
/* sha1 ( a n -- s len ) the 20-byte digest - for another system's hashes and checksums, not secrets */
static void p_sha1(Forth *f, Word *w) { (void)w; digest_word(f, EVP_sha1(), "sha1"); }

/* (supervisor.c's: what a node proves it has its pool's secret with) HMAC-SHA-256 of msg, keyed by key: 32 bytes;
 * 0 if OpenSSL couldn't make it (no memory) - then out is no MAC, and its caller refuses the link: 32 zeros there
 * would be a MAC a peer without the secret could send */
int forth_hmac_sha256(const uint8_t *key, size_t key_n, const uint8_t *msg, size_t n, uint8_t *out) {
    unsigned len;

    return key_n <= INT_MAX && HMAC(EVP_sha256(), key, (int)key_n, msg, n, out, &len) != NULL;
}
/* hmac-sha256 ( key n msg n -- s len ), hmac-sha1: the message's MAC by the key (32 bytes, 20), a new string */
static void hmac_word(Forth *f, const EVP_MD *md, const char *word) {
    size_t mn, kn;
    const uint8_t *m = bytes_arg(f, &mn, word), *k = bytes_arg(f, &kn, word);
    uint8_t out[DIGEST_MAX];
    unsigned len;

    forth_worked(f, mn + kn, WORK_HASHED);
    if (kn > INT_MAX || HMAC(md, k, (int)kn, m, mn, out, &len) == NULL) {
        forth_error(f, "%s: no memory for it, or a key too long", word);
    }
    push_bytes(f, out, len);
}
static void p_hmac_sha256(Forth *f, Word *w) { (void)w; hmac_word(f, EVP_sha256(), "hmac-sha256"); }
static void p_hmac_sha1(Forth *f, Word *w) { (void)w; hmac_word(f, EVP_sha1(), "hmac-sha1"); }

/* pbkdf2-sha256 ( password n salt n iterations length -- s len ), pbkdf2-sha1: a key of so many bytes from the
 * password (RFC 8018, 5.2) - the slower, the harder to guess a password by. SHA-1's is for reading hashes another
 * system made (ASP.NET Identity's): a new one is SHA-256's. A job's: on a worker where the task may wait (600 000
 * iterations take an eighth of a second). In: the salt; data: the password; arg the iterations, arg2 the key's
 * length, ctx the digest; out the key. */
static void run_pbkdf2(ForthJob *j) {
    size_t length = (size_t)j->arg2;

    if ((j->out = malloc(length)) == NULL ||
        PKCS5_PBKDF2_HMAC(j->data, (int)j->data_n, (const unsigned char *)j->in, (int)j->in_n, (int)j->arg, j->ctx,
                          (int)length, (unsigned char *)j->out) != 1) {
        j->failed = 1;
        snprintf(j->why, sizeof(j->why), "%s: out of memory", j->word);
        return;
    }
    j->out_n = length;
}
static void pbkdf2_word(Forth *f, const Word *w, const EVP_MD *md, const char *word) {
    ForthJob *j = forth_job_taken(f, word);

    if (j == NULL) {
        Cell length = forth_pop(f), iterations = forth_pop(f);
        size_t sn, pn;
        const uint8_t *salt = bytes_arg(f, &sn, word), *password = bytes_arg(f, &pn, word);

        if (iterations < 1 || iterations > PBKDF2_ITERATIONS_MAX) {
            forth_error(f, "%s: %ld iterations: 1 to %ld", word, (long)iterations, PBKDF2_ITERATIONS_MAX);
        }
        if (length < 1 || length > PBKDF2_LENGTH_MAX) {
            forth_error(f, "%s: a key of %ld bytes: 1 to %d", word, (long)length, PBKDF2_LENGTH_MAX);
        }
        if (sn > INT_MAX || pn > INT_MAX) {
            forth_error(f, "%s: a password or salt too long", word);
        }
        j = forth_job_new(f, run_pbkdf2, word);
        j->in = forth_job_copy(f, j, salt, sn);
        j->in_n = sn;
        j->data = forth_job_copy(f, j, password, pn);
        j->data_n = pn;
        j->arg = iterations;
        j->arg2 = length;
        j->ctx = md;
        if (forth_job_may(f, w)) {
            if ((j = forth_job_wait(f, j)) == NULL) {
                return;   /* (threaded: this primitive again as the task goes on, its key made) */
            }
        } else {
            j->run(j);
        }
    }
    if (j->failed) {
        char why[sizeof(j->why)];

        memcpy(why, j->why, sizeof(why));
        forth_job_free(j);
        forth_error(f, "%s", why);
    }
    push_bytes(f, (const uint8_t *)j->out, j->out_n);
    forth_job_free(j);
}
static void p_pbkdf2_sha256(Forth *f, Word *w) { pbkdf2_word(f, w, EVP_sha256(), "pbkdf2-sha256"); }
static void p_pbkdf2_sha1(Forth *f, Word *w) { pbkdf2_word(f, w, EVP_sha1(), "pbkdf2-sha1"); }

/* ---- secure random bytes, and a comparison that tells nothing by its time ---- */

void forth_secure_random(Forth *f, uint8_t *buf, size_t n) {
    if (n > INT_MAX || RAND_bytes(buf, (int)n) != 1) {
        forth_error(f, "random-bytes: the secure random source failed");
    }
}
/* random-bytes ( n -- s len ) so many bytes from a secure random source (not `random`'s, which a seed replays): a
 * session's id, a salt, a key - a new string */
static void p_random_bytes(Forth *f, Word *w) {
    Cell n = forth_pop(f);
    uint8_t *buf;

    (void)w;
    if (n < 0 || n > RANDOM_MAX) {
        forth_error(f, "random-bytes: %ld bytes: 0 to %d", (long)n, RANDOM_MAX);
    }
    if ((buf = malloc((size_t)n + 1)) == NULL) {
        forth_error(f, "random-bytes: out of memory");
    }
    forth_secure_random(f, buf, (size_t)n);   /* (an error here: buf lost - it hasn't happened on a working system) */
    push_bytes(f, buf, (size_t)n);
    free(buf);
}
/* same-bytes? ( a n a2 n2 -- flag ) the same bytes - looked at all, however soon they differ (a MAC or a token
 * compared so takes as long right or wrong: its time tells a guesser nothing) */
static void p_same_bytes(Forth *f, Word *w) {
    size_t bn, an, i;
    const uint8_t *b = bytes_arg(f, &bn, "same-bytes?"), *a = bytes_arg(f, &an, "same-bytes?");
    unsigned differ = an != bn;

    (void)w;
    for (i = 0; i < an && i < bn; i++) {
        differ |= (unsigned)(a[i] ^ b[i]);
    }
    forth_push(f, differ == 0 ? -1 : 0);
}

/* ---- AES-256-GCM (NIST SP 800-38D): a secret kept encrypted - a 32-byte key, a 12-byte IV never used twice with
 * it (random-bytes), the 16-byte tag that proves the text unchanged ---- */

static void gcm_args(Forth *f, size_t kn, size_t ivn, size_t n, const char *word) {
    if (kn != AES256_KEY || ivn != GCM_IV) {
        forth_error(f, "%s: a key of %d bytes and an IV of %d (given %zu and %zu)", word, AES256_KEY, GCM_IV, kn, ivn);
    }
    if (n > INT_MAX) {
        forth_error(f, "%s: a text too long", word);
    }
    forth_worked(f, n, WORK_HASHED);
}
/* the text run through AES-256-GCM, into out (n bytes); tag the tag made (encrypting) or to be checked (decrypting) -
 * 1, or 0 if OpenSSL failed (no memory) or the tag isn't the text's */
static int gcm_run(int encrypt, const uint8_t *key, const uint8_t *iv, const uint8_t *in, size_t n, uint8_t *out,
                   uint8_t *tag) {
    EVP_CIPHER_CTX *ctx = EVP_CIPHER_CTX_new();
    int len, ok;

    ok = ctx != NULL && EVP_CipherInit_ex(ctx, EVP_aes_256_gcm(), NULL, key, iv, encrypt) == 1 &&
         (n == 0 || EVP_CipherUpdate(ctx, out, &len, in, (int)n) == 1);
    if (ok && !encrypt) {   /* (the tag given before the end: the end checks it) */
        ok = EVP_CIPHER_CTX_ctrl(ctx, EVP_CTRL_GCM_SET_TAG, GCM_TAG, tag) == 1;
    }
    ok = ok && EVP_CipherFinal_ex(ctx, out + n, &len) == 1;
    if (ok && encrypt) {
        ok = EVP_CIPHER_CTX_ctrl(ctx, EVP_CTRL_GCM_GET_TAG, GCM_TAG, tag) == 1;
    }
    EVP_CIPHER_CTX_free(ctx);
    return ok;
}
/* aes-gcm-encrypt ( key n iv n plain n -- cipher n tag n ) the text encrypted (as long as it), and its tag: new
 * strings */
static void p_aes_gcm_encrypt(Forth *f, Word *w) {
    size_t n, ivn, kn;
    const uint8_t *plain = bytes_arg(f, &n, "aes-gcm-encrypt"), *iv = bytes_arg(f, &ivn, "aes-gcm-encrypt");
    const uint8_t *key = bytes_arg(f, &kn, "aes-gcm-encrypt");
    uint8_t tag[GCM_TAG], *out;
    int ok;

    (void)w;
    gcm_args(f, kn, ivn, n, "aes-gcm-encrypt");
    if ((out = malloc(n + 1)) == NULL) {   /* (+1: GCM writes nothing at the end; a 0-byte malloc may be NULL) */
        forth_error(f, "aes-gcm-encrypt: out of memory");
    }
    ok = gcm_run(1, key, iv, plain, n, out, tag);
    if (ok) {
        push_bytes(f, out, n);
    }
    free(out);
    if (!ok) {
        forth_error(f, "aes-gcm-encrypt: OpenSSL failed (no memory?)");
    }
    push_bytes(f, tag, GCM_TAG);
}
/* aes-gcm-decrypt ( key n iv n cipher n tag n -- plain n true | false ) the text decrypted, a new string - false if the
 * tag isn't its (another key, IV or tag, or the text changed): nothing of it given */
static void p_aes_gcm_decrypt(Forth *f, Word *w) {
    size_t tn, n, ivn, kn;
    const uint8_t *tag = bytes_arg(f, &tn, "aes-gcm-decrypt"), *cipher = bytes_arg(f, &n, "aes-gcm-decrypt");
    const uint8_t *iv = bytes_arg(f, &ivn, "aes-gcm-decrypt"), *key = bytes_arg(f, &kn, "aes-gcm-decrypt");
    uint8_t want[GCM_TAG], *out;
    int ok;

    (void)w;
    gcm_args(f, kn, ivn, n, "aes-gcm-decrypt");
    if (tn != GCM_TAG) {
        forth_error(f, "aes-gcm-decrypt: a tag of %d bytes (given %zu)", GCM_TAG, tn);
    }
    if ((out = malloc(n + 1)) == NULL) {
        forth_error(f, "aes-gcm-decrypt: out of memory");
    }
    memcpy(want, tag, GCM_TAG);
    ok = gcm_run(0, key, iv, cipher, n, out, want);
    if (ok) {
        push_bytes(f, out, n);
    } else {
        OPENSSL_cleanse(out, n);   /* (what was decrypted of a text that isn't the key's: not left in the heap) */
    }
    free(out);
    forth_push(f, ok ? -1 : 0);
}

/* ---- RSA (RFC 8017): PKCS#1 v1.5 signatures over SHA-256 - RS256 ----
 * Numbers are big-endian bytes at the words (a JWK's n, e, d base64url-decoded). */
#define RSA_BITS_MAX 4096
#define RSA_BYTES_MIN 64          /* a modulus of 512 bits at least: anything shorter is no key */
#define PKCS1_PAD_MIN 8           /* EM = 00 01 FF..FF 00 T: eight FF at least */
static const uint8_t sha256_info[] = {   /* DigestInfo's DER for SHA-256, before the hash (RFC 8017, 9.2) */
    0x30, 0x31, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x01, 0x05, 0x00, 0x04, 0x20};

/* the modulus's bytes, its leading zeros gone: 0 if it is none (shorter than 512 bits, longer than RSA_BITS_MAX) */
static int modulus_bytes(const uint8_t **p, size_t *n) {
    while (*n > 0 && **p == 0) {
        (*p)++;
        (*n)--;
    }
    return *n >= RSA_BYTES_MIN && *n <= RSA_BITS_MAX / 8;
}
/* x^e mod the modulus, as len big-endian bytes at out (x and the modulus len bytes); 0 if the modulus is even or x
 * not below it. secret: e is a private key's - OpenSSL's constant-time power, how long it takes telling nothing */
static int power_mod(uint8_t *out, const uint8_t *x, const uint8_t *e, size_t en, const uint8_t *mod, size_t len,
                     int secret) {
    BN_CTX *ctx = BN_CTX_new();
    BIGNUM *bx = BN_bin2bn(x, (int)len, NULL), *be = BN_bin2bn(e, (int)en, NULL), *bn = BN_bin2bn(mod, (int)len, NULL);
    BIGNUM *br = BN_new();
    int ok = ctx != NULL && bx != NULL && be != NULL && bn != NULL && br != NULL && en <= RSA_BITS_MAX / 8;

    if (ok) {
        if (secret) {
            BN_set_flags(be, BN_FLG_CONSTTIME);
        }
        ok = BN_is_odd(bn) && BN_cmp(bx, bn) < 0 &&
             (secret ? BN_mod_exp_mont_consttime(br, bx, be, bn, ctx, NULL) : BN_mod_exp(br, bx, be, bn, ctx)) == 1 &&
             BN_bn2binpad(br, out, (int)len) == (int)len;
    }
    BN_clear_free(be);   /* (a private exponent's copy: cleared) */
    BN_free(bx);
    BN_free(bn);
    BN_free(br);
    BN_CTX_free(ctx);
    return ok;
}
/* EMSA-PKCS1-v1_5 of the message, len bytes: 00 01 FF.. 00 DigestInfo hash */
static int pkcs1_sha256(const uint8_t *msg, size_t n, uint8_t *em, size_t len) {
    size_t t = sizeof(sha256_info) + SHA256_DIGEST;
    unsigned dn;

    if (len < t + 3 + PKCS1_PAD_MIN) {
        return 0;
    }
    em[0] = 0;
    em[1] = 1;
    memset(em + 2, 0xff, len - t - 3);
    em[len - t - 1] = 0;
    memcpy(em + len - t, sha256_info, sizeof(sha256_info));
    return EVP_Digest(msg, n, em + len - SHA256_DIGEST, &dn, EVP_sha256(), NULL) == 1;
}

/* rsa-sha256-verify ( msg n sig n modulus n exponent n -- flag ) the signature is the key's over the message: RS256
 * - the key a JWK's n and e, big-endian bytes. The whole encoded message is compared, padding and all. */
static void p_rsa_verify(Forth *f, Word *w) {
    size_t en, mn, sn, n;
    const uint8_t *e = bytes_arg(f, &en, "rsa-sha256-verify"), *mod = bytes_arg(f, &mn, "rsa-sha256-verify");
    const uint8_t *sig = bytes_arg(f, &sn, "rsa-sha256-verify"), *msg = bytes_arg(f, &n, "rsa-sha256-verify");
    uint8_t got[RSA_BITS_MAX / 8], want[RSA_BITS_MAX / 8];
    int ok;

    (void)w;
    forth_worked(f, n, WORK_HASHED);
    ok = modulus_bytes(&mod, &mn) && sn == mn &&   /* (a signature as long as the modulus, and below it: power_mod) */
         power_mod(got, sig, e, en, mod, mn, 0) && pkcs1_sha256(msg, n, want, mn);
    if (ok) {
        unsigned differ = 0;
        size_t i;

        for (i = 0; i < mn; i++) {
            differ |= (unsigned)(got[i] ^ want[i]);
        }
        ok = differ == 0;
    }
    forth_push(f, ok ? -1 : 0);
}
/* rsa-sha256-sign ( msg n modulus n d n -- sig len ) the message signed, RS256, with the private key (its n and d,
 * big-endian bytes) - a new string as long as the modulus */
static void p_rsa_sign(Forth *f, Word *w) {
    size_t dn, mn, n;
    const uint8_t *d = bytes_arg(f, &dn, "rsa-sha256-sign"), *mod = bytes_arg(f, &mn, "rsa-sha256-sign");
    const uint8_t *msg = bytes_arg(f, &n, "rsa-sha256-sign");
    uint8_t em[RSA_BITS_MAX / 8], sig[RSA_BITS_MAX / 8];

    (void)w;
    forth_worked(f, n, WORK_HASHED);
    if (!modulus_bytes(&mod, &mn)) {
        forth_error(f, "rsa-sha256-sign: a modulus of 512 to %d bits, odd", RSA_BITS_MAX);
    }
    if (!pkcs1_sha256(msg, n, em, mn) || !power_mod(sig, em, d, dn, mod, mn, 1)) {
        forth_error(f, "rsa-sha256-sign: no signature with that key");
    }
    push_bytes(f, sig, mn);
}

void forth_crypto_words(Forth *f) {
    static const ForthPrim prims[] = {
        {"sha256", p_sha256, "( a n -- s len )"},
        {"hmac-sha256", p_hmac_sha256, "( key n msg n -- s len )"},
        {"pbkdf2-sha256", p_pbkdf2_sha256, "( password n salt n iterations length -- s len )"},
        {"sha1", p_sha1, "( a n -- s len )"},
        {"hmac-sha1", p_hmac_sha1, "( key n msg n -- s len )"},
        {"pbkdf2-sha1", p_pbkdf2_sha1, "( password n salt n iterations length -- s len )"},
        {"random-bytes", p_random_bytes, "( n -- s len )"},
        {"same-bytes?", p_same_bytes, "( a n a2 n2 -- flag )"},
        {"rsa-sha256-verify", p_rsa_verify, "( msg n sig n modulus n exponent n -- flag )"},
        {"rsa-sha256-sign", p_rsa_sign, "( msg n modulus n d n -- sig len )"},
        {"aes-gcm-encrypt", p_aes_gcm_encrypt, "( key n iv n plain n -- cipher n tag n )"},
        {"aes-gcm-decrypt", p_aes_gcm_decrypt, "( key n iv n cipher n tag n -- plain n true | false )"},
    };
    Vocab *was = forth_current(f), *v = forth_vocab(f, "crypto");

    forth_set_current(f, v);   /* scripts say USING: crypto ; */
    v->state = VOCAB_LOADED;
    forth_define_prims(f, prims, sizeof(prims) / sizeof(prims[0]));
    forth_set_current(f, was);
}
