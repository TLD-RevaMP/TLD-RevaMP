#!/usr/bin/env python3
"""An updater test key never reaches a release (docs/plans/AUTO-UPDATE-PLAN.md): src/Directory.Build.targets compiles one
in only when it is given on the command line (-p:UpdaterTestKey) of a build that isn't the player edition. MSBuild turns
environment variables into properties, so a key left in a shell must not reach any build, the preloader's included.
Builds the plugin and the preloader, so it needs lib/ (tools/libs.sh) and is skipped without it (CI).
  python3 -m unittest tools/test_updater_testkey.py
"""
import os, pathlib, subprocess, tempfile, unittest

ROOT = pathlib.Path(__file__).resolve().parent.parent
KEY = "ab" * 32
PLUGIN, PRELOADER = "src/TLDRevamp/TLDRevamp.csproj", "src/TLDRevamp.Preloader/TLDRevamp.Preloader.csproj"


def build(proj, extra=(), env_key=None):
    """the built DLL's bytes; env_key: UpdaterTestKey set in the environment"""
    env = {k: v for k, v in os.environ.items() if k.lower() != "updatertestkey"}
    if env_key: env["UpdaterTestKey"] = env_key
    with tempfile.TemporaryDirectory() as out:
        r = subprocess.run(["dotnet", "build", str(ROOT / proj), "-c", "Release", "-nologo", "-v", "q", "-o", out] + list(extra),
                           env=env, capture_output=True, text=True)
        if r.returncode != 0: raise AssertionError("build failed:\n" + r.stdout[-3000:])
        name = "TLDRevamp.dll" if proj == PLUGIN else "TLDRevamp.Preloader.dll"
        return (pathlib.Path(out) / name).read_bytes()


def trusts_key(dll):
    # the metadata attribute holds the key's name in UTF-8; the code's own literal is UTF-16
    return b"UpdaterTestKey" in dll


@unittest.skipUnless((ROOT / "lib/Assembly-CSharp.dll").exists(), "needs lib/ (tools/libs.sh)")
class TestKeyNeverInARelease(unittest.TestCase):
    def test_from_the_environment_never(self):
        self.assertFalse(trusts_key(build(PLUGIN, env_key=KEY)), "plugin took the key from the environment")
        self.assertFalse(trusts_key(build(PLUGIN, ["-p:RevampEdition=player"], env_key=KEY)), "player plugin took the key from the environment")
        self.assertFalse(trusts_key(build(PRELOADER, env_key=KEY)), "preloader took the key from the environment")

    def test_player_edition_never(self):
        self.assertFalse(trusts_key(build(PLUGIN, [f"-p:UpdaterTestKey={KEY}", "-p:RevampEdition=player"])))

    def test_command_line_test_build(self):
        # the control: a test build given the key on the command line does trust it
        self.assertTrue(trusts_key(build(PLUGIN, [f"-p:UpdaterTestKey={KEY}"])))
        self.assertTrue(trusts_key(build(PRELOADER, [f"-p:UpdaterTestKey={KEY}"])))


if __name__ == "__main__":
    unittest.main()
