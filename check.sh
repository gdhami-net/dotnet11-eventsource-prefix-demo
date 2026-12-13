#!/usr/bin/env bash
# Runs the demo's checks on .NET 11 and on .NET 10, each in Microsoft's
# official SDK container. Exit code 0 only if every check passed on both.
#
#   ./check.sh                         10 stress runs of 20 s per listener
#   RUNS=3 STRESS_SECONDS=5 ./check.sh quick pass
set -uo pipefail
export MSYS_NO_PATHCONV=1
here="$(cd "$(dirname "$0")" && pwd)"
RUNS="${RUNS:-10}"
STRESS_SECONDS="${STRESS_SECONDS:-20}"
COST_RUNS="${COST_RUNS:-3}"

status=0
for ver in 11 10; do
  image="mcr.microsoft.com/dotnet/sdk:${ver}.0"
  echo "===== .NET ${ver}: ${image} $(docker image inspect --format '{{index .RepoDigests 0}}' "$image" 2>/dev/null | sed 's/.*@//')"
  "$here/run.sh" "$ver" check --runs "$RUNS" --seconds "$STRESS_SECONDS" --cost-runs "$COST_RUNS" || status=1
done

if [ "$status" -eq 0 ]; then echo "BOTH VERSIONS: ALL CHECKS PASSED"; else echo "SOME CHECKS FAILED"; fi
exit "$status"
