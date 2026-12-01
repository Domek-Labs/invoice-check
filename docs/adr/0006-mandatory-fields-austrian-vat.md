# ADR 0006: Mandatory invoice fields under the Austrian VAT Act

Status: accepted · Date: 2026-11-30 · Issue: #5

Amended: 2026-12-01 (#40) — a line item without a quantity is accepted when it has a description and a net amount, and the reason names every such line. See "Amendment of 2026-12-01" below.

Amended: 2026-12-01 (#42) — a present tax exemption note with an empty tax breakdown stands in for the tax breakdown (full invoice) and the tax rate (small invoice). See "Amendment of 2026-12-01: tax exemption note" below.

## Context

An invoice that lacks a field required by § 11 of the Austrian VAT Act (UStG) does not entitle the recipient to deduct input tax. Which fields are required depends on fixed amounts, so code decides, not the model. The rule needs one answer to: which law it follows and where it stops, how each legal requirement maps to the invoice model (ADR 0003), which list applies when the gross total or the currency is missing or not EUR, and how several missing fields fit into the one result a rule returns.

**This is not legal advice.** The rule checks that the model's output contains a value for each requirement it can represent. It does not decide whether an invoice is valid for tax purposes.

## Decision

- **Rule** `mandatory-fields`, class `MandatoryFieldsRule` in `src/InvoiceCheck/Validation/Rules/`, implementing `IValidationRule`; the id is the constant `RuleIds.MandatoryFields`.
- **Legal basis.**
  - Full invoice: § 11 (1) no. 3 UStG — supplier name and address, recipient name and address, supplier VAT ID, issue date, sequential invoice number, quantity and description of the goods or services, net amount per tax rate, tax rate, tax amount; the recipient's VAT ID when the gross total exceeds EUR 10,000 (§ 11 (1) no. 3 lit. b).
  - Small invoice: § 11 (6) UStG, gross total up to EUR 400 — supplier name and address, issue date, quantity and description, gross amount, tax rate.
  - The two amounts are constants in one place, `MandatoryFieldsRule.SmallInvoiceLimit` (400.00) and `MandatoryFieldsRule.RecipientVatIdLimit` (10,000.00), each with a comment citing its paragraph.
- **Presence.** A value is present when `Extracted<T>.HasValue`; a string must in addition not be empty or whitespace-only. Only presence is checked — amounts are the arithmetic rules' concern (ADR 0004), VAT IDs the identifier rules' (ADR 0005), quotes a later rule's.
- **Mapping to the model**, in the order missing fields are reported:

  | Requirement | Full | Small | Present when | Path when missing |
  |---|---|---|---|---|
  | supplier name and address | yes | yes | `Supplier.Name`, `Supplier.Address` | `Supplier.Name`, `Supplier.Address` |
  | recipient name and address | yes | — | `Recipient.Name`, `Recipient.Address` | `Recipient.Name`, `Recipient.Address` |
  | supplier VAT ID | yes | — | `Supplier.VatId` | `Supplier.VatId` |
  | recipient VAT ID | gross > 10,000.00 | — | `Recipient.VatId` | `Recipient.VatId` |
  | invoice date | yes | yes | `IssueDate` | `IssueDate` |
  | sequential invoice number | yes | — | `Number` (presence only) | `Number` |
  | quantity and description | yes | yes | `LineItems` not empty, every line has `Description`, and `Quantity` or (amendment of 2026-12-01) a `NetAmount` | `LineItems` (empty list); `LineItems[n].Quantity` (no quantity and no net amount), `LineItems[n].Description` |
  | net amount per tax rate, tax rate, tax amount | yes | — | `TaxBreakdown` not empty, every tax line has `Net`, `Rate`, `Tax` | `TaxBreakdown` (empty list); `TaxBreakdown[n].Net`, `TaxBreakdown[n].Rate`, `TaxBreakdown[n].Tax` |
  | tax rate | — | yes | any `TaxBreakdown[i].Rate` or `LineItems[i].TaxRate` | `TaxRate` |
  | gross amount | — | yes | `GrossTotal` | `GrossTotal` |

  Line and tax-line indices `n` are 1-based, as in ADR 0004; lines are reported in list order, within a line in the order shown. The small-invoice tax rate can sit on either list, so it has no path of its own in the model; it is reported as the fixed name `TaxRate` (`MandatoryFieldsRule.TaxRateField`). `GrossTotal` is listed for completeness: a small invoice is only recognised by a present gross total, so it never appears as missing in practice.
- **Order of checks and which list applies.**
  1. **Currency.** `Currency` present (not empty or whitespace) and, after trimming, neither `EUR` (case-insensitive) nor `€` nor one of the EUR currency names `Euro`, `Euros` (case-insensitive; amended by ADR 0007, amendment of 2026-12-01) → `NotApplicable`, reason `Thresholds are in EUR; currency <value> not checked.` No field list is checked. A missing currency is treated as EUR, and the reason of the `Pass` or `Fail` says `currency missing, treated as EUR`.
  2. **Gross total.** `GrossTotal` > 400.00 → full invoice; ≤ 400.00 → small invoice; > 10,000.00 → the recipient VAT ID is required as well. Comparisons are on `decimal`, exact: 400.00 is small, 400.01 is full; 10,000.00 does not require the recipient VAT ID, 10,000.01 does.
  3. **Gross total missing** → the full-invoice list (the stricter one), and the reason says `gross total missing, checked as full invoice`. The recipient VAT ID is **not** required: the EUR 10,000 threshold cannot be shown to be exceeded, and requiring it would fail invoices that lawfully lack it.
- **One result** (ADR 0003):
  - one or more requirements missing → `Fail`; `Field` is the first missing path in table order;
  - nothing missing → `Pass`; `Field` is null;
  - not applicable (currency) → `NotApplicable`; `Field` is null.
- **Reason format.** `<invoice type> (<notes>): missing: <paths>.` or `<invoice type> (<notes>): all mandatory fields present.`, where the invoice type is `full invoice` or `small invoice` and the notes, separated by `; `, are the gross total (`gross total 1200.00`) or `gross total missing, checked as full invoice`, then `recipient VAT ID required` when it applies, then `currency missing, treated as EUR` when it applies, then (amendment of 2026-12-01) one `quantity not printed on line <n>, accepted as a service with description and amount` per line accepted without a quantity, in line order, on `Pass` and `Fail` alike. Example: `full invoice (gross total 12000.00; recipient VAT ID required): missing: Supplier.VatId, LineItems[2].Quantity.` Amounts use `CultureInfo.InvariantCulture` and two decimals. Besides the field paths and the fixed note texts, the reason contains only the gross total (two decimals, invariant culture), the 1-based numbers of lines accepted without a quantity and, for a `NotApplicable` result, the currency.

## Amendment of 2026-12-01: a line without a printed quantity (#40)

**Context.** § 11 (1) UStG asks for the quantity and customary name of **goods**, but only for the kind and scope of a **service**. A flat fee, a fixed-price service or a subscription is often printed as one line with a description and a price and no quantity. Requiring a quantity on every line failed such correct invoices with `missing: LineItems[n].Quantity`.

**Decision.**
- In `MandatoryFieldsRule.RequireLineItems`, a line item without `Quantity` is accepted when it has a `Description` (not empty or whitespace-only) **and** a `NetAmount` (`HasValue`). Both lists, full and small, use the same line check.
- A line without `Quantity` that also lacks the net amount or the description is still reported `LineItems[n].Quantity`; the description stays mandatory on every line and is reported `LineItems[n].Description` as before.
- Every accepted line adds the note `quantity not printed on line <n>, accepted as a service with description and amount` (`<n>` 1-based) to the notes in the reason, after the gross-total, recipient-VAT-ID and currency notes, in line order. The note appears whenever the acceptance applied, on `Pass` and on `Fail`. Example: `full invoice (gross total 1200.00; quantity not printed on line 1, accepted as a service with description and amount): all mandatory fields present.`
- `line-item-amount` (ADR 0004) already treats a line without a quantity as not checkable; it is unchanged.

**Limit.** Code cannot tell a goods line from a service line, so a goods line without a quantity is accepted too. The note makes every such acceptance visible on the result page, so the user can see which lines were accepted on this ground.

**Alternatives.**
- Keep requiring a quantity on every line: fails correct service invoices. Rejected.
- Infer a quantity of 1: invents a value the invoice does not show, against ADR 0007. Rejected.
- Tell goods from services by the description: needs the meaning of the text, which a deterministic rule does not have. Out of scope.
- Accept a line without quantity on the description alone: a line without an amount says nothing about the scope of the service. Rejected.

## Alternatives

- One result per missing field: breaks the one-result-per-rule contract of ADR 0003. Rejected.
- Missing gross total → small invoice, or `NotApplicable`: the first would let an invoice without a gross total pass with five fields, the second would say nothing about an invoice that is likely incomplete. The stricter list with an explicit note is the safe choice.
- Missing gross total → also require the recipient VAT ID: would fail every invoice whose gross total the model did not read. Rejected; the reason names the missing gross total instead.
- Convert other currencies to EUR for the thresholds: needs an exchange rate and date, i.e. I/O and a second source of truth. Out of scope; `NotApplicable` names the currency.
- Report the small-invoice tax rate as `LineItems[1].TaxRate` or `TaxBreakdown[1].Rate`: either would suggest one specific place is required when both are accepted. A fixed name is clearer.
- Check the invoice number sequence: needs more than one invoice. Presence only.

## Consequences

Requirements of § 11 UStG that the model (ADR 0003) cannot represent, and that this rule therefore does not check:

- the date of supply or the service period;
- the notes required for reverse charge and intra-Community supplies (the tax exemption note has a model field since the amendment of 2026-12-01 below; only its presence is checked);
- that the invoice number forms a sequence across invoices;
- the special rules for credit notes, invoices of other countries, and invoices in another currency.

Adding any of them needs a model field first (a separate issue) and a change of this ADR. A change of either threshold is a change of the constants and of this ADR. Registering the rule in a running `RuleSet` is not part of this decision (issue #9).

## Amendment of 2026-12-01: tax exemption note (#42)

**Context.** § 11 (1) UStG asks a VAT-exempt invoice for a note that the supply is exempt in place of the tax amount. The model now has a field for it, `TaxExemptionNote` (ADR 0003, amendment of 2026-12-01). Without this amendment a correct exempt invoice fails with `missing: TaxBreakdown`, or `missing: TaxRate` on a small invoice.

**Decision.**
- When `TaxExemptionNote` is present (not empty or whitespace) **and** `TaxBreakdown` is empty, `TaxBreakdown` is not required on the full-invoice list, and the small-invoice `TaxRate` requirement is met.
- The reason says so: the note `tax exemption note instead of tax breakdown` is added to the bracketed notes, after the gross-total, recipient-VAT-ID, currency and line-without-quantity notes, on `Pass` and `Fail` alike. The text after the bracket is unchanged, so a `Pass` still ends in `all mandatory fields present.` Example: `full invoice (gross total 500.00; tax exemption note instead of tax breakdown): all mandatory fields present.`
- A present note beside a non-empty tax breakdown changes nothing: the tax lines are checked as before, and no note is added.
- Every other requirement stays. In particular a full invoice still requires `Supplier.VatId`; rules for exempt suppliers without a VAT ID are out of scope.
- **Presence only.** Whether the cited exemption applies, or whether its legal reference is right, is not judged, like every legal judgement in this rule. The note's text is confirmed only by `source-quote` (ADR 0007).

**Alternatives.**
- Require the note in addition to an empty breakdown only on the full list: a small invoice of an exempt supplier would still fail on `TaxRate`. Rejected.
- Accept the note beside a non-empty breakdown: an invoice that prints tax lines would get its incomplete tax lines excused by a sentence. Rejected.
- Match the note text against a list of legal references: a legal judgement in code, and a list that would never be complete. Out of scope.

**Consequences.** The rule reads `TaxExemptionNote`. Reverse-charge and intra-Community notes remain unchecked.
