#!/usr/bin/env bash
# Enforces the one-stylesheet rule: src/InvoiceCheck/wwwroot/css/app.css defines all styling.
#
#   scripts/check-styles.sh [<root>]
#
# Walks the files on disk under <root>/src/ (default <root>: the repository root), skipping
# bin/ and obj/, and fails on:
#   rule 1: a style= attribute or a <style tag in *.cshtml, *.razor, *.html
#   rule 2: any *.css file other than src/InvoiceCheck/wwwroot/css/app.css
#   rule 3: Layout = null in any *.cshtml other than _Layout.cshtml
#   rule 4: a <link with rel="stylesheet" whose href is not exactly /css/app.css or ~/css/app.css
#   rule 5: @import in app.css
#   rule 6: in app.css, outside the token blocks (lines between "/* tokens:start */" and
#           "/* tokens:end */"), a literal in a property value:
#             colours: #rgb, #rgba, #rrggbb, #rrggbbaa; rgb( rgba( hsl( hsla( hwb( lab( lch(
#                      oklab( oklch(; the named colours white black red green blue gray grey
#                      orange yellow purple pink brown (whole words)
#             lengths: <number>px, <number>rem, <number>em, <number>pt
#           Allowed: var(--...), transparent, currentColor, inherit, none, %, vh, vw, fr, ch,
#           unitless numbers (0, line-height). Comments are stripped first. Only property values
#           (the text after ":" in a declaration) are inspected, so selectors (#id, :hover) and
#           @media conditions are never matched.
# Not checked: styling set from JavaScript, from C# or by SVG presentation attributes.
# Prints "<file>:<line>: rule <n>: <what>" per hit (paths relative to <root>).
# Exit: 1 on any hit, 0 on none, 2 when <root>/src/InvoiceCheck/wwwroot/css/app.css is missing
# or the arguments are wrong (the check did not run).
# Bash, grep, find, sed and awk only (pinned stack: docs/adr/0001-pinned-stack-csharp-dotnet10.md).
# Decision: docs/adr/0010-local-hosting-and-single-stylesheet.md
set -euo pipefail

if (( $# > 1 )); then
  echo "usage: scripts/check-styles.sh [<root>]" >&2
  exit 2
fi
root="${1:-$(dirname "${BASH_SOURCE[0]}")/..}"
if [[ ! -d "$root" ]]; then
  echo "check-styles: root is not a directory: $root" >&2
  exit 2
fi
cd "$root"

css_rel="src/InvoiceCheck/wwwroot/css/app.css"
if [[ ! -f "$css_rel" ]]; then
  echo "check-styles: $css_rel not found under $root — check NOT run" >&2
  exit 2
fi

hits=0
report() { # <file> <line> <message>
  echo "$1:$2: $3"
  hits=$((hits + 1))
}

# Every file under src/ on disk, tracked or not, without build output.
files() {
  find src \( -type d \( -name bin -o -name obj \) -prune \) -o -type f -print | sed 's|^\./||' | LC_ALL=C sort
}

markup=()
cshtml=()
while IFS= read -r path; do
  case "$path" in
    *.cshtml) markup+=("$path"); cshtml+=("$path") ;;
    *.razor|*.html|*.htm) markup+=("$path") ;;
  esac
  # rule 2: a second stylesheet
  case "$path" in
    "$css_rel") ;;
    *.[cC][sS][sS]) report "$path" 1 "rule 2: stylesheet other than $css_rel" ;;
  esac
done < <(files)

for path in "${markup[@]+"${markup[@]}"}"; do
  # rule 1: inline style attribute or style block
  while IFS=: read -r line _; do
    report "$path" "$line" "rule 1: style attribute or <style> tag"
  done < <(grep -niE '<style([[:space:]>/]|$)|(^|[[:space:]"'"'"'])style[[:space:]]*=' "$path" || true)

  # rule 4: a stylesheet link to anything but the one stylesheet
  while IFS=: read -r line text; do
    href="$(printf '%s' "$text" | sed -nE 's/.*[[:space:]]href[[:space:]]*=[[:space:]]*["'"'"']?([^"'"'"'[:space:]>]*).*/\1/Ip')"
    if [[ "$href" != "/css/app.css" && "$href" != "~/css/app.css" ]]; then
      report "$path" "$line" "rule 4: stylesheet link to '${href}' (only /css/app.css is allowed)"
    fi
  done < <(grep -niE '<link[^>]*rel[[:space:]]*=[[:space:]]*["'"'"']?stylesheet' "$path" || true)
