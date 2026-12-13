#!/usr/bin/env bash
# Builds the demo inside Microsoft's official SDK image for one .NET version
# and runs it there. The source folder is mounted read-only and copied, so
# nothing is written next to your checkout.
#
#   ./run.sh 11 list --listener prefix
#   ./run.sh 10 list --listener prefix
#   ./run.sh 11 stress --listener prefix --seconds 20
#   ./run.sh 11 check
#
# NUGET_CACHE (optional): a host folder to keep NuGet packages between runs.
set -euo pipefail
export MSYS_NO_PATHCONV=1   # Git Bash on Windows: keep /src and /work as they are

ver="${1:?usage: ./run.sh <10|11> <mode> [options]}"; shift
case "$ver" in 10|11) ;; *) echo "version must be 10 or 11" >&2; exit 2 ;; esac

here="$(cd "$(dirname "$0")" && (pwd -W 2>/dev/null || pwd))"
image="mcr.microsoft.com/dotnet/sdk:${ver}.0"
name="${CONTAINER_PREFIX:-esdemo}-${ver}-$$"

cache_args=()
if [ -n "${NUGET_CACHE:-}" ]; then cache_args=(-v "${NUGET_CACHE}:/root/.nuget/packages"); fi

docker run --rm --name "$name" -v "${here}:/src:ro" "${cache_args[@]}" "$image" \
  sh -c "cp -r /src/src /work \
    && cd /work/EventSourceDemo \
    && (dotnet build -c Release -p:DemoTfm=net${ver}.0 -nologo -v q > /tmp/build.log 2>&1 || (cat /tmp/build.log; exit 1)) \
    && dotnet bin/Release/net${ver}.0/EventSourceDemo.dll $*"
