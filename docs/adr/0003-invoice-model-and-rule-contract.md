# ADR 0003: Invoice model and validation rule contract

Status: accepted · Date: 2026-11-30 · Issue: #2

See also: `docs/adr/0007-model-proposes-code-decides.md` — amends the result contract with `RuleResult.Fields` (every field path a result concerns).

Amended: 2026-12-01 (#42) — new field `Invoice.TaxExemptionNote`. See "Amendment of 2026-12-01: tax exemption note" below.

Amended by: `docs/adr/0015-rule-error-reason.md` — a rule that throws now yields a `Fail` with a fixed reason; the exception type and message are logged, not shown. The reason format quoted under "RuleSet" below is superseded.

## Context

Extraction and every validation rule need one shared shape for an invoice and one contract for a check. Later rules compare amounts and rates and look up source quotes, so the field types, the representation of missing values, the unit of a tax rate and the run order of rules have to be fixed before the first rule is written.

## Decision

- **Model** (`src/InvoiceCheck/Domain/`): records `Invoice`, `Party`, `LineItem`, `TaxLine`. Every extracted scalar is an `Extracted<T>` with a nullable `Value` and a nullable `SourceQuote` (the passage of the invoice text it came from).
- **One form for optional fields:** a field is never `null` itself. Each optional field is a non-null `Extracted<T>` that defaults to `Extracted<T>.Missing` (no value, no quote). The type argument is always the nullable form — `Extracted<string?>`, `Extracted<decimal?>`, `Extracted<DateOnly?>` — so "missing" is `Value == null` for reference and value types alike, and `0` is a value. Parties default to `Party.Empty` (all fields missing); lists (`LineItems`, `TaxBreakdown`) are never null and may be empty. Only `LineItems` is required at construction.
- **Types:** `decimal` for money, quantities and rates; `DateOnly` for the issue date; `string` for currency, VAT ID and IBAN.
- **Tax rate is a percentage:** `19` means 19 %, not `0.19`. This matches how invoices print rates and keeps quotes and values comparable.
- **Rule contract** (`src/InvoiceCheck/Validation/`): `IValidationRule` with `Id`, `Description` and `RuleResult Check(Invoice invoice, string sourceText)`. Rules get nothing else — no configuration, no I/O — and hold no state. `RuleResult` carries `RuleId`, `Status` (`Pass`, `Fail`, `NotApplicable`), an English `Reason` and an optional `Field`.
- **RuleSet:**
  - runs every rule exactly once and returns one result per rule, ordered by rule id with `StringComparer.Ordinal`, so the order never depends on culture or registration order;
  - rejects duplicate ids (ordinal, so `a` and `A` are distinct), empty ids and null rules with an `ArgumentException` at construction — a duplicate id would make results ambiguous;
  - turns a rule that throws into a `Fail` result with that rule's id; every `Exception` is caught and the run continues. *Amended by ADR 0015:* the reason was originally built from the exception type and message; it is now the fixed text `The rule could not be completed (internal error).` and the exception is logged instead;
  - turns a result that is `null` or carries another rule's id into a `Fail` for the rule that produced it, so each result is attributable to exactly one rule.

## Alternatives

- `Extracted<T>?` (the field itself nullable) for optional fields: two kinds of "missing" (null field vs. null value) for every rule to handle. Rejected.
- Tax rate as a fraction (`0.19`): needs a conversion against every printed rate and invites `19` vs `0.19` mix-ups in extraction. Rejected.
- Keep duplicate ids in registration order: ordering would then depend on registration, and a reader could not tell two results with the same id apart. Rejected.
- Let a throwing rule abort the run: one faulty rule would hide every other result. Rejected.

## Consequences

- Rules read `field.Value` and check for `null`; they never null-check the field.
- Extraction maps a missing field to `Extracted<T>.Missing`, never to `null`.
- Rules and extraction must use percent for rates.
- Rule ids are a public, stable sort key; renaming one changes the result order.

## Amendment of 2026-12-01: tax exemption note (#42)

**Context.** A VAT-exempt invoice (an exempt supply, or a small business that charges no VAT) has no tax breakdown. In its place it prints a sentence that the supply is exempt, usually with the legal reference (`This supply is exempt from VAT under § 6 UStG.`); § 11 (1) UStG asks for exactly that note in place of the tax amount. The model had no field for it, so a correct exempt invoice could only be reported as missing its tax breakdown.

**Decision.**
- `Invoice` gets `TaxExemptionNote` (`Extracted<string?>`, default `Extracted<string?>.Missing`): the sentence that states the exemption, as printed. It is a text value like `Number` and `Supplier.Name`.
- The JSON schema (`InvoiceSchema`) carries `taxExemptionNote` right after `currency`, as a nullable `{ "value", "sourceQuote" }` object like every other text field; every property stays required, so an answer without the key is unreadable.
- The extraction prompt asks the model to quote the exemption sentence if the invoice states one, else to answer `null`.
- The value walk lists it as `TaxExemptionNote` (kind `Text`) after `Currency` (ADR 0007, amendment of 2026-12-01), so `source-quote` checks it like every text value, and the result page, the JSON and the CSV show it. The result page and the CSV put it in the **Totals** section, next to the tax breakdown it stands in for.
- **Presence only.** Code never judges whether the cited exemption applies or whether the legal reference is right. What a present note changes is decided in ADR 0006 (mandatory fields) and ADR 0004 (gross total), both amended on the same date.

**Alternatives.**
- A boolean `IsTaxExempt`: a flag carries no quote, so `source-quote` could not confirm it, and the model would have the last word (ADR 0007). Rejected.
- A tax line with rate 0 and tax 0: invents values the invoice does not print, and a real 0 % rate is a different case. Rejected.
- Put the note under "Other values" on the result page: it would sit apart from the totals it explains. Rejected.

**Consequences.** Every recorded model answer needs the new key (`null` when the invoice states no exemption). Reverse-charge and intra-Community notes are not covered by this field; they need their own decision.
