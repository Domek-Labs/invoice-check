# ADR 0007: The model proposes, code decides — every value needs a quote

Status: accepted · Date: 2026-11-30 · Issue: #6

See also: ADR 0014 (`docs/adr/0014-quote-scope.md`) narrows what counts as a supporting quote — length, line span, no occurrence shared between fields of the same kind, line items on their own line. Its amendment of 2026-12-01 (#41) replaces check 3 for `Supplier.Address` and `Recipient.Address`: the quote must contain only the first part of the address, and the further parts must occur near it ([address parts](0014-quote-scope.md#amendment-of-2026-12-01-address-parts-41)).

Amended: 2026-12-01 (#42) — the walk lists `TaxExemptionNote` right after `Currency`. See "Amendment of 2026-12-01: tax exemption note in the walk" below.

Amended: 2026-12-01 (#43) — the walk lists `LineItems[i].Unit` right after `LineItems[i].Quantity`; see ADR 0003, amendment of 2026-12-01 (unit).

Amended: 2026-12-01 (#53) — space-separated parts of a number are joined at most six at a time, and a number, money or date value with a quote longer than the length limit is rejected as too long before it is matched; see ADR 0014, "Amendment of 2026-12-01: length before match (#53)" ([length before match](0014-quote-scope.md#amendment-of-2026-12-01-length-before-match-53)).

See also: ADR 0019 (`docs/adr/0019-typed-field-path.md`) — the path notation defined here (`Supplier.Name`, `LineItems[i].NetAmount`, `TaxBreakdown[i].Rate`, 1-based) is built and read only through the typed `FieldPath`; the string form stays the public contract.

Amended: 2026-12-01 (#54) — the currency name table moved from `SourceQuoteRule` (`IsoOfCurrencyName`) to `CurrencyNames` (`CurrencyNames.IsoOf`); the names and the matching are unchanged. See ADR 0019 (`docs/adr/0019-typed-field-path.md`).

## Context

A language model can return a plausible value that is not in the invoice at all. The arithmetic, identifier and mandatory-fields rules (ADR 0004–0006) cannot catch that: an invented gross total that happens to add up, or an invented IBAN with a correct checksum, passes them. What the model cannot fake as easily is a verbatim passage of the document. Requiring a quote for every value and checking both that the quote occurs in the text and that the value follows from the quote turns invention into a detectable failure.

The UI and the export show a verdict per value, so a rule that concerns several fields has to name all of them, not only the first one in `Field` (ADR 0003).

## Decision

### Leading decision

**The model proposes, code decides.** Every value the model extracts carries a quote (`Extracted<T>.SourceQuote`). Nothing is shown as valid unless deterministic code has found the quote in the source text and derived the value from it. The rule `source-quote` (`SourceQuoteRule`, id `RuleIds.SourceQuote`) does this; it uses the `sourceText` parameter of `IValidationRule.Check`.

### Which values, in which order

Every `Extracted<T>` whose value is present, in this fixed order: `Number`, `IssueDate`, `Supplier.*` and `Recipient.*` (`Name`, `Address`, `VatId`, `Iban`), `Currency`, `TaxExemptionNote` (amendment of 2026-12-01, tax exemption note, below), `LineItems[i].*` (`Description`, `Quantity`, `Unit` (ADR 0003, amendment of 2026-12-01, unit), `UnitPrice`, `NetAmount`, `TaxRate`), `TaxBreakdown[i].*` (`Rate`, `Net`, `Tax`), `NetTotal`, `TaxTotal`, `GrossTotal`. Indices are 1-based. The notation is the string form of `FieldPath` (ADR 0019).

- A value of `null` is missing and skipped, even if it carries a quote.
- **An empty text value counts as missing, the same as `null`.** It is skipped, so no quote check applies to it and it is not a `Fail` of this rule. Without this an empty value would be trivially contained in every quote. A whitespace-only text value is treated the same way, for the same reason and in line with the mandatory-fields rule (ADR 0006), which counts empty and whitespace-only text as missing; whether a missing value is allowed is that rule's concern.

### Check order per value

1. The quote is `null`, empty, or empty after normalisation → `quote missing`. A whitespace-only quote never counts as found: the empty string is contained in every text.
2. The normalised quote does not occur in the normalised source text (ordinal, case-sensitive) → `quote not found in document`. The value is not checked.
3. The value cannot be derived from the quote → `value does not match its quote`.

An empty source text is not special: every quote is then not found.

### Normalisation (`TextNormalizer`, public static, applied to source text and quote alike)

Unicode NFKC (resolves ligatures and compatibility spaces such as the non-breaking space), every run of whitespace — including line breaks and form feeds — becomes one space, the result is trimmed; the dashes U+2010–U+2015 and the minus sign U+2212 become `-`; typographic single quotes (U+2018–U+201B) become `'`; typographic double quotes (U+201C–U+201F) and guillemets `«»` become `"`. Case is preserved. Nothing looser: no fuzzy matching and no tolerance for extraction errors.

### Deriving the value from the quote

- **Numbers** (`decimal`). Every number in the quote is a candidate; the value matches if any candidate equals it exactly. A number is a run of ASCII digit groups joined by single `.`, `,` or space separators, with an optional `-` or `+` directly before it (not counted as a sign after a letter or digit, as in `INV-12` or `2026-01-15`). A run is read two ways, and every valid reading is a candidate:
  - the last `.` or `,` as decimal point, earlier separators as thousands separators;
  - all separators as thousands separators.

  Thousands separators are one character throughout, different from the decimal point, with a first group of 1–3 digits not starting with `0` and further groups of exactly 3 digits. So `1.234,56` and `1,234.56` and `1 234,56` are 1234.56, `1.234.567` is 1234567, `-12,50` is −12.50, and `12,50` is never 1250. **A single separator followed by exactly three digits is ambiguous** (`1,234`, `1.234`): both readings, 1234 and 1.234, are candidates. Because a space may separate thousands, a run like `2 10,00` may join two numbers; every contiguous sequence of its space-separated parts is a candidate as well (`2`, `10,00`) — since the amendment of 2026-12-01 (#53), every contiguous sequence of at most six parts (ADR 0014, amendment "length before match (#53)"). Currency symbols, codes and `%` around a number are simply not part of it (`EUR 1.234,56`, `19 %`). Parsing uses `CultureInfo.InvariantCulture` and ordinal regular expressions, never the current culture.
- **Dates** (`DateOnly`): `d.M.yyyy`, `yyyy-MM-dd` and `d/M/yyyy`; every valid date in the quote is a candidate. `d/M/yyyy` is read day first; month names and two-digit years are out of scope.
- **Strings**: the normalised value is contained in the normalised quote (ordinal). For `VatId` and `Iban`, all whitespace is removed from both first, because identifiers are printed in groups (`QZ00 1234 5678 9012 3456`). Exception: `Supplier.Address` and `Recipient.Address` are matched part by part per the ADR 0014 amendment of 2026-12-01 (#41) ([address parts](0014-quote-scope.md#amendment-of-2026-12-01-address-parts-41)).
- **Currency.** `Invoice.Currency` holds the currency as printed or as an ISO 4217 code (ADR 0003), while invoices often print a symbol. A small fixed table maps printed forms to ISO codes:

  | Printed | ISO code |
  |---|---|
  | `€`, `EUR` | EUR |
  | `$`, `USD` | USD |
  | `£`, `GBP` | GBP |
  | `Fr.`, `CHF` | CHF |

  The value matches if the quote contains it literally, or if the value is one of the printed forms in the table and the quote contains any form of the same ISO code. So the value `EUR` with the quote `€ 120,00` matches, and so does `€` with `EUR 120,00`. Anything not in the table must match literally (`SEK` matches `SEK 120,00` but not `kr 120,00`). Codes are compared exactly (`eur` is not in the table). `$` stands for USD only; `Fr.` also occurs as an abbreviation in other contexts, which is acceptable because the quote must still occur in the document.

  Currency **names** were added by the amendment of 2026-12-01 below.

### One result

The rule returns exactly one `RuleResult` (ADR 0003):

- any value offends → `Fail`; the reason lists every offending path with its reason in walk order, separated by `; ` (`Supplier.Iban: quote not found in document; GrossTotal: value does not match its quote`); `Field` is the first offending path and `Fields` lists all of them;
- otherwise at least one value was checked → `Pass`, reason `<n> value(s) checked; every quote found in the document and matching its value.`;
- no value present → `NotApplicable`, reason `no extracted values`.

The reason never contains a value or a quote, only field paths.

### Amendment to ADR 0003: `RuleResult.Fields`

`RuleResult` gets an init-only property `Fields` (`IReadOnlyList<string>`): every field path the result concerns, in the rule's order.

- **Default:** empty — one shared empty instance, so results that leave it unset still compare equal as records. A list compares by reference in record equality, so two results with equal but separately built `Fields` are not equal; tests assert on the contents of `Fields`, not on whole-record equality.
- **Invariant:** `Fields` is empty, or `Fields[0] == Field`. `RuleResult.ForFields(ruleId, status, reason, fields)` builds a result that satisfies it by construction (copying the list; `Field` null for an empty list), and every rule that fills `Fields` uses it.
- **Who fills it:** `source-quote`; `line-item-amount` and `tax-per-rate` (every failing line, via `PerLineCheck`); `vat-id` and `iban` (every failing party, via `IdentifierCheck.Combine`); `mandatory-fields` (every missing path, including the non-value paths `LineItems`, `TaxBreakdown` and `TaxRate`). Only `Fail` results fill it.
- **Single-field rules** (`net-total`, `tax-total`, `gross-total`) set `Field` — on `Pass` and `NotApplicable` too — and leave `Fields` empty. A consumer that needs every field of a result reads `Fields` and **falls back to `Field` when `Fields` is empty**.
- Existing callers are unaffected: the positional constructor is unchanged.

### Amendment of 2026-12-01: currency names (amends ADR 0006 on `EUR`)

Issue: #39. Invoices often state the currency as a word in a sentence (`Prices in euros`) rather than as a symbol or code. The model extracts `EUR` and quotes that sentence, which failed with `value does not match its quote` although the currency is correct.

**Decision.** A second fixed table in `SourceQuoteRule` maps currency names to ISO codes:

| Name | ISO code |
|---|---|
| `Euro`, `Euros` | EUR |
| `US-Dollar`, `US Dollar`, `US dollars` | USD |
| `Pound sterling`, `Pfund Sterling` | GBP |
| `Swiss franc`, `Swiss francs`, `Schweizer Franken` | CHF |

- A name matches the quote **case-insensitively and as a whole word**: not preceded or followed by a letter. So `Prices in euros` and `PRICES IN EUROS` contain `Euros`, while `Eurozone pricing` contains no name. Multi-word names are matched against the normalised quote (single spaces, typographic dashes as `-`); `US dollars` does not contain the name `US Dollar`, which is why `US dollars` is its own entry.
- The value matches when the quote contains it literally (unchanged, ordinal), or when the value is a printed form (exact, as before) **or a name (any case)** and the quote contains any printed form or any name of the same ISO code. So `EUR` matches `Prices in euros`, and the value `Euro` matches `EUR 10,00`.
- Symbols and codes keep their exact matching; only names are case-insensitive.
- A plain `Dollar`, `Pound` or `Franc` is **not** a name in the table: each names more than one currency. `USD` with the quote `Amounts in Dollar` still fails.
- **Amends ADR 0006, Decision step 1 (Currency):** `mandatory-fields` treats a currency value as EUR when it is `EUR` (any case), `€`, or one of the EUR names of this table (`Euro`, `Euros`, any case). The names come from the one table in `CurrencyNames` (`CurrencyNames.IsoOf`; `SourceQuoteRule.IsoOfCurrencyName` before #54, see ADR 0019); there is no second list. A value such as `Eurozone` or `Swiss francs` stays `NotApplicable`.

**Alternatives.** A general currency-name database or locale data: large, culture-dependent and out of scope for a small fixed table. Substring matching without word boundaries: `Eurozone` would confirm EUR. Adding `Dollar`, `Pound`, `Franc`: each would confirm one specific code from a word that names several.

**Consequences.** The value check stays deterministic and culture-independent. A new name needs a code change and a test, like a new symbol.

## Alternatives

- **No quotes, trust the model and the arithmetic rules.** An invented value that is internally consistent would pass. Rejected; this is the failure the project exists to catch.
- **Fuzzy matching** (edit distance, tolerance for OCR-like errors). Makes invention and extraction error indistinguishable and the result hard to explain. Rejected; a quote must occur after normalisation, nothing looser.
- **Parse numbers with the current culture or one fixed format.** Results would depend on the machine, or one of the two common formats would always fail. Rejected; both formats are read, and ambiguous ones yield both readings.
- **Pick one reading of `1,234`.** Any choice is wrong for half the invoices. Both readings as candidates only widen matching; the value still has to equal one of them.
- **Strict currency** (the value must be printed exactly as in the quote). Would fail every invoice where the model returns the ISO code `EUR` for a printed `€`, which ADR 0003 explicitly allows. Rejected in favour of the small fixed table; a general symbol database is out of scope.
- **Empty text value passes or fails with `quote missing`.** Passing would be a vacuous check (the empty string is in every quote); failing would duplicate the mandatory-fields rule, which already reports missing values. Rejected; empty counts as missing.
- **One result per offending value.** Breaks the one-result-per-rule contract of ADR 0003. Rejected; `Fields` carries every path instead.
- **Make `Field` a list.** Breaks every existing caller. Rejected; `Fields` is additive.

## Consequences

- Extraction must return a quote for every value, copied from the text; a value without one fails this rule.
- A quote is only checked to occur somewhere in the text, not where (e.g. that the gross total quote comes from the totals block).
- `TextNormalizer` is public, so extraction and UI can normalise the same way.
- The UI and export read `Fields` (falling back to `Field`) to show a verdict per value.
- The rule is not yet registered in a running rule set.

## Amendment of 2026-12-01: tax exemption note in the walk (#42)

The walk (`InvoiceValues.Walk`) lists the new field `TaxExemptionNote` (ADR 0003, amendment of 2026-12-01) right after `Currency`, with kind `Text` and path `TaxExemptionNote`. So `source-quote` checks it like every text value (the normalised value is contained in the normalised quote, the quote occurs in the text, rules of ADR 0014 apply), and a note whose quote is not in the text fails with `TaxExemptionNote: quote not found in document`. A missing note is a missing value, skipped by this rule like every other. The position matches the property order of the JSON schema.

**Alternatives.** Placing it before `NetTotal` next to the totals: the walk order and the schema order would differ for no gain; the result page groups the note under "Totals" by path anyway.