done

for path in "${cshtml[@]+"${cshtml[@]}"}"; do
  # rule 3: a page that bypasses the shared layout bypasses the stylesheet
  [[ "$(basename "$path")" == "_Layout.cshtml" ]] && continue
  while IFS=: read -r line _; do
    report "$path" "$line" "rule 3: Layout = null bypasses the shared layout"
  done < <(grep -nE 'Layout[[:space:]]*=[[:space:]]*null' "$path" || true)
done

# app.css without comments; line numbers are kept. Comment text, markers included, becomes
# spaces. With "tokens" set, the content of the token blocks is blanked as well, except for
# the braces and semicolons that keep the structure.
strip_css() { # <file> <tokens: keep|blank>
  awk -v mode="$2" '
    {
      line = $0
      if (line ~ /\/\*[[:space:]]*tokens:start[[:space:]]*\*\//) { intok = 1; print ""; next }
      if (line ~ /\/\*[[:space:]]*tokens:end[[:space:]]*\*\//)   { intok = 0; print ""; next }
      out = ""
      while (line != "") {
        if (incomment) {
          i = index(line, "*/")
          if (!i) { line = ""; break }
          line = substr(line, i + 2); incomment = 0; out = out " "
        } else {
          i = index(line, "/*")
          if (!i) { out = out line; line = ""; break }
          out = out substr(line, 1, i - 1) " "; line = substr(line, i + 2); incomment = 1
        }
      }
      if (intok && mode == "blank") gsub(/[^{};]/, " ", out)
      print out
    }
  ' "$1"
}

# rule 5: @import
while IFS=: read -r line _; do
  report "$css_rel" "$line" "rule 5: @import in app.css"
done < <(strip_css "$css_rel" keep | grep -niE '@import' || true)

# rule 6: one output line per input line, holding only the property values found on it.
# A segment of text that ends in "{" is a selector or an at-rule prelude and is dropped; a
# segment that ends in ";" or "}" is a declaration, and its text after the first ":" is the value.
values="$(strip_css "$css_rel" blank | awk '
  function flush(   j, seen) {
    seen = 0
    for (j = 1; j <= n; j++) {
      if (seen) val[ln[j]] = val[ln[j]] ch[j]
      else if (ch[j] == ":") seen = 1
    }
    n = 0
  }
  {
    for (k = 1; k <= length($0); k++) {
      c = substr($0, k, 1)
      if (c == "{") { n = 0 }
      else if (c == ";" || c == "}") { flush() }
      else { n++; ch[n] = c; ln[n] = NR }
    }
    n++; ch[n] = " "; ln[n] = NR
    total = NR
  }
  END { flush(); for (r = 1; r <= total; r++) print " " val[r] " " }
')"

colour='#[0-9a-f]{3,8}([^0-9a-z_-]|$)|(^|[^0-9a-z_-])(rgba?|hsla?|hwb|lab|lch|oklab|oklch)[[:space:]]*\(|(^|[^0-9a-z_-])(white|black|red|green|blue|gray|grey|orange|yellow|purple|pink|brown)([^0-9a-z_-]|$)'
length_='(^|[^0-9a-z_.-]|[^0-9a-z_-]-)[0-9]*\.?[0-9]+(px|rem|em|pt)([^0-9a-z_-]|$)'
while IFS=: read -r line _; do
  report "$css_rel" "$line" "rule 6: colour literal outside the token blocks (use var(--...))"
done < <(printf '%s\n' "$values" | grep -niE "$colour" || true)
while IFS=: read -r line _; do
  report "$css_rel" "$line" "rule 6: length literal outside the token blocks (use var(--...))"
done < <(printf '%s\n' "$values" | grep -niE "$length_" || true)

if (( hits > 0 )); then
  echo "check-styles: $hits violation(s)" >&2
  exit 1
fi
echo "check-styles: ok"
