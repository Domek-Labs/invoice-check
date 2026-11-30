#!/usr/bin/env bash
# Builds self-contained single-file executables of the app.
#
#   scripts/publish.sh [<rid>...]
#
# Without arguments it builds linux-x64 and win-x64. osx-arm64 is built only when passed
# explicitly (unsigned, not started on the build machine). Any other argument is rejected before
# anything is built (exit 2).
# Per RID it cleans dist/<rid>/, runs
#   dotnet publish src/InvoiceCheck -c Release -r <rid> -o dist/<rid>
# and prints the produced executable. dist/<rid>/ then holds exactly the executable and
# appsettings.json. It stops with the exit code of dotnet publish at the first failing RID.
# dist/ is git-ignored.
# Bash only (pinned stack: docs/adr/0001-pinned-stack-csharp-dotnet10.md).
# Decision: docs/adr/0017-single-file-packaging.md
set -euo pipefail

usage() { echo "usage: scripts/publish.sh [linux-x64|win-x64|osx-arm64 ...]" >&2; exit 2; }

rids=("$@")
if (( ${#rids[@]} == 0 )); then
  rids=(linux-x64 win-x64)
fi
for rid in "${rids[@]}"; do
  case "$rid" in
    linux-x64|win-x64|osx-arm64) ;;
    -h|--help) usage ;;
    *) echo "publish: unknown runtime identifier: $rid" >&2; usage ;;
  esac
done

cd "$(dirname "${BASH_SOURCE[0]}")/.."

for rid in "${rids[@]}"; do
  out="dist/$rid"
  rm -rf "$out"
  echo "publish: $rid -> $out/"
  dotnet publish src/InvoiceCheck --nologo -c Release -r "$rid" -o "$out"
  exe="$out/InvoiceCheck"
  if [[ "$rid" == win-* ]]; then
    exe="$exe.exe"
  fi
  if [[ ! -f "$exe" ]]; then
    echo "publish: $rid: expected $exe, not found" >&2
    exit 1
  fi
  echo "publish: $rid: $exe"
done
