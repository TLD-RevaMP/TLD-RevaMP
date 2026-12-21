import json
from pathlib import Path
import sys
import tempfile
import unittest
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parent))
import privacy_scan as ps


class SystemdUnitNameTests(unittest.TestCase):
    """A systemd unit name is not an email address, but a real address at a unit suffix still is."""

    def caught(self, text):
        return any(rx.search(text) for _, rx in ps.CHECKS) and not ps.is_systemd_unit(text)

    def test_systemd_unit_names_are_not_email_addresses(self):
        for unit in ("user@1000.service", "wayland-wm@hyprland.desktop.service",
                     "gamemode@user.service", "dbus@user.service"):
            with self.subTest(unit=unit):
                self.assertFalse(self.caught(unit))

    def test_a_release_key_file_is_caught(self):
        # the header of tools/updatekey.py's key file, built from pieces so this file isn't a finding itself
        self.assertTrue(self.caught("revamp-update-" + "key 1"))
        self.assertFalse(self.caught('MAGIC = "revamp-update-' + 'key 1"'))

    def test_real_addresses_are_still_caught(self):
        # The placeholders are built from pieces: a literal address in this file would itself be a finding
        # (the privacy scan walks every tracked file, this one included).
        for local, domain in (("someone", "example.com"), ("alice", "example.service"),
                              ("app", "my-service.service"), ("team", "sub.example.org"),
                              ("first.last", "example.org"), ("mail", "corp.net")):
            with self.subTest(address=local + "@" + domain):
                self.assertTrue(self.caught(local + "@" + domain))


class BarePngTests(unittest.TestCase):
    """An allowed image passes only as a PNG with image data alone: a text chunk could carry a name or a path."""

    @staticmethod
    def chunk(kind, data=b""):
        return len(data).to_bytes(4, "big") + kind + data + b"\0\0\0\0"

    def check(self, data):
        with tempfile.TemporaryDirectory() as d:
            p = Path(d) / "a.png"; p.write_bytes(data)
            return ps.bare_png(p)

    def test_image_data_only_passes(self):
        sig = b"\x89PNG\r\n\x1a\n"
        self.assertTrue(self.check(sig + self.chunk(b"IHDR", b"x" * 13) + self.chunk(b"IDAT", b"y") + self.chunk(b"IEND")))
        self.assertFalse(self.check(sig + self.chunk(b"IHDR", b"x" * 13) + self.chunk(b"tEXt", b"Author\0someone")
                                    + self.chunk(b"IDAT", b"y") + self.chunk(b"IEND")))
        self.assertFalse(self.check(b"GIF89a" + b"\0" * 20))

    def test_catalog_pictures_pass_only_bare_and_only_in_their_folder(self):
        jpeg = b"\xff\xd8\xff\xdb\x00\x04\x00\x00\xff\xc0\x00\x0b\x08\x00\x10\x00\x10\x01\x01\x11\x00\xff\xda\x00\x02\x00\xff\xd9"
        exif = b"\xff\xd8\xff\xe1\x00\x08Exif\x00\x00" + jpeg[2:]
        for name, data, ok in (("a", jpeg, True), ("b", exif, False), ("c", b"junk", False)):
            with self.subTest(name=name), tempfile.TemporaryDirectory() as d:
                p = Path(d) / "1.jpg"; p.write_bytes(data)
                self.assertEqual(ps.bare_jpeg(p), ok)
        for rel, ok in (("packaging/mod-images/tldrevamp.headunit/1.jpg", True), ("packaging/mod-images/tldrevamp.headunit/icon.png", True),
                        ("packaging/mod-images/tldrevamp.headunit/7.jpg", False), ("packaging/mod-images/x/../../evil.jpg", False),
                        ("packaging/other/1.jpg", False), ("packaging/mod-images/a/b/1.jpg", False)):
            self.assertEqual(bool(ps.MOD_PICTURE.match(rel)), ok, rel)

    def test_the_tracked_atlas_is_bare(self):
        for rel in ps.IMAGES:
            with self.subTest(rel=rel):
                self.assertTrue(ps.bare_png(ps.ROOT / rel))


