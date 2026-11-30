#!/usr/bin/env bash
# Fails when a tracked file is written in a language outside the pinned stack (C# on .NET 10).
# Allowed: C#, project and solution files, JSON, Razor views, Markdown, the UI's CSS/JS under
# src/InvoiceCheck/wwwroot/, shell scripts under scripts/, repo config files, test fixtures.
# Decision: docs/adr/0001-pinned-stack-csharp-dotnet10.md
# Prints every offending path; exit 1 on any, exit 0 otherwise.
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"
bad=0
while IFS= read -r path; do
  case "$path" in
    *.cs|*.csproj|*.sln|*.props|*.targets|*.json|*.cshtml|*.razor|*.md) continue ;;
    .gitignore|.editorconfig|.gitattributes) continue ;;
    scripts/*.sh) continue ;;
    src/InvoiceCheck/wwwroot/*.css|src/InvoiceCheck/wwwroot/*.js) continue ;;
    tests/*/Fixtures/*) continue ;;
  esac
  echo "check-language: not allowed: $path" >&2
  bad=1
done < <(git ls-files)
if (( bad )); then exit 1; fi
echo "check-language: ok"
