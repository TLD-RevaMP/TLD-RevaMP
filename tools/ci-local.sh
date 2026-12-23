#!/usr/bin/env bash
# Everything GitHub's checks run (.github/workflows/checks.yml), on this machine, before a push: a push that passes this
# doesn't turn dev red. tools/unit/run-all.sh alone is only the "unit" job's first step; the installer library tests,
# the guard mutation tests, the tool tests and the docs job ran only in CI, so dev went red on 2026-12-19 (a lib-count
# test in tools/installs) while every local run said "125 passed".
#   tools/ci-local.sh          every job (the installer job only where shellcheck and pwsh are installed)
# Last line: "ci-local: N steps passed, 0 failed" or the failed steps. Exit 1 if any failed.
set -u
cd "$(dirname "$0")/.." || exit 2
if [ -z "${DOTNET:-}" ]; then
  for d in dotnet "$HOME/.dotnet/dotnet"; do
    if "$d" --list-sdks 2>/dev/null | grep -q '^1[0-9]\.'; then DOTNET="$d"; break; fi
  done
  [ -n "${DOTNET:-}" ] || { echo "no .NET SDK 10 found (set DOTNET=/path/to/dotnet)"; exit 2; }
fi
export DOTNET
# the test programs are built for .NET 10; a machine with only a newer runtime runs them on that (12-21: every one refused
# to start after a system update to .NET 11). GitHub's CI has 10 itself.
"$DOTNET" --list-runtimes 2>/dev/null | grep -q '^Microsoft.NETCore.App 10\.' || export DOTNET_ROLL_FORWARD=Major
PY=${PYTHON:-python3}
tmp=$(mktemp -d); trap 'rm -rf "$tmp"' EXIT
failed=(); passed=0
report() {   # report "name" <exit code> <seconds> <output file>
  if [ "$2" = 0 ]; then echo "PASS $1 ($3 s)"; passed=$((passed + 1))
  else echo "FAIL $1 ($3 s)"   # the failing part first: in a long step it is far above the last lines
    grep -A6 '^FAIL' "$4" | head -40 | sed 's/^/    /'; echo "    ..."
    tail -15 "$4" | sed 's/^/    /'; failed+=("$1"); fi
}
step() {   # step "name" command...
  local name=$1 t0=$SECONDS rc=0; shift
  "$@" > "$tmp/step.out" 2>&1 || rc=$?
  report "$name" "$rc" $((SECONDS - t0)) "$tmp/step.out"
}
# The long steps run beside the others where there are cores for it (each works in its own scratch folder); `beside`
# starts one, `finish` waits for them all and reports them in order. TLD_CI_BESIDE=0: one after another.
together=${TLD_CI_BESIDE:-$([ "$(nproc 2>/dev/null || echo 1)" -ge 12 ] && echo 1 || echo 0)}; names=(); pids=()
beside() {   # beside "name" command...
  if [ "$together" != 1 ]; then step "$@"; return; fi
  local n=${#names[@]}; names+=("$1"); shift
  ( t0=$SECONDS; rc=0; "$@" > "$tmp/beside$n.out" 2>&1 || rc=$?; echo "$rc $((SECONDS - t0))" > "$tmp/beside$n.rc" ) &
  pids+=($!)
}
finish() {
  local n rc secs
  for n in "${!names[@]}"; do
    wait "${pids[$n]}" || true
    rc=1; secs=0; [ -s "$tmp/beside$n.rc" ] && read -r rc secs < "$tmp/beside$n.rc"
    report "${names[$n]}" "$rc" "$secs" "$tmp/beside$n.out"
  done
  names=(); pids=()
}
# job "tools"
step "compile every tool" "$PY" -c "import glob; [compile(open(f, encoding='utf-8').read(), f, 'exec') for f in sorted(glob.glob('tools/*.py'))]"
step "tool helper tests" "$PY" -m unittest tools/test_tools.py
step "cinematic camera tool tests" "$PY" -m unittest tools/test_cinematic.py
step "bug bundle tool tests" "$PY" -m unittest tools/test_bugrepro.py
step "mod catalog and pictures" "$PY" -m unittest tools/test_validate_manifest.py
# job "privacy"
step "privacy scan" "$PY" tools/privacy_scan.py
# job "installer" (needs shellcheck and pwsh, as CI's runner has)
if command -v shellcheck >/dev/null && command -v pwsh >/dev/null; then
  step "installer lint" shellcheck -S warning installer/install.sh tools/pin-installer.sh tools/installer-test.sh
  step "installer test (sh)" tools/installer-test.sh sh
  step "installer test (ps1)" tools/installer-test.sh ps1
else echo "SKIP installer job (no shellcheck/pwsh here; CI runs it)"; fi
# job "unit"
step "every unit project (tools/unit/run-all.sh)" bash tools/unit/run-all.sh
beside "VR guards bite" "$PY" -m unittest tools/test_vr_mutations.py
beside "death-logic guards bite" "$PY" -m unittest tools/test_deathlogic_mutation.py
beside "settings guards bite" "$PY" -m unittest tools/test_settingsfeature_mutations.py
beside "admission broker guards bite" "$PY" -m unittest tools/test_tld_admit_mutations.py
step "tool tests that need no game" "$PY" -m unittest tools/test_replay_repro.py tools/test_trailerhitches.py tools/test_background_launch.py tools/test_second_local.py
step "installer library tests" "$DOTNET" test tools/installs/Installs.Tests/Installs.Tests.csproj --configuration Release --disable-build-servers -p:CopyIsolationFixture=true
# job "docs"
step "loader fixtures build" sh tools/unit/fixtures/loader/build.sh
beside "loader documentation test bites" sh tools/loaderdoc_mutation.sh
step "package audit on a fixture package" sh -c "$PY tools/package_audit.py --build-fixture '$tmp/fixture.zip' && $PY tools/package_audit.py --zip '$tmp/fixture.zip'"
step "package audit fails closed" sh -c "! $PY tools/package_audit.py --zip '$tmp/absent.zip'"
step "repository-only audit" "$PY" tools/package_audit.py --repo-only
finish
if [ ${#failed[@]} -eq 0 ]; then echo "ci-local: $passed steps passed, 0 failed"; exit 0; fi
echo "ci-local: $passed steps passed, ${#failed[@]} failed: ${failed[*]}"; exit 1
