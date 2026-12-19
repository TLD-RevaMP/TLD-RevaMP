"""TLD_SECOND_LOCAL: the second machine is a second game copy on this machine, reached without ssh."""
import importlib
import os
import pathlib
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import tldenv

SETTINGS = {"TLD_REMOTE_DIR": "$HOME/sessions/b/game", "TLD_REMOTE_TEST_COMPAT": "$HOME/sessions/b/prefix",
            "TLD_REMOTE_BRIDGE_PORT": "27201", "TLD_REMOTE_DESKTOP": "none", "TLD_REMOTE_STEAM_NS": "/run/user/1/steam2",
            "TLD_REMOTE_STEAM_NS_BY_SLR": "1", "TLD_REMOTE_PROTON": "$HOME/proton", "TLD_REMOTE_SLR": "$HOME/slr"}


def fresh(**env):
    """tldenv as a new process with exactly these settings would read it."""
    keep = {k: v for k, v in os.environ.items() if not k.startswith("TLD_")}
    with patch.dict(os.environ, dict(keep, HOME="/fakehome", **env), clear=True):
        module = importlib.reload(tldenv)
        yield_ = (module, module.second_env("a@b"), module.second_copy(), module.is_ssh("a@b"))
    return yield_


class SecondLocalTests(unittest.TestCase):
    def tearDown(self):
        importlib.reload(tldenv)

    def test_local_second_runs_here_with_the_copys_settings_and_no_remote(self):
        module, env, copy, ssh = fresh(TLD_SECOND_LOCAL="1", TLD_REMOTE="x@y", TLD_BRIDGE_PORT="27301", **SETTINGS)
        self.assertTrue(module.SECOND_LOCAL)
        self.assertEqual(module.SECOND, "local")
        self.assertEqual(module.SECOND_IP, "127.0.0.1")
        self.assertFalse(ssh)
        self.assertNotIn("TLD_REMOTE", env)
        self.assertNotIn("TLD_REMOTE_BRIDGE_PORT", env)
        self.assertEqual((env["TLD_DIR"], env["TLD_TEST_COMPAT"]), ("/fakehome/sessions/b/game", "/fakehome/sessions/b/prefix"))
        self.assertEqual((env["TLD_BRIDGE_PORT"], env["TLD_DESKTOP"]), ("27201", "none"))
        self.assertEqual((env["TLD_STEAM_NS"], env["TLD_STEAM_NS_BY_SLR"]), ("/run/user/1/steam2", "1"))
        self.assertEqual((env["TLD_PROTON"], env["TLD_SLR"]), ("/fakehome/proton", "/fakehome/slr"))
        self.assertEqual(copy["TLD_BRIDGE_PORT"], "27201")

    def test_without_it_the_second_machine_is_reached_over_ssh(self):
        module, env, copy, ssh = fresh(TLD_SECOND="me@other", TLD_BRIDGE_PORT="27301", **SETTINGS)
        self.assertFalse(module.SECOND_LOCAL)
        self.assertEqual(module.SECOND, "me@other")
        self.assertTrue(ssh)
        self.assertEqual(env["TLD_REMOTE"], "a@b")
        self.assertEqual(env["TLD_BRIDGE_PORT"], "27301")          # the host's own settings are untouched
        self.assertNotIn("TLD_STEAM_NS", env)

    def test_the_hosts_own_settings_are_not_the_copys(self):
        module, env, _, _ = fresh(TLD_SECOND_LOCAL="1", TLD_DIR="/host/game", TLD_BRIDGE_PORT="27301", **SETTINGS)
        self.assertEqual(env["TLD_DIR"], "/fakehome/sessions/b/game")
        self.assertEqual(module.GAME_DIR, pathlib.Path("/host/game"))


if __name__ == "__main__":
    unittest.main()
