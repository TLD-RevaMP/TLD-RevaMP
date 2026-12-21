# RevaMP release keys

RevaMP's updater installs a release only when its update file carries the signature of a key that is built into RevaMP.
Each maintainer has their own key. The private half stays on their own computer, in one file encrypted with their
passphrase; only the public half goes into RevaMP. Nobody else, GitHub included, can make a release the game accepts.

Three keys go into 0.70.0:

| Key | Who makes it | Where its private half lives |
| --- | --- | --- |
| Normal99's release key | Normal99 | his computer, `~/.config/tld-revamp/update-key.txt` |
| YujiroX2's release key | YujiroX2 | his computer, `%APPDATA%\tld-revamp\update-key.txt` |
| Recovery key | Normal99 | a USB stick kept offline, never on a computer that's online |

The recovery key signs nothing day to day. If a release key is ever lost or stolen, it signs one release that builds in a
new key list.

## Making your key (one command, about a minute)

You need Python 3 and a checkout of the RevaMP repository (any branch with `tools/updatekey.py`).

Linux (Normal99):

```sh
python3 tools/updatekey.py create
```

Windows (YujiroX2), in the repository folder:

```bat
python tools\updatekey.py create
```

It asks for a passphrase twice (12 characters or more; a sentence works well), writes the key file to the place in the
table above, and prints your **public key**: 64 hex digits. Send that line, and only that line, to whoever builds the
release. The public key isn't secret.

Then, right away:

1. Copy the key file to a USB stick or another offline place. Without the file or the passphrase the key is gone.
2. Write the passphrase down somewhere apart from that copy (a password manager is fine).
3. Never put the key file in the repository, a chat, a cloud folder or an email. `updatekey.py` refuses to write it inside
   the repository, and the privacy scan refuses a key file in a commit.

To check later that your passphrase still opens your key: `python3 tools/updatekey.py check`.

The recovery key (Normal99): run `python3 tools/updatekey.py create /media/<usb stick>/revamp-recovery-key.txt`, send its
public key line too, then unplug the stick and keep it offline.

## Building the keys in

Whoever prepares the release puts the three public keys in `src/TLDRevamp/Updater/UpdateManifest.cs`, in
`UpdateKeys.Maintainers`:

```csharp
internal static readonly string[][] Maintainers =
{
    new[] { "Normal99 (release)",  "<Normal99's 64 hex digits>" },
    new[] { "YujiroX2 (release)",  "<YujiroX2's 64 hex digits>" },
    new[] { "Normal99 (recovery, kept offline)", "<recovery key's 64 hex digits>" },
};
```

`tools/unit/UpdaterTest` then checks each one is a valid key and listed once, and `tools/fixrelease.py` stops refusing the
release for lack of keys.

## Signing a release

Once `tools/fixrelease.py` has prepared the release and the bench tests passed, the maintainer who gives the go runs:

```sh
python3 tools/signrelease.py 0.70.0
```

It asks for that maintainer's passphrase, signs the update file and the mod catalog, refuses if their key isn't built into
RevaMP, and prints the publish steps. On Windows it's `python tools\signrelease.py 0.70.0` with the same steps.
