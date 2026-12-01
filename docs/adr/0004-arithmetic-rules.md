# ADR 0004: Arithmetic rules — rounding, tolerance, per-line results, field convention

Status: accepted · Date: 2026-11-30 · Issue: #3

Amended: 2026-12-01 (#42) — `gross-total` counts the tax as zero when a tax exemption note stands in for the tax breakdown. See "Amendment of 2026-12-01: tax exemption note" below.

Amended: 2026-12-01 (#43) — `line-item-amount` checks a line with unit `%` as quantity percent of the unit price. See "Amendment of 2026-12-01: percentage lines" below.

## Context

Wrong sums are the most common invoice error and the easiest place for a model to invent a number. Arithmetic is fully decidable in code, so the model's numbers are recomputed and never trusted. Five rules need one shared answer to: where rounding happens, how much difference is allowed, how a rule that checks many lines reports one result, what counts as a missing input, and how `Field` names a line.

## Decision

- **Rules** (`src/InvoiceCheck/Validation/Rules/`), one class per rule implementing `IValidationRule` (ADR 0003), ids fixed as constants in `RuleIds.cs`:

  | Id | Class | Checks | `Field` |
  |---|---|---|---|
  | `line-item-amount` | `LineItemAmountRule` | per line: quantity × unit price = net amount (quantity / 100 × unit price for a `%` unit, amendment of 2026-12-01) | `LineItems[<i>].NetAmount` |
  | `tax-per-rate` | `TaxPerRateRule` | per tax line: net × rate / 100 = tax | `TaxBreakdown[<i>].Tax` |
  | `net-total` | `NetTotalRule` | sum of line net amounts = net total | `NetTotal` |
  | `tax-total` | `TaxTotalRule` | sum of tax-line taxes = tax total | `TaxTotal` |
  | `gross-total` | `GrossTotalRule` | net total + tax total = gross total | `GrossTotal` |

- **Arithmetic** (`Amounts.cs`, internal): all values are `decimal`. The computed value is rounded once, to 2 decimals with `MidpointRounding.AwayFromZero`, right before the comparison. The found value is compared as extracted, never rounded. A check passes when `Math.Abs(round(computed) - found) <= 0.01m`. The same tolerance applies to all five rules, so 1-cent rounding differences printed on real invoices pass and a 2-cent difference fails.
- **Per-line rules return one result** (`PerLineCheck.cs`, internal), for `line-item-amount` and `tax-per-rate`:
  - a line that misses any input is skipped;
  - any checked line fails → `Fail`; the reason lists every failing line with its 1-based number, the expected and the found value; `Field` names the first failing line;
  - otherwise at least one line was checked → `Pass`; skipped lines are counted in the reason (`3 lines checked, 1 skipped: quantity missing (line 3).`);
  - no line could be checked (empty list, or every line misses an input) → `NotApplicable`, the reason names what is missing per line.
- **`Field` index is 1-based**, the same number the reason uses (`LineItems[1].NetAmount` is the first line). A reader of a result sees one numbering, not two. Totals rules always set `Field` to the total they check.
- **Missing inputs in totals rules** → `NotApplicable`, the reason names every missing input. An empty `LineItems` list makes `net-total` not applicable; an empty `TaxBreakdown` makes `tax-total` not applicable. **A line missing its `NetAmount` makes `net-total` not applicable** (reason names the line), and a tax line missing its `Tax` makes `tax-total` not applicable: a missing amount is unknown, not zero.
- **Reason format:** amounts are formatted with `CultureInfo.InvariantCulture` and two decimals: `expected 120.00, found 121.00`, whatever the current culture. The expected value shown is the rounded computed value.

## Alternatives

- Round the found value as well: would hide a third decimal the model invented and make a 1-cent test depend on rounding direction. Rejected.
- Relative tolerance: on large amounts it would accept differences of whole units. Rejected; invoices round per amount, so the error is absolute.
- Round each line before summing in the totals rules: the found line amounts are already the printed (rounded) values, so the sum is taken over them and rounded once. Not needed.
- One result per line: the `RuleSet` contract (ADR 0003) is one result per rule; a variable number of results per rule would break ordering and attribution. Rejected.
- Treat a missing line net amount as 0 in `net-total`: a single unread line would turn into a false `Fail` (or a false `Pass` when the extracted total also skipped it). Rejected.
- 0-based `Field` index: matches C# list indexing but contradicts the 1-based line number in the reason next to it. Rejected.

## Consequences

- Every arithmetic rule goes through `Amounts`; a change of rounding point or tolerance is a change of this ADR.
- A `Pass` of a per-line rule can rest on a subset of lines; the reason says how many were skipped.
- Consumers that map `Field` back to a list index subtract one.
- Registering the rules in a running `RuleSet` is not part of this decision (issue #9).

## Amendment of 2026-12-01: tax exemption note (#42)

**Context.** A VAT-exempt invoice prints no tax total and no tax lines; it states the exemption in a note instead (ADR 0003, amendment of 2026-12-01). Under "Missing inputs in totals rules" above, a missing tax total made `gross-total` not applicable, so the one arithmetic check such an invoice has, net total = gross total, never ran.

**Decision.** A narrow exception to "a missing amount is unknown, not zero", for `gross-total` only:

- **Condition:** `TaxTotal` missing, `TaxBreakdown` empty, and `TaxExemptionNote` present (not empty or whitespace). Then the tax counts as 0 and the rule checks `NetTotal = GrossTotal` with the same rounding and tolerance (`Amounts`).
- **Reasons:** `Pass` → `Gross total matches net total; no tax (tax exemption note).`; `Fail` → `Gross total: expected <net>, found <gross> (no tax: tax exemption note).` (for example `Gross total: expected 100.00, found 110.00 (no tax: tax exemption note).`). `Field` stays `GrossTotal`.
- With `NetTotal` or `GrossTotal` missing the rule stays `NotApplicable` and names the missing inputs, as before.
- Outside the condition nothing changes: without a note a missing tax total stays unknown (`NotApplicable`, `Missing: tax total.`); with a tax total present the rule checks net + tax = gross; with a non-empty tax breakdown a missing tax total stays unknown.
- `tax-total` and `tax-per-rate` are unchanged: with an empty tax breakdown they stay `NotApplicable`.

The note, confirmed by its quote (`source-quote`, ADR 0007), is what states the tax is zero; the model's answer alone never does. Whether the cited exemption applies is not judged (presence only, ADR 0006).

**Alternatives.**
- Keep `NotApplicable` for every missing tax total: a correct exempt invoice would never get an arithmetic check of its totals, and an exempt invoice whose gross differs from its net would not be caught. Rejected.
- Treat every missing tax total as 0: a single unread tax total would turn into a false `Fail` or `Pass`, the failure this ADR rejects for line amounts. Rejected.
- Let `tax-total` pass with 0: it checks the sum of tax lines against the tax total, and there is neither. Rejected; it stays `NotApplicable`.

**Consequences.** `GrossTotalRule` reads `TaxExemptionNote` and `TaxBreakdown` in addition to the three totals. The exception is the only place an arithmetic rule counts a missing amount as zero; another one needs a change of this ADR.

## Amendment of 2026-12-01: percentage lines (#43)

**Context.** A line that charges a share of a price prints unit `%`, quantity `25`, unit price `12.00` and net `3.00`. `line-item-amount` computed 25 × 12.00 = 300.00 and failed a correct line. The line item now carries its printed unit (ADR 0003, amendment of 2026-12-01, unit).

**Decision.**
- A line whose `Unit` value, trimmed, is `%` is a **percentage line**: `line-item-amount` checks `quantity / 100 × unit price = net amount`, with the same rounding and tolerance (`Amounts.Matches`).
- A failing percentage line is named `line <i> (percent)` in the reason: `1 of 2 lines checked wrong. line 2 (percent): expected 3.00, found 3.10`. `Field` and `Fields` stay `LineItems[<i>].NetAmount`; only the reason text changes. `PerLineCheck` takes an optional label per checked line for this.
- Every other unit, and a missing unit, keeps `quantity × unit price`. A missing quantity, unit price or net amount skips the line as before; a missing unit never does.
- The unit is a quoted value: `source-quote` confirms it against the text (ADR 0007), so the model's answer alone never switches a line to percent.

**Alternatives.**
- Accept a line when either `quantity × unit price` or `quantity / 100 × unit price` matches: a wrong net amount that happens to equal the other product would pass, and the reason could not say which check ran. Rejected.
- Treat `percent`, `pct` and similar words like `%`: they have no fixed spelling across invoices; adding one is a change of this ADR. Not chosen.

**Consequences.** `LineItemAmountRule` reads `Unit`. `net-total` and `tax-per-rate` are unchanged; they use the printed net amounts.

