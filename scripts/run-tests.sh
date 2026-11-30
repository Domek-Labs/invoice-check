#!/usr/bin/env bash
# The single entry point for running the tests, locally and in CI.
#
#   scripts/run-tests.sh [--junit <path>]
#
# Runs `dotnet test --nologo` for the solution and always writes a JUnit XML report
# (JunitXml.TestLogger) to <path>, or to a temporary file when --junit is not given.
# After the run it
#   - adds file="tests/<...>.cs" to every <testcase>: the file under tests/ that declares
#     the test class; a class that cannot be located gets no attribute and a warning,
#   - prints three summary lines read from the report: "# tests <n>", "# pass <n>", "# fail <n>".
#     Skipped tests count in "# tests" but in neither "# pass" nor "# fail".
# Exit code: the exit code of `dotnet test`; a report that cannot be written or read is a
# non-zero exit with a message.
# Bash, grep, sed and awk only (pinned stack: docs/adr/0001-pinned-stack-csharp-dotnet10.md).
# Decision: docs/adr/0002-test-entry-point-and-ci.md
set -euo pipefail

usage() { echo "usage: scripts/run-tests.sh [--junit <path>]" >&2; exit 2; }

report=""
while (( $# > 0 )); do
  case "$1" in
    --junit) [[ $# -ge 2 && -n "$2" ]] || usage; report="$2"; shift 2 ;;
    --junit=*) report="${1#--junit=}"; [[ -n "$report" ]] || usage; shift ;;
    -h|--help) usage ;;
    *) echo "run-tests: unknown argument: $1" >&2; usage ;;
  esac
done

if [[ -z "$report" ]]; then
  report="$(mktemp "${TMPDIR:-/tmp}/run-tests.XXXXXX.xml")"
fi
# Resolve against the caller's directory before changing into the repo root.
case "$report" in /*) ;; *) report="$PWD/$report" ;; esac

cd "$(dirname "${BASH_SOURCE[0]}")/.."

rm -f "$report"

set +e
dotnet test --nologo --logger "junit;LogFilePath=$report"
rc=$?
set -e

if [[ ! -r "$report" ]]; then
  echo "run-tests: JUnit report was not written or is not readable: $report" >&2
  (( rc != 0 )) || rc=1
  exit "$rc"
fi
echo "run-tests: JUnit report: $report"

# Map each test class to the .cs file under tests/ that declares it.
map="$(mktemp)"
annotated="$(mktemp)"
trap 'rm -f "$map" "$annotated"' EXIT
while IFS= read -r classname; do
  [[ -n "$classname" ]] || continue
  type="${classname##*.}"   # drop the namespace
  type="${type%%+*}"        # nested class: the outer class declares the file
  type="${type%%\`*}"       # generic arity suffix
  file=""
  if [[ "$type" =~ ^[A-Za-z_][A-Za-z0-9_]*$ ]]; then
    file="$(grep -rlE --include='*.cs' \
      "(^|[^[:alnum:]_])(class|record|struct)[[:space:]]+${type}([^[:alnum:]_]|$)" tests \
      | sort | head -n 1 || true)"
  fi
  if [[ -n "$file" ]]; then
    printf '%s\t%s\n' "$classname" "$file" >> "$map"
  else
    echo "run-tests: warning: no file under tests/ declares the class of testcase classname=\"$classname\"" >&2
  fi
done < <(grep -o '<testcase [^>]*classname="[^"]*"' "$report" | sed 's/.*classname="\([^"]*\)"$/\1/' | sort -u)

if ! awk -F'\t' '
  NR == FNR { file[$1] = $2; next }
  /<testcase / && !/<testcase [^>]* file="/ {
    if (match($0, /classname="[^"]*"/)) {
      cls = substr($0, RSTART + 11, RLENGTH - 12)
      if (cls in file) sub(/<testcase /, "<testcase file=\"" file[cls] "\" ")
    }
  }
  { print }
' "$map" "$report" > "$annotated"; then
  echo "run-tests: could not add file attributes to $report" >&2
  exit 1
fi
cat "$annotated" > "$report"

# Count from the <testcase> elements: a testcase fails with a <failure> or <error> child and
# is skipped with a <skipped> child.
read -r total failed skipped < <(awk '
  function close_case() { total++; if (f) failed++; else if (s) skipped++; open = 0 }
  {
    line = $0
    while (line != "") {
      if (!open) {
        i = index(line, "<testcase ")
        if (!i) break
        line = substr(line, i + 10)
        f = 0; s = 0; open = 1
        j = index(line, ">")
        if (!j) { open = 2; break }   # opening tag continues on the next line
        if (substr(line, j - 1, 1) == "/") { close_case(); line = substr(line, j + 1); continue }
        line = substr(line, j + 1)
      }
      if (open == 2) {
        j = index(line, ">")
        if (!j) break
        if (substr(line, j - 1, 1) == "/") { close_case(); line = substr(line, j + 1); continue }
        open = 1; line = substr(line, j + 1)
      }
      k = index(line, "</testcase>")
      seg = k ? substr(line, 1, k - 1) : line
      if (index(seg, "<failure") || index(seg, "<error")) f = 1
      if (index(seg, "<skipped")) s = 1
      if (!k) break
      close_case(); line = substr(line, k + 11)
    }
  }
  END { printf "%d %d %d\n", total, failed, skipped }
' "$report")

echo "# tests $total"
echo "# pass $(( total - failed - skipped ))"
echo "# fail $failed"
exit "$rc"
