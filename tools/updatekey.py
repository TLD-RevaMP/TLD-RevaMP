#!/usr/bin/env python3
"""A maintainer's RevaMP release key (docs/plans/AUTO-UPDATE-PLAN.md, "Key handling"; docs/RELEASE-KEYS.md).

Each maintainer has their own Ed25519 key. Its private half lives in one file outside the repository, encrypted with the
maintainer's passphrase; its public half is compiled into RevaMP (Updater.UpdateKeys), so the game installs only what a
maintainer signed. Plain Python 3 (Linux and Windows), no packages.

  python tools/updatekey.py create [file]    a new key: asks a passphrase twice, writes the file, prints the PUBLIC key
  python tools/updatekey.py public [file]    prints the public key (no passphrase needed)
  python tools/updatekey.py check [file]     asks the passphrase and checks it opens the key

[file] defaults to TLD_UPDATE_KEY, else ~/.config/tld-revamp/update-key.txt (Linux) or %APPDATA%\\tld-revamp\\update-key.txt
(Windows). Send only the public key (64 hex digits). Keep a copy of the key file somewhere offline; the passphrase separately.

The file: scrypt (n=2^17, r=8, p=1) turns the passphrase and a random salt into two keys; the 32-byte secret is XORed with
HMAC-SHA256(k1, nonce) and the whole is checked with HMAC-SHA256(k2, ...), so a wrong passphrase or a changed file is refused.
"""
import getpass, hashlib, hmac, os, pathlib, sys
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import updatesign

ROOT = pathlib.Path(__file__).resolve().parent.parent
MAGIC = "revamp-update-key 1"
N, R, P = 1 << 17, 8, 1


def default_path():
    env = os.environ.get("TLD_UPDATE_KEY")
    if env: return pathlib.Path(env).expanduser()
    if os.name == "nt": return pathlib.Path(os.environ.get("APPDATA", str(pathlib.Path.home()))) / "tld-revamp" / "update-key.txt"
    return pathlib.Path.home() / ".config" / "tld-revamp" / "update-key.txt"


def _keys(passphrase, salt):
    k = hashlib.scrypt(passphrase.encode("utf-8"), salt=salt, n=N, r=R, p=P, maxmem=256 << 20, dklen=64)
    return k[:32], k[32:]


def _stream(k1, nonce, length):
    out, counter = b"", 0
    while len(out) < length:
        out += hmac.new(k1, nonce + counter.to_bytes(4, "big"), hashlib.sha256).digest(); counter += 1
    return out[:length]


def seal(secret, passphrase):
    salt, nonce = os.urandom(16), os.urandom(16)
    k1, k2 = _keys(passphrase, salt)
    ct = bytes(a ^ b for a, b in zip(secret, _stream(k1, nonce, len(secret))))
    pub = updatesign.public_key(secret)
    body = f"{MAGIC}\nsalt {salt.hex()}\nnonce {nonce.hex()}\nsecret {ct.hex()}\npublic {pub.hex()}\n"
    mac = hmac.new(k2, body.encode(), hashlib.sha256).hexdigest()
    return body + f"mac {mac}\n"


def _fields(text):
    lines = text.splitlines()
    if not lines or lines[0] != MAGIC: raise ValueError("not a RevaMP update key file")
    return dict(l.split(" ", 1) for l in lines[1:] if " " in l)


def public(path):
    return bytes.fromhex(_fields(pathlib.Path(path).read_text())["public"])


def open_key(path, passphrase):
    """The 32-byte secret; ValueError for a wrong passphrase or a changed file."""
    text = pathlib.Path(path).read_text()
    f = _fields(text)
    k1, k2 = _keys(passphrase, bytes.fromhex(f["salt"]))
    body = text[:text.index("mac ")]
    if not hmac.compare_digest(hmac.new(k2, body.encode(), hashlib.sha256).hexdigest(), f["mac"].strip()):
        raise ValueError("wrong passphrase (or the key file was changed)")
    ct = bytes.fromhex(f["secret"])
    secret = bytes(a ^ b for a, b in zip(ct, _stream(k1, bytes.fromhex(f["nonce"]), len(ct))))
    if updatesign.public_key(secret) != bytes.fromhex(f["public"]): raise ValueError("the key file is inconsistent")
    return secret


def ask(prompt):
    return os.environ.get("TLD_UPDATE_KEY_PASSPHRASE") or getpass.getpass(prompt)   # the variable: tests only


def main(argv):
    if not argv or argv[0] in ("-h", "--help"): print(__doc__); return 0
    cmd, path = argv[0], pathlib.Path(argv[1]).expanduser() if len(argv) > 1 else default_path()
    path = path.resolve()
    if cmd == "create":
        if ROOT in path.parents: sys.exit("refused: the key file must be outside the repository")
        if path.exists(): sys.exit(f"{path} exists: not overwriting a key")
        p1 = ask("Passphrase for the new key (12 characters or more): ")
        if len(p1) < 12: sys.exit("refused: the passphrase is shorter than 12 characters")
        if not os.environ.get("TLD_UPDATE_KEY_PASSPHRASE") and getpass.getpass("The same passphrase again: ") != p1: sys.exit("the two passphrases differ")
        text = seal(os.urandom(32), p1)
        path.parent.mkdir(parents=True, exist_ok=True)
        fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
        with os.fdopen(fd, "w") as f: f.write(text)
        print(f"key written to {path}\nKeep a copy of that file offline (a USB stick), and the passphrase apart from it.")
        print("Your PUBLIC key (send this, and only this):\n" + public(path).hex())
        return 0
    if cmd == "public": print(public(path).hex()); return 0
    if cmd == "check":
        try: open_key(path, ask("Passphrase: ")); print("the passphrase opens the key: " + public(path).hex()); return 0
        except ValueError as e: print(e); return 1
    print(__doc__); return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
