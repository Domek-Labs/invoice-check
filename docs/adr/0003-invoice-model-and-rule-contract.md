# ADR 0003: Invoice model and validation rule contract

Status: accepted · Date: 2026-11-30 · Issue: #2

See also: `docs/adr/0007-model-proposes-code-decides.md` — amends the result contract with `RuleResult.Fields` (every field path a result concerns).

Amended: 2026-12-01 (#42) — new field `Invoice.TaxExemptionNote`. See "Amendment of 2026-12-01: tax exemption note" below.

Amended: 2026-12-01 (#43) — new field `LineItem.Unit`. See "Amendment of 2026-12-01: unit of a line item" below.

Amended: 2026-12-01 (#49) — new property `RuleResult.Unplaced` for values found and matched but not placed on their item's line. See "Amendment of 2026-12-01: unplaced paths in a rule result" below.

Amended: 2026-12-01 (#55) — no `IValidationRule.Description`, one `RuleSet` constructor, and no guard against a `null` result or a result under another rule's id. See "Amendment of 2026-12-01: a smaller rule contract (#55)" below.

Amended by: `docs/adr/0015-rule-error-reason.md` — a rule that throws now yields a `Fail` with a fixed reason; the exception type and message are logged, not shown. The reason format quoted under "RuleSet" below is superseded.

## Context

Extraction and every validation rule need one shared shape for an invoice and one contract for a check. Later rules compare amounts and rates and look up source quotes, so the field types, the representation of missing values, the unit of a tax rate and the run order of rules have to be fixed before the first rule is written.

## Decision

- **Model** (`src/InvoiceCheck/Domain/`): records `Invoice`, `Party`, `LineItem`, `TaxLine`. Every extracted scalar is an `Extracted<T>` with a nullable `Value` and a nullable `SourceQuote` (the passage of the invoice text it came from).
- **One form for optional fields:** a field is never `null` itself. Each optional field is a non-null `Extracted<T>` that defaults to `Extracted<T>.Missing` (no value, no quote). The type argument is always the nullable form — `Extracted<string?>`, `Extracted<decimal?>`, `Extracted<DateOnly?>` — so "missing" is `Value == null` for reference and value types alike, and `0` is a value. Parties default to `Party.Empty` (all fields missing); lists (`LineItems`, `TaxBreakdown`) are never null and may be empty. Only `LineItems` is required at construction.
- **Types:** `decimal` for money, quantities and rates; `DateOnly` for the issue date; `string` for currency, VAT ID and IBAN.
- **Tax rate is a percentage:** `19` means 19 %, not `0.19`. This matches how invoices print rates and keeps quotes and values comparable.
- **Rule contract** (`src/InvoiceCheck/Validation/`): `IValidationRule` with `Id` and `RuleResult Check(Invoice invoice, string sourceText)` (*amended:* `Description` removed, see below). Rules get nothing else — no configuration, no I/O — and hold no state. `RuleResult` carries `RuleId`, `Status` (`Pass`, `Fail`, `NotApplicable`), an English `Reason` and an optional `Field`.
- **RuleSet:**
  - runs every rule exactly once and returns one result per rule, ordered by rule id with `StringComparer.Ordinal`, so the order never depends on culture or registration order;
  - rejects duplicate ids (ordinal, so `a` and `A` are distinct), empty ids and null rules with an `ArgumentException` at construction — a duplicate id would make results ambiguous;
  - turns a rule that throws into a `Fail` result with that rule's id; every `Exception` is caught and the run continues. *Amended by ADR 0015:* the reason was originally built from the exception type and message; it is now the fixed text `The rule could not be completed (internal error).` and the exception is logged instead;
  - turns a result that is `null` or carries another rule's id into a `Fail` for the rule that produced it, so each result is attributable to exactly one rule. *Amended (#55):* this guard is removed, see below.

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

## Amendment of 2026-12-01: unit of a line item (#43)

**Context.** Some lines charge a share of a price: unit `%`, quantity `25`, unit price `12.00`, net `3.00`. The model had no field for the unit printed beside the quantity, so code could not tell such a line from 25 pieces at 12.00, and `line-item-amount` failed a correct line.

**Decision.**
- `LineItem` gets `Unit` (`Extracted<string?>`, default `Extracted<string?>.Missing`): the unit printed for the quantity, as printed (`h`, `pcs`, `month`, `%`). It is a text value.
- The JSON schema (`InvoiceSchema`) carries `unit` right after `quantity` in each line item, as a nullable `{ "value", "sourceQuote" }` object like every other text field; every property stays required, so a line item without the key is unreadable.
- The extraction prompt asks, in rule 4, for the unit printed for the quantity, or `null` when none is printed. Rule 4 still asks for quantity, unit price and net amount from the item's own line; it does not invite quotes from other lines.
- The value walk lists it as `LineItems[i].Unit` (kind `Text`) after `LineItems[i].Quantity`, so `source-quote` checks it, and the result page, the JSON and the CSV show it under "Line items".
- **Its quote is checked by ADR 0007 and by rules 1 and 2 of ADR 0014 only.** `Unit` is not one of the rule-4 fields (quantity, unit price, net amount); a unit is short (`h`, `%`) and occurs in many places, so tying it to a line would add little.
- What the unit changes is decided in ADR 0004 (amendment of 2026-12-01, unit): `%` makes the line a percentage line. No other unit has a meaning in code.

**Alternatives.**
- A boolean `IsPercent`: carries no quote, so `source-quote` could not confirm it, and the model would have the last word (ADR 0007). Rejected.
- Read the unit from the description or the quantity's quote in code: the unit stands in different places and forms on different layouts; a quoted field is checked the same way as every other value. Rejected.

**Consequences.** Every recorded model answer needs the new key in each line item (`null` when no unit is printed). The shared sample invoice prints `h` and `pcs` on its lines.


## Amendment of 2026-12-01: unplaced paths in a rule result (#49)

**Context.** The source-quote rule needs to report values it found and matched but could not place on their item's line (ADR 0014, amendment of 2026-12-01, unplaced values). Such a value has not failed, so it must not be in `Field` / `Fields`, which name failing paths.

**Decision.** `RuleResult` gets an init property `IReadOnlyList<string> Unplaced`: the paths the rule reports as unplaced, in the rule's order. Its default is the same shared empty list as `Fields`, so results that leave it unset still compare equal as records. `Unplaced` and `Fields` never share a path. `ForFields` does not set it; a rule sets it with `init` (or `with`) on the result. Only `source-quote` sets it.

**Alternatives.** A separate status per path inside `Fields` (changes the meaning of `Fields` for every consumer). An extra `RuleStatus` such as `Warn` (one result covers many values; most of them passed, and a rule-level status cannot say which). Rejected.

**Consequences.** `CheckReport` reads `Unplaced` for its verdict step (ADR 0011, amendment of 2026-12-01) and the JSON export writes it (ADR 0013, amendment of 2026-12-01).

## Amendment of 2026-12-01: a smaller rule contract (#55)

**Context.** `IValidationRule.Description` had nine implementations and no reader. `RuleSet` had two constructors, kept its rules both as an array and as a read-only view, and guarded every run against a rule returning `null` or a result under another id. The application has nine in-house rules; those guards caught nothing a test could not catch first.

**Decision.**

- `IValidationRule` is `Id` and `Check(Invoice, string sourceText)`. `Description` is removed from the contract and from every rule.
- `RuleSet` has one constructor, `RuleSet(IEnumerable<IValidationRule> rules, ILogger<RuleSet> logger)`; a null logger is rejected. It keeps the rules in one read-only list.
- At construction it still rejects a null rule, an empty or whitespace id and a duplicate id with an `ArgumentException`: the rule list is configuration, the checks run once per start and cost nothing.
- The run-time guards against a `null` result and a result under another id are removed. A rule returning either is a programming error; `RuleSetTests` runs every rule of `DefaultRules` on a full and on an empty invoice and asserts a non-null result under the rule's own id.
- The exception handling of ADR 0015 is unchanged.
- `DefaultRules.Create(ILogger<RuleSet>? logger = null)` builds the one rule set; the application passes its logger, so `Program.cs` creates one `RuleSet`. Without a logger nothing is logged (tests).

**Alternatives.** Keeping `Description` for a future rule list in the UI: no such view is planned, and a description that nothing reads drifts unnoticed. Keeping the run-time guards: they turned a programming error into a `Fail` the user would see and could not act on; a test is the right place.

**Consequences.** A new rule implements two members. A rule that returns `null` or a wrong id fails the test above instead of producing a guarded `Fail` at run time.