class TestStubMarkerTests(unittest.TestCase):
    """A marked, hand-written stub under tools/unit is exempt from the decompiled-code check; nothing else is."""
    # Built from pieces, so this file itself holds no line the decompiled-code check would match.
    CLASS = "public " + "class " + "main" + "script { public static int s; }"

    def kinds(self, rel, text):
        return [what for _, _, what, _ in ps.scan_text(rel, text)]

    def test_unmarked_stub_under_tools_unit_still_fails(self):
        self.assertIn("decompiled game code", self.kinds("tools/unit/SomeStubs.cs", self.CLASS + "\n"))

    def test_marked_stub_under_tools_unit_passes(self):
        self.assertEqual([], self.kinds("tools/unit/SomeStubs.cs", self.CLASS + "   " + ps.STUB_MARKER + "\n"))

    def test_marked_stub_after_a_blank_line_passes(self):
        # the pattern's leading whitespace can start the match on the blank line above the class
        self.assertEqual([], self.kinds("tools/unit/SomeStubs.cs", "\n\n" + self.CLASS + " " + ps.STUB_MARKER + "\n"))

    def test_marker_outside_tools_unit_exempts_nothing(self):
        for rel in ("src/TLDRevamp/Fake.cs", "tools/Fake.cs", "src/tools/unit/Fake.cs"):
            with self.subTest(rel=rel):
                self.assertIn("decompiled game code", self.kinds(rel, self.CLASS + " " + ps.STUB_MARKER + "\n"))

    def test_marker_on_another_line_exempts_nothing(self):
        text = ps.STUB_MARKER + "\n" + self.CLASS + "\n"
        self.assertIn("decompiled game code", self.kinds("tools/unit/SomeStubs.cs", text))

    def test_marker_does_not_exempt_other_checks(self):
        address = "/ho" + "me/someone/x " + ps.STUB_MARKER
        self.assertIn("a home folder path", self.kinds("tools/unit/SomeStubs.cs", address + "\n"))


class DecompilerOutputTests(unittest.TestCase):
    """A decompiler's own markers fail the scan anywhere, stub marker or not."""
    # Built from pieces, so this file itself holds no line the check would match.
    MARKERS = ("// Decompiled" + " with ICSharpCode.Decompiler", "#region" + " Assembly Assembly-CSharp",
               "// Token" + ": 0x06000123", "// RVA" + ": 0x2050", "<>c__Display" + "Class12_0")

    def test_each_marker_is_caught(self):
        for text in self.MARKERS:
            for rel in ("src/TLDRevamp/Fake.cs", "tools/unit/SomeStubs.cs"):
                with self.subTest(text=text, rel=rel):
                    found = [what for _, _, what, _ in ps.scan_text(rel, text + " " + ps.STUB_MARKER + "\n")]
                    self.assertIn("decompiler output", found)

    def test_ordinary_code_passes(self):
        text = "// Token budget: 0 bytes\nprivate static readonly int Token = 0x10;\n#region Helpers\n"
        self.assertEqual([], ps.scan_text("src/TLDRevamp/Fake.cs", text))


