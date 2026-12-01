# ADR 0019: One typed field path, and dependencies that point inward

Status: accepted · Date: 2026-12-01 · Issue: #54

## Context

A field path such as `Supplier.Name`, `LineItems[2].NetAmount` or `TaxBreakdown[1].Rate` (notation: ADR 0007) was a plain string. It was built in the walk (`InvoiceValues`), again in the mandatory-fields rule and in the per-line arithmetic rules, and taken apart with a regex and prefix checks in the source-quote rule and on the result page. Every place had its own idea of the notation, so a change to it had to be made in five places at once.

Some dependencies also pointed the wrong way: the CSV export (`Application`) called the result page (`Pages.ResultModel.SectionTitle`) for the section of a path, the extraction prompt (`Extraction`) read the quote limits from a rule class (`SourceQuoteRule`), the mandatory-fields rule called the source-quote rule for currency names, and the check report took the unplaced reason from the source-quote rule.

## Decision

### The path type

`src/InvoiceCheck/Validation/FieldPath.cs` is an immutable record with value equality and these shapes:

| Shape | Factory | String form | Parts |
|---|---|---|---|
| top-level value | `FieldPath.Value("Number")` | `Number` | `Section` |
| party field | `FieldPath.Supplier("Name")`, `Recipient(..)`, `Party(..)` | `Supplier.Name` | `Section`, `Field` |
| line-item field | `FieldPath.LineItem(2, "NetAmount")` | `LineItems[2].NetAmount` | `Section`, `Index`, `Field` |
| tax-line field | `FieldPath.TaxLine(1, "Rate")` | `TaxBreakdown[1].Rate` | `Section`, `Index`, `Field` |
| bare collection | `FieldPath.LineItems`, `FieldPath.TaxBreakdown` | `LineItems`, `TaxBreakdown` | `Section` |
| tax rate requirement | `FieldPath.TaxRate` | `TaxRate` | `Section` |

Indices are 1-based. Names and fields are the closed lists of the invoice model (ADR 0003); a factory throws for anything else, and an index below 1 throws. The last two shapes name a requirement rather than a value: only the mandatory-fields rule reports them, in `Fields` and the reason, and the walk never produces them. They are part of the type so that this rule, too, builds every path through it.

`ToString()` gives exactly the string the code wrote before, the index in invariant culture. `TryParse` reads exactly that form and nothing else: an unknown name or field, an index of 0, with a leading zero, a sign or non-digits, a missing bracket, dot or field, and any whitespace are rejected, and a rejected string never throws (`Parse` throws `FormatException`). Every path the walk produces round-trips.

Only `FieldPath` builds or takes apart the string form. The walk (`InvoiceValues.Walk`), the mandatory-fields rule, the per-line rules (`LineItemAmountRule`, `TaxPerRateRule` through `PerLineCheck`) and the source-quote rule (address values, party kind of rule 3, item number of rule 4) go through it; no other code formats `LineItems[` or `TaxBreakdown[` or reads a path with a regex or a prefix check.

### The string form stays the public contract

`InvoiceValue.Path`, `RuleResult.Field`, `Fields` and `Unplaced`, `ValueVerdict.Path`, the JSON download and the CSV download keep their string type and their values; they are produced with `FieldPath.ToString()`. Nothing a user or a downstream tool sees changes. `ExportPinningTests` compares the JSON and CSV downloads of the sample, exempt and unplaced fixtures byte for byte with output stored before the change.

### Dependency direction

UI → Application → Validation / Extraction. No code in `Application`, `Validation` or `Extraction` references `InvoiceCheck.Pages`, and no rule class calls a member of another rule class.

- **Section of a path** — `Application/ValueSections.cs` maps a path to "Parties", "Header", "Line items", "Totals" or "Other values". The result page groups by it and the CSV export writes it. `TaxExemptionNote` stays under "Totals". A string that is no field path, and a bare `LineItems`, `TaxBreakdown` or `TaxRate`, goes to "Other values" and never throws, as before. The one difference from the old prefix check concerns strings the code never produces: a malformed path that merely started with `LineItems[` or `Supplier.` (`LineItems[0].X`, `Supplier.Phone`) used to land in the section of its prefix and now lands in "Other values".
- **Quote limits and the unplaced reason** — `Validation/QuoteScope.cs` holds `MaxQuoteLength` (160) and `MaxQuoteLines` (3) of ADR 0014 and the reason of an unplaced value (`quote not on the line of item <i>`). The source-quote rule checks the limits, `ExtractionPrompts` fills them into the prompt, and `CheckReport` takes the unplaced reason from there, while it still knows the rule id `RuleIds.SourceQuote`.
- **Currency names** — `Validation/CurrencyNames.cs` holds the name table of ADR 0007 (amendment of 2026-12-01) and `IsoOf`. The source-quote rule matches against it; the mandatory-fields rule uses it to recognise EUR.

## Consequences

- A change to the path notation is a change to one file, and its tests (`FieldPathTests`) name every shape.
- The section of a path, the quote limits and the currency names can be used without reaching into the UI or a rule.
- `MandatoryFieldsRule.TaxRateField` stays `"TaxRate"`; it is now `FieldPath.TaxRateName`.
- Earlier records name the old homes: ADR 0007 (the currency name table "in `SourceQuoteRule` (`IsoOfCurrencyName`)"), ADR 0011 (`SourceQuoteRule.MaxQuoteLength` and `MaxQuoteLines` in the prompt amendment), ADR 0013 (`ResultModel.SectionTitle(path)` for the CSV section) and ADR 0014 (the two limits as "constants on `SourceQuoteRule`"). Their decisions stand, and each carries an `Amended: 2026-12-01 (#54)` line and a corrected member name; where they name a member, read `CurrencyNames.IsoOf`, `QuoteScope.MaxQuoteLength` / `MaxQuoteLines` and `ValueSections.TitleOf`. There is still exactly one copy of each.
- Splitting the source-quote rule further, and typing `InvoiceValue.Value`, are separate work.
