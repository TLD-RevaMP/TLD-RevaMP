#!/usr/bin/env bash
# Runs every unit project the way CI does (.github/workflows/checks.yml, job "unit"): each with its own build folders,
# PASS/FAIL per project, exit 1 if any failed. Run from anywhere; the projects run from the checkout root.
#   tools/unit/run-all.sh                 every project
#   tools/unit/run-all.sh Name1 Name2     only these (tools/unit/<Name>.csproj)
# Before 2026-11-13 a local run was never green (the exec-bit test failed on Windows, the doc tests on CRLF checkouts),
# so a red result meant nothing; it should be all green on any checkout now, as in CI.
set -u
cd "$(dirname "$0")/../.." || exit 2
# the projects target net10.0: a dotnet whose SDKs include 10 (the system one can be older, ~/.dotnet newer)
if [ -z "${DOTNET:-}" ]; then
  for d in dotnet "$HOME/.dotnet/dotnet"; do
    if "$d" --list-sdks 2>/dev/null | grep -q '^1[0-9]\.'; then DOTNET="$d"; break; fi
  done
  [ -n "${DOTNET:-}" ] || { echo "no .NET SDK 10 found (set DOTNET=/path/to/dotnet)"; exit 2; }
fi
if [ $# -gt 0 ]; then projects=(); for n in "$@"; do projects+=("tools/unit/$n.csproj"); done
else projects=(tools/unit/*.csproj); fi
export DOTNET_ROLL_FORWARD="${DOTNET_ROLL_FORWARD:-Major}"   # a machine with only a newer .NET runs them too
# Several at once, each with its own folders: JOBS=n, by default a third of the processor's threads, 8 at most (one after
# another on a small machine). The lines still come in the projects' order.
jobs="${JOBS:-$(( $(nproc 2>/dev/null || echo 1) / 3 ))}"; [ "$jobs" -gt 8 ] && jobs=8; [ "$jobs" -lt 1 ] && jobs=1
out=$(mktemp -d); trap 'rm -rf "$out"' EXIT
one() {   # one <project> <name>: its output to $out/<name>.log, its result to $out/<name>.rc
  "$DOTNET" run --project "$1" --configuration Release --disable-build-servers \
    --property:BaseIntermediateOutputPath="obj/$2/" --property:OutputPath="bin/$2/" > "$out/$2.log" 2>&1
  echo $? > "$out/$2.rc"
}
if [ "$jobs" -gt 1 ]; then
  ( for project in "${projects[@]}"; do
      while [ "$(jobs -rp | wc -l)" -ge "$jobs" ]; do wait -n; done
      one "$project" "$(basename "$project" .csproj)" &
    done; wait ) &
fi
failed=(); passed=0
for project in "${projects[@]}"; do
  name=$(basename "$project" .csproj)
  if [ "$jobs" -gt 1 ]; then while [ ! -s "$out/$name.rc" ]; do sleep 0.2; done; else one "$project" "$name"; fi
  if [ "$(cat "$out/$name.rc")" = 0 ]; then
    # The lookup check carries the game-update findings even when only known optional probes are missing.
    if [ "$name" = GameLookupsTest ]; then cat "$out/$name.log"; fi
    echo "PASS $name"; passed=$((passed + 1))
  else
    echo "FAIL $name"; grep -E '^FAIL|error' "$out/$name.log" | head -5 | sed 's/^/    /'
    failed+=("$name")
  fi
done
echo "$passed passed, ${#failed[@]} failed${failed[*]:+: ${failed[*]}}"
[ ${#failed[@]} -eq 0 ]
