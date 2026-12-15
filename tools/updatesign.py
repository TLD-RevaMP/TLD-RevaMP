#!/usr/bin/env python3
"""Ed25519 for the RevaMP updater, in plain Python (no packages), from the RFC 8032 reference code.

The updater (docs/plans/AUTO-UPDATE-PLAN.md) installs only what a maintainer signed. This tool makes TEST keys and
signs TEST files for the M0 spike and the unit tests. A key it makes is a test key: keep it out of the repository.

  tools/updatesign.py selftest                     the RFC 8032 test vectors (sign and verify)
  tools/updatesign.py keygen <secret-file>          a new random test key; prints its public key (hex)
  tools/updatesign.py sign <secret-file> <file>     writes <file>.sig (the 64-byte signature, hex)
  tools/updatesign.py verify <public-hex> <file>    checks <file>.sig

The mod catalog is signed the same way: sign <key> packaging/mods.json writes packaging/mods.json.sig, which the game
reads next to the catalog (ModCatalog.Trust "Signed"); tools/validate_manifest.py --pubkey <hex> checks it.
"""
import hashlib, os, pathlib, sys

P = 2 ** 255 - 19
Q = 2 ** 252 + 27742317777372353535851937790883648493


def _inv(x): return pow(x, P - 2, P)


D = -121665 * _inv(121666) % P
SQRT_M1 = pow(2, (P - 1) // 4, P)


def _add(a, b):
    A, B = (a[1] - a[0]) * (b[1] - b[0]) % P, (a[1] + a[0]) * (b[1] + b[0]) % P
    C, Dd = 2 * a[3] * b[3] * D % P, 2 * a[2] * b[2] % P
    E, F, G, H = B - A, Dd - C, Dd + C, B + A
    return (E * F, G * H, F * G, E * H)


def _mul(s, p):
    q = (0, 1, 1, 0)
    while s > 0:
        if s & 1: q = _add(q, p)
        p = _add(p, p)
        s >>= 1
    return q


def _equal(a, b):
    return (a[0] * b[2] - b[0] * a[2]) % P == 0 and (a[1] * b[2] - b[1] * a[2]) % P == 0


def _recover_x(y, sign):
    if y >= P: return None
    x2 = (y * y - 1) * _inv(D * y * y + 1)
    if x2 == 0: return None if sign else 0
    x = pow(x2, (P + 3) // 8, P)
    if (x * x - x2) % P != 0: x = x * SQRT_M1 % P
    if (x * x - x2) % P != 0: return None
    if (x & 1) != sign: x = P - x
    return x


_GY = 4 * _inv(5) % P
_GX = _recover_x(_GY, 0)
G = (_GX, _GY, 1, _GX * _GY % P)


def _compress(p):
    zinv = _inv(p[2]); x = p[0] * zinv % P; y = p[1] * zinv % P
    return int.to_bytes(y | ((x & 1) << 255), 32, "little")


def _decompress(s):
    if len(s) != 32: return None
    y = int.from_bytes(s, "little"); sign = y >> 255; y &= (1 << 255) - 1
    x = _recover_x(y, sign)
    return None if x is None else (x, y, 1, x * y % P)


def _hq(*parts): return int.from_bytes(hashlib.sha512(b"".join(parts)).digest(), "little") % Q


def _expand(secret):
    if len(secret) != 32: raise ValueError("an Ed25519 secret key is 32 bytes")
    h = hashlib.sha512(secret).digest()
    a = int.from_bytes(h[:32], "little")
    a &= (1 << 254) - 8; a |= 1 << 254
    return a, h[32:]


def public_key(secret): return _compress(_mul(_expand(secret)[0], G))


def sign(secret, msg):
    a, prefix = _expand(secret)
    A = _compress(_mul(a, G))
    r = _hq(prefix, msg)
    Rs = _compress(_mul(r, G))
    s = (r + _hq(Rs, A, msg) * a) % Q
    return Rs + int.to_bytes(s, 32, "little")


def verify(public, msg, sig):
    if len(public) != 32 or len(sig) != 64: return False
    A = _decompress(public)
    if A is None: return False
    Rs = sig[:32]; R = _decompress(Rs)
    if R is None: return False
    s = int.from_bytes(sig[32:], "little")
    if s >= Q: return False
    return _equal(_mul(s, G), _add(R, _mul(_hq(Rs, public, msg), A)))


# RFC 8032 section 7.1, tests 1 to 3: secret, public, message, signature (hex)
VECTORS = [
    ("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60",
     "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a", "",
     "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b"),
    ("4ccd089b28ff96da9db6c346ec114e0f5b8a319f35aba624da8cf6ed4fb8a6fb",
     "3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c", "72",
     "92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da085ac1e43e15996e458f3613d0f11d8c387b2eaeb4302aeeb00d291612bb0c00"),
    ("c5aa8df43f9f837bedb7442f31dcb7b166d38535076f094b85ce3a2e0b4458f7",
     "fc51cd8e6218a1a38da47ed00230f0580816ed13ba3303ac5deb911548908025", "af82",
     "6291d657deec24024827e69c3abe01a30ce548a284743a445e3680d7db5ac3ac18ff9b538d16f290ae67f760984dc6594a7c15e9716ed28dc027beceea1ec40a"),
]


def selftest():
    for i, (sk, pk, msg, sig) in enumerate(VECTORS, 1):
        sk, pk, msg, sig = (bytes.fromhex(x) for x in (sk, pk, msg, sig))
        assert public_key(sk) == pk, f"vector {i}: public key"
        assert sign(sk, msg) == sig, f"vector {i}: signature"
        assert verify(pk, msg, sig), f"vector {i}: verify"
        bad = bytearray(sig); bad[0] ^= 1
        assert not verify(pk, msg, bytes(bad)), f"vector {i}: a changed signature passed"
        assert not verify(pk, msg + b"x", sig), f"vector {i}: a changed message passed"
    print(f"ed25519 selftest: {len(VECTORS)} RFC 8032 vectors OK")


def main(argv):
    if not argv or argv[0] in ("-h", "--help"): print(__doc__); return 0
    cmd = argv[0]
    if cmd == "selftest": selftest(); return 0
    if cmd == "keygen" and len(argv) == 2:
        path = pathlib.Path(argv[1])
        if path.exists(): sys.exit(f"{path} exists; not overwriting a key")
        secret = os.urandom(32)
        fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
        with os.fdopen(fd, "w") as f: f.write(secret.hex() + "\n")
        print(public_key(secret).hex()); return 0
    if cmd == "sign" and len(argv) == 3:
        secret = bytes.fromhex(pathlib.Path(argv[1]).read_text().strip())
        data = pathlib.Path(argv[2]).read_bytes()
        pathlib.Path(argv[2] + ".sig").write_text(sign(secret, data).hex() + "\n"); return 0
    if cmd == "verify" and len(argv) == 3:
        ok = verify(bytes.fromhex(argv[1]), pathlib.Path(argv[2]).read_bytes(),
                    bytes.fromhex(pathlib.Path(argv[2] + ".sig").read_text().strip()))
        print("signature OK" if ok else "signature BAD"); return 0 if ok else 1
    print(__doc__); return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
