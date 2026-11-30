# ADR 0004: Arithmetic rules — rounding, tolerance, per-line results, field convention

Status: accepted · Date: 2026-11-30 · Issue: #3

## Context

Wrong sums are the most common invoice error and the easiest place for a model to invent a number. Arithmetic is fully decidable in code, so the model's numbers are recomputed and never trusted. Five rules need one shared answer to: where rounding happens, how much difference is allowed, how a rule that checks many lines reports one result, what counts as a missing input, and how `Field` names a line.

## Decision

- **Rules** (`src/InvoiceCheck/Validation/Rules/`), one class per rule implementing `IValidationRule` (ADR 0003), ids fixed as constants in `RuleIds.cs`:

  | Id | Class | Checks | `Field` |
  |---|---|---|---|
  | `line-item-amount` | `LineItemAmountRule` | per line: quantity × unit price = net amount | `LineItems[<i>].NetAmount` |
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
