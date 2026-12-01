# ADR 0011: Extraction pipeline from PDF to a checked report

Status: accepted · Date: 2026-11-30 · Issue: #9

See also: amendment for #32 under "Prompt file" — the prompt asks for short quotes that support one field, with the limits of `docs/adr/0014-quote-scope.md` filled in from code.

Amended: 2026-12-01 (#49) — new value status `Unplaced` and the verdict step for it. See "Amendment of 2026-12-01: `Unplaced` values" below.

Amended: 2026-12-01 (#54) — the two quote limits the prompt is filled with moved from `SourceQuoteRule` to `QuoteScope` (`QuoteScope.MaxQuoteLength`, `QuoteScope.MaxQuoteLines`); the decision is unchanged. See ADR 0019 (`docs/adr/0019-typed-field-path.md`).

## Context

The parts exist separately: the PDF text reader (ADR 0008), the model client (ADR 0009), the domain records (ADR 0003) and the rules (ADR 0004–0007). One call has to turn a file into a report in which every value carries its verdict. Three things have to be decided on the way: the shape of the model's answer and how it maps back to the records, what happens when the answer does not fit, and how the report decides a value's status so that the leading decision holds — **the model never has the last word**: nothing is shown as valid that a rule did not positively check.

## Decision

### Pipeline

`InvoiceCheckService.CheckAsync(Stream pdf, CancellationToken cancellationToken = default)` (`src/InvoiceCheck/Application/`):

1. `PdfTextReader.Read(pdf)` → the source text (synchronous; ADR 0008).
2. `InvoiceExtractor.ExtractAsync(text, ct)` sends the system prompt, the source text unchanged as the user prompt and `InvoiceSchema.Json` to `IModelClient.CompleteJsonAsync`, and maps the answer with `InvoiceSchema.Parse`.
3. Unreadable answer → `CheckReport.Unreadable(text, reason)`. Otherwise `RuleSet.Run(invoice, text)` → `CheckReport.Checked(invoice, text, results)`.

The `RuleSet` is injected through the constructor, not created inside, so tests can inject a rule set with a throwing rule.

### Schema

`InvoiceSchema.Build()` builds the schema from the domain records with `System.Text.Json.Nodes`; the property names are the C# property names in camel case (`nameof` + `JsonNamingPolicy.CamelCase`), in declaration order. `InvoiceSchema.Json` caches it per process. The output is compact JSON and deterministic: the same string on every call and every run; `tests/InvoiceCheck.Tests/Fixtures/invoice-schema.json` is its snapshot.

- Every `Extracted<T>` is `{ "type": ["object", "null"], "properties": { "value": …, "sourceQuote": { "type": ["string", "null"] } } }`.
- `value` is `["string", "null"]` for text (number, names, addresses, VAT IDs, IBANs, currency), `["number", "null"]` for money, quantities and rates, and `["string", "null"]` with the description `Issue date as yyyy-MM-dd.` for the issue date.
- `supplier` and `recipient` are `["object", "null"]`; `lineItems` and `taxBreakdown` are `["array", "null"]` of non-null objects.
- Every object lists all its properties in `required` and has `additionalProperties: false`. The client sends `strict: true` (ADR 0009); strict mode requires both.

The system prompt states that rates are percentages (`20`, not `0.2`), that amounts are JSON numbers with a dot, that dates are `yyyy-MM-dd`, that quotes are verbatim and that `null` is returned instead of a guess.

### Prompt file

The system prompt is `src/InvoiceCheck/Extraction/Prompts/extract-invoice.md`, an `EmbeddedResource` with the logical name `InvoiceCheck.Extraction.Prompts.extract-invoice.md`, so the single-file build carries it. `ExtractionPrompts.ExtractInvoice` is the one accessor. No prompt text is in C# source; a test reads the file and asserts that the accessor returns it with its placeholders filled (see the amendment below), that the model client receives that text, and that no `.cs` file under `src/` contains any of its sentences.

**Amendment (#32): quote instructions and filled limits.** The prompt asks for each `sourceQuote` to be the shortest verbatim passage that contains the value — one line where possible, never more than `{{maxQuoteLines}}` lines and never more than `{{maxQuoteLength}}` characters — to support exactly one field, to come from the item's own line for a line item's quantity, unit price and net amount, and from the party's own block for supplier and recipient values; a value not printed on the invoice is `null` with a `null` quote. The two placeholders are the only ones in the file. `ExtractionPrompts.Fill(template, maxQuoteLength, maxQuoteLines)` replaces them in invariant culture and throws `InvalidOperationException` when any `{{…}}` remains; `ExtractionPrompts.ExtractInvoice` is the embedded file filled with `QuoteScope.MaxQuoteLength` and `QuoteScope.MaxQuoteLines` (named `SourceQuoteRule.MaxQuoteLength` / `MaxQuoteLines` before #54, see ADR 0019), so the limits the model is asked for are the limits rules 1 and 2 of ADR 0014 check, and the rule's reason `quote spans more than <n> lines` takes its number from the same constant. This adds a dependency from `Extraction` to `Validation` (`ExtractionPrompts` reads the two constants); `Validation` does not reference `Extraction`, so there is no cycle. The schema and the request body are unchanged. Alternatives: writing the numbers into the prompt file (prompt and rule could drift apart unnoticed); building the prompt in C# (puts prompt text into source, which this ADR excludes); making the limits configurable (rejected in ADR 0014). Whether a real model follows the instructions is measured by the live test of #14 (ADR 0018), not by the unit tests. #14 changed the quote wording and prompt rule 5 (identifiers may be quoted from the footer); see the amendment in ADR 0014.

### Mapping back

`InvoiceSchema.Parse(string answer)` returns `InvoiceParseResult(Invoice?, UnreadableReason?)` — exactly one of the two is set — and never throws for a malformed answer. Parsing uses `JsonDocument` and is culture-independent.

| Answer | Result |
|---|---|
| property present, object `null` | `Extracted<T>.Missing` (a `null` party: `Party.Empty`) |
| property present, `value` `null` | `Value == null`, the quote as given |
| list `null` | empty list |
| property **absent** | unreadable, `required property missing` |
| **unknown** property (any level) | unreadable, `unknown property` |
| property given twice | unreadable, `duplicate property` |
| wrong JSON type | unreadable, e.g. `expected a number or null` |
| date not `yyyy-MM-dd` or not a calendar date | unreadable, `expected a date as yyyy-MM-dd or null` |
| number outside the `decimal` range | unreadable, `number out of range` |
| not JSON, or not an object at the root | unreadable, `$: …` |

An absent property and a present `null` are deliberately different: the schema requires every property, so an absent one means the answer does not follow the schema, while `null` is the model saying "not on the invoice".

**Unknown properties** (operator decision for this issue): an extra property makes the answer unreadable, consistent with `additionalProperties: false` and strict mode. Strict mode should stop them at the endpoint; if one arrives anyway, the endpoint did not honour the schema, and the answer is not trusted.

Text values are mapped unchanged, also when empty or whitespace-only; the report treats those as missing (see below), the same notion of missing as ADR 0007.

### `Unreadable` versus exception

An answer that does not match the schema is a property of this invoice and this answer, not a failure of the program, so it becomes a report: `Status = Unreadable`, `Invoice = null`, `Results` and `Values` empty (never `null`), `UnreadableReason` naming the **first** problem as `<JSON path>: <what was expected>`. JSON paths start at `$` and use 0-based indices (`$.lineItems[0].taxRate`), unlike the 1-based value paths of the report. Problems are reported in schema order; within one object the declared properties come first, then unknown ones. The reason never contains model content: values are not quoted, and an unknown property's name is shown only when it is a plain ASCII identifier of up to 64 characters, otherwise as `<unknown>`.

Everything else is an exception and propagates out of `CheckAsync` for the UI (#11) to turn into a message: `InvoiceReadException` and `NoTextLayerException` (ADR 0008), `ModelCallException` and `ModelConfigurationException` (ADR 0009), and `OperationCanceledException`. There are no retries and no repair requests to the model.

### Default rule set

`DefaultRules.Create()` (`src/InvoiceCheck/Validation/DefaultRules.cs`) returns a `RuleSet` with every rule whose id is a constant in `RuleIds.cs`: `line-item-amount`, `tax-per-rate`, `net-total`, `tax-total`, `gross-total`, `vat-id`, `iban`, `mandatory-fields`, `source-quote`. A test asserts that the ids equal the constants. `Program.cs` registers it once as a singleton (rules hold no state), together with `PdfTextReader` (singleton), `InvoiceExtractor` and `InvoiceCheckService` (transient, because the typed `IModelClient` from `AddModelClient` is transient).

### Report

`CheckReport` (`src/InvoiceCheck/Application/CheckReport.cs`) has `Status`, `Invoice?`, `SourceText`, `Results` (in `RuleSet` order), `UnreadableReason?` and `Values`: one `ValueVerdict(Path, Value, SourceQuote, Status, Reasons)` per field path, in the walk order and path notation of ADR 0007. The walk is one function, `InvoiceValues.Walk` (`src/InvoiceCheck/Validation/InvoiceValues.cs`), shared by the source-quote rule and the report, so a path a rule names is exactly the path a verdict carries. It includes missing values, so every field path appears once.

**Per-value status**, evaluated in this order; the first step that applies wins:

1. **`Missing`** — the value is `null`, or a text value that is empty or whitespace-only (`InvoiceValue.IsMissing`: exactly the values the source-quote rule skips). `Reasons` is empty.
2. **`Fail`** — the path is the `Field` of, or listed in the `Fields` of, any `Fail` result. `Reasons` holds those results' reasons in `Results` order.
3. **`Unchecked`** — the `source-quote` result is neither `Pass` nor a `Fail` that names fields: it threw and `RuleSet` turned it into a `Fail` without `Field`, it returned something unusable, it is `NotApplicable`, or there is no such result. No value can then be confirmed. `Reasons` holds one entry naming that result (`source-quote: <status>: <reason>`, or that there is no result).
4. **`Pass`** — otherwise: the source-quote rule found the quote and derived the value from it, and no rule failed the value. `Reasons` is empty.

A `Fail` path that is no value path (`TaxRate`, `LineItems`, `TaxBreakdown` from `mandatory-fields`) creates no verdict; it stays visible in `Results`.

**Report status:** any `Fail` result, or any value with status `Fail` or `Unchecked` → `NotValid`; otherwise `Valid`. `NotApplicable` results and missing values do not fail a report by themselves; whether a missing value matters is the mandatory-fields rule's concern.

**Value formatting** (`ValueVerdict.Value`), invariant culture, never rounded so the shown value is the checked value: money (`UnitPrice`, `NetAmount`, `Net`, `Tax`, the three totals) with at least two decimals (`144.00`, `12.345`); quantities and rates without trailing zeros (`0.125`, `20`); the issue date `yyyy-MM-dd`; text as extracted.

### Determinism and equality

The report contains no timestamps, random ids or machine data. Equality is byte-identical output of `CheckReportJson.Serialize(report)`, not record equality, because the lists compare by reference. The serialisation is compact UTF-8 JSON with a fixed property order — `status`, `unreadableReason`, `sourceText`, `results` (`ruleId`, `status`, `reason`, `field`, `fields`), `values` (`path`, `value`, `sourceQuote`, `status`, `reasons`) — enums as their names, every property always written (`null` included), and empty arrays for an unreadable report. The invoice itself is represented by `values`, which list every field path with value and quote.

## Alternatives

- **Deriving the schema by reflection over the records.** Property order from reflection is not guaranteed, and the mapping back still needs per-type code. Explicit construction with `nameof` keeps the names tied to the records at compile time; a test asserts by reflection that every record property appears in the schema.
- **An absent property counts as missing.** Lenient, but it hides an endpoint that ignores the schema and makes "absent" and "not on the invoice" indistinguishable.
- **Ignoring unknown properties.** Lenient in the same way; with strict mode they should never occur, so one that does is a sign the answer is not following the schema.
- **Throwing on an unreadable answer.** It is an expected outcome per invoice, not a program failure; a report keeps the source text visible and lets the UI show the reason alongside it.
- **Normalising empty text to `null` in the mapping.** Would also make it `Missing`, but would hide what the model actually returned; the status rule gives the same verdict and keeps the value visible.
- **Per-value `Pass` unless a rule names the value.** That is the gap the hard gate closes: a thrown or absent source-quote check would leave every value `Pass` without any check.
- **Record equality for reports.** Lists compare by reference, so two equal runs would differ; a hand-written comparison would be one more definition to keep in step.

## Consequences

- A value is `Pass` only when the source-quote rule ran to a verdict and no rule failed it; a broken source-quote rule makes every present value `Unchecked` and the report `NotValid`.
- An endpoint that does not honour strict structured output yields `Unreadable` reports rather than partially trusted invoices.
- #11 can render `Values` and `Results` directly and must turn the propagated exceptions into messages; #12 can export `CheckReportJson`; #14 compares serialisations.
- Changing a domain record changes the schema snapshot; the snapshot test fails until the fixture is updated on purpose.

## Amendment of 2026-12-01: `Unplaced` values (#49)

**Context.** The source-quote rule reports values whose quote was found and matches but is not on the line of their item in `RuleResult.Unplaced` (ADR 0003 and ADR 0014, amendments of 2026-12-01). The report needs a value status for them.

**Decision.**
- `ValueStatus` gets `Unplaced`.
- The per-value status gets a new step between `Fail` and `Unchecked`; the order is now `Missing`, `Fail`, **`Unplaced`**, `Unchecked`, `Pass`. `Unplaced` applies when the `source-quote` result lists the path in `Unplaced`; `Reasons` is exactly one entry, `source-quote: quote not on the line of item <i>`. The step reads only the `Unplaced` list, not the result's status, and it is not guarded by the confirmation test of the `Unchecked` step. A value another rule fails stays `Fail` (step 2 wins).
- **Report status:** `Unplaced` values do not make a report `NotValid`. `Valid` now means: no rule failed, every present value is `Pass` or `Unplaced`, none is `Unchecked`. A `source-quote` result that fails for other paths still makes the report `NotValid` as before.
- The JSON form writes `"status":"Unplaced"` for such a value, and every rule result gets an `"unplaced"` array after `"fields"` (ADR 0013, amendment of 2026-12-01).

**Why a `Valid` report with `Unplaced` values keeps the hard gate:** see ADR 0014, amendment of 2026-12-01 (unplaced values). The value passed the quote-found and derivation checks and the arithmetic rules; its placement is shown as unconfirmed, never as `Pass`.

**Consequences.** The live repeatability summary counts `Unplaced (Line not confirmed)` after `Unchecked`.
