#!/usr/bin/env python3
"""Is the release on main? Releases are tagged on dev; after tagging, dev is merged into main and pushed
(docs/CONTRIBUTING.md, "Making a release"), so main, the branch GitHub shows first, carries every release and the
people who wrote it (its contributors list and commit count only count main). This checks that a release tag is
reachable from origin/main, and says how to fix it when it isn't.

  tools/releasemain.py              the newest release tag (vX.Y.Z; dev and preview builds left out), after a fetch
  tools/releasemain.py v0.69.4      that tag
  --no-fetch                        use the tags and origin/main as they are here
  --main REF                        another branch to check against (default origin/main)
Exit 0: the tag is on main. Exit 1: it isn't. Exit 2: no such tag, or git failed."""
import argparse, pathlib, re, subprocess, sys

ROOT = pathlib.Path(__file__).resolve().parent.parent


def git(repo, *args):
    return subprocess.run(["git", "-C", str(repo)] + list(args), capture_output=True, text=True)


def newest_release(repo):
    """The highest vX.Y.Z tag; -dev and -preview tags are builds for testers, not releases."""
    for tag in git(repo, "tag", "--list", "v[0-9]*", "--sort=-v:refname").stdout.split():
        if re.fullmatch(r"v\d+\.\d+\.\d+", tag):
            return tag
    return None


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("tag", nargs="?", help="the release tag (default: the newest vX.Y.Z)")
    ap.add_argument("--main", default="origin/main", help="the branch the release must be on (default origin/main)")
    ap.add_argument("--no-fetch", action="store_true", help="don't fetch the remote's tags and branch first")
    ap.add_argument("--repo", default=str(ROOT), help=argparse.SUPPRESS)
    a = ap.parse_args(argv)
    if not a.no_fetch and "/" in a.main:
        remote, branch = a.main.split("/", 1)
        r = git(a.repo, "fetch", "--quiet", "--tags", remote, branch)
        if r.returncode != 0:
            print("releasemain: fetching " + a.main + " failed: " + r.stderr.strip(), file=sys.stderr)
            return 2
    tag = a.tag or newest_release(a.repo)
    if not tag or git(a.repo, "rev-parse", "--verify", "--quiet", tag + "^{commit}").returncode != 0:
        print("releasemain: no release tag " + (tag or "(none found)"), file=sys.stderr)
        return 2
    r = git(a.repo, "merge-base", "--is-ancestor", tag, a.main)
    if r.returncode == 0:
        print(f"ok: {tag} is on {a.main}")
        return 0
    if r.returncode == 1:
        branch = a.main.split("/", 1)[-1]
        print(f"NOT ON MAIN: {tag} is not reachable from {a.main}. Merge dev into {branch} with a merge commit (no squash or "
              f"rebase, so every author is kept) and push it:\n  git fetch origin && git switch {branch} && "
              f"git merge --no-ff origin/dev && git push origin {branch}")
        return 1
    print("releasemain: " + r.stderr.strip(), file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main())
