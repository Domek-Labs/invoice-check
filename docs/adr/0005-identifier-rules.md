# ADR 0005: Identifier rules — VAT ID check digit and IBAN checksum

Status: accepted · Date: 2026-11-30 · Issue: #4

## Context

VAT IDs and IBANs are the values a model most easily mistypes or invents, and both carry a checksum that code can verify exactly. Two rules need one shared answer to: how an extracted value is normalised before the check, what counts as missing, which countries are checked how far, how the supplier's and the recipient's value combine into the one result a rule returns (ADR 0003), and what the reason may say.

## Decision

- **Rules** (`src/InvoiceCheck/Validation/Rules/`), one class per rule implementing `IValidationRule`, ids fixed as constants in `RuleIds.cs`:

  | Id | Class | Checks | `Field` of a Fail |
  |---|---|---|---|
  | `vat-id` | `VatIdRule` | Austrian check digit; format of other EU VAT IDs | `Supplier.VatId` / `Recipient.VatId` |
  | `iban` | `IbanRule` | ISO 13616 mod-97; length per EU/EEA country | `Supplier.Iban` / `Recipient.Iban` |

  Both rules read only `Extracted<string?>.Value` of supplier and recipient; the source quote is not used.
- **Normalisation** (`IdentifierCheck.cs`, internal, shared by both rules): a null, empty or whitespace-only value is missing. Otherwise all whitespace (`char.IsWhiteSpace`, which includes the non-breaking space) and the characters `-` and `.` are removed and letters are upper-cased with the invariant culture. A value that is empty after this (e.g. ` - `) is missing as well: nothing remains to check.
- **VAT ID outcome per party**, on the normalised value:

  | Value | Outcome | Detail in the reason |
  |---|---|---|
  | `ATU` + 8 digits, check digit correct | pass | `AT check digit correct` |
  | `ATU` + 8 digits, check digit wrong | fail | `check digit wrong` |
  | `AT` followed by anything else (`AT` without `U`, wrong length, a letter among the digits) | fail | `does not match the AT format (ATU and 8 digits)` |
  | prefix of another EU member state, pattern matches | pass | `<cc> format checked only` |
  | prefix of another EU member state, pattern does not match | fail | `does not match the <cc> format` |
  | two letters that are not an EU member state prefix | not applicable | `VAT ID format of <cc> not checked` |
  | first two characters are not both letters A–Z | fail | `no country prefix` |
  | missing | — | `missing` |

  The Austrian check digit, from the 7 digits after `ATU`: digits at positions 1, 3, 5, 7 count as they are; digits at positions 2, 4, 6 are doubled and their cross sum counts; the check digit is `(10 - (sum + 4) mod 10) mod 10` and must equal the eighth digit.
- **Edge prefixes.** `EL` is the prefix for Greece, as printed on invoices. `GR` is not a VAT ID prefix, so a value starting with `GR` is not applicable (`VAT ID format of GR not checked`), not a Greek VAT ID with a wrong prefix. `XI` (Northern Ireland) is not an EU member state prefix and is not applicable as well. `AT` without `U` has a member-state prefix and fails the Austrian pattern; it is not a missing prefix.
- **IBAN outcome per party**, on the normalised value, checked in this order:
  1. two letters, two digits, then letters and digits only — otherwise fail (`not an IBAN (...)`);
  2. length 15–34 — otherwise fail (`length <n> outside 15 to 34`);
  3. country in the EU/EEA table — length must match (`length <n> wrong for <cc> (expected <m>)`), then mod-97 (`checksum wrong`); pass detail `checksum and length correct`;
  4. any other country code — mod-97 only; pass detail `checksum correct, length not checked for <cc>`.

  Mod-97: the first four characters move to the end, letters become 10–35, and the number modulo 97 must be 1.
- **Two parties, one result** (`IdentifierCheck.Combine`):
  - any party fails → `Fail`; the reason lists every failing party (`Recipient.VatId: check digit wrong.`), `Field` names the first failing one, supplier before recipient; passing parties are not mentioned;
  - otherwise at least one party passed → `Pass`; the reason lists every party with its detail, including `missing` and not-applicable ones; `Field` is null;
  - otherwise (every party missing or not applicable) → `NotApplicable`; the reason lists every party; `Field` is null.
- **Reasons** are English, built from fixed text, the party path, the country code and lengths; they do not depend on the current culture. A reason never contains the raw extracted value or the source quote. The normalised identifier could be repeated, but the rules do not do it: the field path already says which value is meant.
- **Country tables.** The member-state VAT ID formats in `VatIdRule` follow the VAT number structure list the European Commission publishes for its VAT number validation service (EU-27; Austria by check digit, the other 26 by pattern). The IBAN lengths in `IbanRule` follow the IBAN registry of the ISO 13616 registration authority, for the EU-27 plus Iceland, Liechtenstein and Norway.

## Alternatives

- Check digits for every member state: about 26 different algorithms, each a source of false failures on an invoice tool's main path. Out of scope; format only, and the reason says so.
- Treat `GR` as Greece: Greek VAT IDs are printed with `EL`; accepting `GR` would hide an extraction error. A value with `GR` is not applicable, so it is neither confirmed nor reported as wrong.
- Check `XI` like a member state: Northern Ireland is not a member state; the issue's outcome table makes a non-member-state prefix not applicable.
- `NotApplicable` for a value without any letter prefix: a VAT ID always starts with a prefix, so a value without one is a wrong value, not an unknown country. Rejected.
- Reject IBANs of countries outside the table: the registry lists more countries than the table, and an unknown code still has a checkable mod-97. Pass on mod-97 and say the length was not checked.
- One result per party: breaks the one-result-per-rule contract of ADR 0003. Rejected.
- Repeat the identifier in the reason: allowed, but adds nothing to the field path and puts an identifier into every log of results. Not done.

## Consequences

- No online validity check (EU lookup service or any other network call): a VAT ID with a correct check digit or format may still be unassigned or belong to someone else. Rules do no I/O (ADR 0003).
- National BBAN check digits, BIC, and whether an IBAN's country matches the supplier's country are not checked.
- A member-state VAT ID format change, or a new IBAN length, is a change of the tables in code and of this ADR.
- Registering the rules in a running `RuleSet` is not part of this decision (issue #9).