class CaptureScanTests(unittest.TestCase):
    def scan(self, text, name="stats.json", forbidden=()):
        with tempfile.TemporaryDirectory() as directory:
            file = Path(directory) / name
            file.write_text(text, encoding="utf-8")
            return ps.scan_capture([directory], forbidden)[1]

    def test_clean_game_state_and_utc_date(self):
        self.assertEqual(self.scan(json.dumps({"start": "2026-10-19", "st": 12.5, "pos": [1, 2, 3],
                                              "name": "player-2", "gpu": "GPU Model", "category": "rabbit/animal"})), [])

    def test_private_strings_and_numeric_id_fields(self):
        values = ["203.0.113.9:27070", "[2001:db8::9]:27070", "C:" + "\\Users\\fixture-user\\game.log",
                  "/" + "home/fixture-user/game.log", "~/music.ogg", "%USERPROFILE%/music.ogg",
                  "fake" + "@example.invalid", "https://example.invalid/?private=yes", "2026-10-19T18:32:45+02:00"]
        for value in values:
            with self.subTest(value=value): self.assertTrue(self.scan(json.dumps({"note": value})))
        for key in ("steamId", "accountId", "lobbyId", "port"):
            with self.subTest(key=key): self.assertTrue(self.scan(json.dumps({key: 1234567})))

    def test_decodes_json_escapes_and_scans_names(self):
        self.assertTrue(self.scan('{"note":"\\u0059lva Testperson"}', forbidden=["Ylva Testperson"]))
        self.assertTrue(self.scan("{}", name="Ylva Testperson.json", forbidden=["Ylva Testperson"]))
        self.assertTrue(self.scan("not-json"))

    def test_expands_zip_and_checks_metadata_and_attachments(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "report.zip"
            for private in (False, True):
                with zipfile.ZipFile(path, "w") as archive:
                    info = zipfile.ZipInfo("screenshot.png" if private else "stats.json")
                    archive.writestr(info, "{}")
                found = ps.scan_capture([path])[1]
                self.assertEqual(bool(found), private)
            with zipfile.ZipFile(path, "w") as archive: archive.writestr("stats.json", "{}")
            self.assertTrue(ps.scan_capture([path])[1])


class LocalDenyTests(unittest.TestCase):
    """Names that must not be published, from a deny file outside git: one regex per line, case-insensitive."""

    def deny_file(self, text):
        d = tempfile.mkdtemp()
        p = Path(d) / "deny"
        p.write_text(text, encoding="utf-8")
        return p

    def test_patterns_comments_and_case(self):
        p = self.deny_file("# machines\n\nbox-one\nsecond-box\\b\n")
        found = ps.scan_text("tools/x.py", "ok\nssh tester@BOX-ONE\nsecond-boxes are fine\n", deny=ps.local_deny(p))
        self.assertEqual([(line, what, hit) for _, line, what, hit in found], [(2, ps.DENIED, "BOX-ONE")])

    def test_no_file_means_no_patterns(self):
        self.assertEqual(ps.local_deny(Path(tempfile.mkdtemp()) / "missing"), [])

    def test_bad_pattern_is_skipped_without_printing_it(self):
        import contextlib, io
        p = self.deny_file("box-one(\nsecond-box\n")
        err = io.StringIO()
        with contextlib.redirect_stderr(err):
            patterns = ps.local_deny(p)
        self.assertEqual(len(patterns), 1)
        self.assertIn("line 1", err.getvalue())
        self.assertNotIn("box-one", err.getvalue())

    def test_which_file_is_read(self):
        import os
        saved = {k: os.environ.get(k) for k in ("TLD_PRIVACY_DENY", "TLD_PUBLISH_DENY")}
        try:
            os.environ["TLD_PUBLISH_DENY"] = "/publish-list"
            os.environ.pop("TLD_PRIVACY_DENY", None)
            self.assertEqual(ps.local_deny_path(), Path("/publish-list"))
            os.environ["TLD_PRIVACY_DENY"] = "/privacy-list"
            self.assertEqual(ps.local_deny_path(), Path("/privacy-list"))
        finally:
            for k, v in saved.items():
                if v is None: os.environ.pop(k, None)
                else: os.environ[k] = v

    def test_scan_uses_the_given_patterns(self):
        d = Path(tempfile.mkdtemp())
        root = ps.ROOT
        try:
            ps.ROOT = d
            (d / "a.md").write_text("built on box-one\n", encoding="utf-8")
            self.assertEqual([f[2] for f in ps.scan(["a.md"], deny=ps.local_deny(self.deny_file("box-one\n")))], [ps.DENIED])
            self.assertEqual(ps.scan(["a.md"], deny=[]), [])
        finally:
            ps.ROOT = root


if __name__ == "__main__": unittest.main()
