#!/usr/bin/env bash
# Fails when a term from a local deny-list appears in the tracked files or in the commit history.
# The deny-list lives outside the repository: $NAME_DENYLIST, default ~/.config/invoice-check/denylist.
# Without a deny-list the check reports that it did not run and exits 3 — never a silent pass.
set -euo pipefail
list="${NAME_DENYLIST:-$HOME/.config/invoice-check/denylist}"
if [[ ! -r "$list" ]]; then
  echo "check-names: deny-list not found at $list — check NOT run" >&2
  exit 3
fi
cd "$(git rev-parse --show-toplevel)"
hits=0
while IFS= read -r term; do
  [[ -z "$term" || "$term" == \#* ]] && continue
  pattern="(^|[^[:alnum:]])$(printf '%s' "$term" | sed 's/[.[\*^$()+?{|]/\\&/g')([^[:alnum:]]|$)"
  if git grep -I -i -n -E -e "$pattern" -- . ':!scripts/check-names.sh' >/dev/null 2>&1; then
    echo "check-names: forbidden term found in tracked files (term #$((++hits)))" >&2
    git grep -I -i -n -E -e "$pattern" -- . ':!scripts/check-names.sh' | cut -d: -f1,2 >&2
  fi
  if git rev-parse --verify -q HEAD >/dev/null && \
     git log --all --format='%H %an %ae %s%n%b' | grep -i -q -E -e "$pattern"; then
    echo "check-names: forbidden term found in commit history (term #$((++hits)))" >&2
  fi
done < "$list"
if (( hits > 0 )); then exit 1; fi
echo "check-names: ok"
