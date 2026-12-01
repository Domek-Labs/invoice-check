# invoice-check

Reads an invoice, lets a language model extract the fields, and verifies every value with deterministic code before showing it as valid.

Status: in development.

**Contents:** [What it does](#what-it-does) · [How it works](#how-it-works) · [Rules](#rules) · [Configuration](#configuration) · [Running the app](#running-the-app) · [Building](#building) · [Tests](#tests) · [Limits](#limits) · [Decision records](#decision-records) · [For contributors](#for-contributors--ai-agents)

## What it does

You start one program on your own computer. A browser tab opens on a local page where you upload a PDF invoice. The program reads the invoice's text, asks a language model of your choice for the fields — supplier, recipient, number, date, line items, tax lines, totals — and then checks every value the model returned with ordinary code: does the value really appear in the invoice, do the numbers add up, are the VAT IDs and IBANs well-formed, are the fields the Austrian VAT Act requires present?

The result page shows each value with the passage it was taken from and one of five verdicts: **Pass**, **Fail**, **Line not confirmed**, **Not checked** or **Missing**. The whole report can be downloaded as JSON or CSV.

The model can be any OpenAI-compatible chat completions endpoint — on your own hardware or a cloud API. Nothing leaves your machine except the request to the endpoint you configure; if that endpoint runs locally, nothing leaves your machine at all.

## How it works

### The model proposes, code decides

A language model is good at finding fields in text laid out in many different ways, but it can misread, mix up fields or invent a value. So the model's answer is treated as a proposal, never as a result:

- Every value the model returns must come with a **quote**: the passage of the invoice text it was taken from, copied verbatim.
- Deterministic rules then check the proposal against the invoice text. A value whose quote does not appear in the invoice is treated as invented. A value that cannot be derived from its quote fails. Totals are recomputed, identifiers are checked, mandatory fields are counted.
- **No value is shown as `Pass` unless a rule positively checked it.** The model never has the last word.

This is what makes the output reproducible and auditable: the same PDF with the same model answer always gives the same report, byte for byte, and every verdict names the rule and the reason behind it. Decision: [ADR 0007](docs/adr/0007-model-proposes-code-decides.md).

### The pipeline

`InvoiceCheckService.CheckAsync(Stream pdf, CancellationToken)` (`src/InvoiceCheck/Application/`) runs the whole pipeline:

1. **Read the PDF.** `PdfTextReader` reads the text of the PDF (see [Reading PDF invoices](#reading-pdf-invoices)).
2. **Ask the model.** `InvoiceExtractor` sends the system prompt (`src/InvoiceCheck/Extraction/Prompts/extract-invoice.md`, embedded in the build; the only place the prompt text lives), the invoice text and a JSON schema to the model endpoint. The model returns every field as `{ "value": …, "sourceQuote": … }`, with `null` where the invoice states nothing. The prompt asks for:
   - the shortest verbatim quote that contains the value **as printed** — amounts, quantities, rates and dates are converted only in the value, never in the quote;
   - one line where possible, never more than 3 lines or 160 characters (the limits of checks 4 and 5 of the source-quote rule, filled in from `QuoteScope`);
   - a quote that supports exactly one field and is never a longer passage that also holds other fields' values. Fields of different kinds may share one printing (on an invoice with one line item whose net amount is printed once, on that item's line, the item's net amount and the net total may both quote that line); two values of the same kind (the supplier's and the recipient's name, address, VAT ID or IBAN) never do;
   - a line item's quantity, unit price and net amount from that item's own line, and the unit printed for its quantity (`h`, `pcs`, `month`, `%`) as `unit` (else `null`);
   - each party's values from where they are printed for that party — the supplier's block or footer, the recipient's block — never from the other party's block;
   - the sentence stating that the supply is exempt from VAT, if the invoice prints one, as `taxExemptionNote` (else `null`).

   The source-quote rule still checks every quote; the prompt only makes a failing quote less likely.
3. **Map the answer.** `InvoiceSchema` maps the answer to the domain records. Every property is required: an absent property, an unknown property, a wrong type, a date not in `yyyy-MM-dd` or a number out of range makes the answer **unreadable**. A property that is present with `null` is a missing value; a `null` list is empty.
4. **Check.** Every rule of the default rule set (`DefaultRules.Create()`: the nine rules in `RuleIds.cs`, see [Rules](#rules)) checks the invoice against the text.

A file that cannot be read (`InvoiceReadException`, `NoTextLayerException`) and a failed or misconfigured model call (`ModelCallException`, `ModelConfigurationException`) are raised to the caller, not turned into a report. The upload on the start page runs the pipeline (see [Running the app](#running-the-app)).

Decision: [ADR 0011](docs/adr/0011-extraction-pipeline.md).

### The report

The result is a `CheckReport`:

- **Status** `Valid`, `NotValid` or `Unreadable`.
  - `Unreadable` means nothing was checked; `UnreadableReason` names the first problem as a JSON path and what was expected (`$.issueDate.value: expected a date as yyyy-MM-dd or null`), without any model content.
  - `NotValid` means a rule failed, or a value failed or could not be checked.
  - `Valid` needs both: no failed rule, and every present value `Pass` or `Unplaced` (none `Unchecked`). An `Unplaced` value passed the quote and arithmetic checks; only its line was not confirmed, and the page says so. Decision: [ADR 0011, amendment of 2026-12-01](docs/adr/0011-extraction-pipeline.md).
- **Results**: one per rule, ordered by rule id.
- **Values**: one verdict per field path (`Supplier.Name`, `LineItems[1].NetAmount`, …) with the value, its quote, a status and the reasons. The status is decided in this order, and the first match wins:
  1. `Missing` — no value, or text that is empty or whitespace-only;
  2. `Fail` — a failed rule names the path;
  3. `Unplaced` — the `source-quote` result lists the path in `Unplaced` (check 7 below: the quote was found and matches, but is not on the line of its item); the one reason is `source-quote: quote not on the line of item <i>`. This step reads only the `Unplaced` list, whatever the result's status. It does not make the report `NotValid`. The page and the CSV call this status **`Line not confirmed`**; in the JSON and in the `ValueStatus` enum it is `Unplaced`;
  4. `Unchecked` — the `source-quote` rule did not run to a verdict (it threw or is absent), so no rule could confirm the value and the report is `NotValid`. The page and the CSV call this status **`Not checked`**; in the JSON and in the `ValueStatus` enum it is `Unchecked`;
  5. `Pass` — the quote was found in the text, the value follows from it, and no rule failed it.

Money is shown with at least two decimals, quantities and rates as extracted, never rounded. The report contains no timestamps, random ids or machine data: the same PDF with the same model answer gives byte-identical `CheckReportJson.Serialize` output, and that byte equality is how two reports are compared.

### Domain model and rule contract

- `src/InvoiceCheck/Domain/` holds the invoice records (`Invoice`, `Party`, `LineItem`, `TaxLine`). Every extracted value is an `Extracted<T>`: the value (or `null` when missing) and the quote from the invoice text it came from. Optional fields default to `Extracted<T>.Missing`; money and rates are `decimal`, a tax rate is a percentage (`19` = 19 %).
- The fields, in walk order (the order of the JSON schema, the report and the source-quote rule): `Number`, `IssueDate`, `Supplier` and `Recipient` (`Name`, `Address`, `VatId`, `Iban`), `Currency`, `TaxExemptionNote`, `LineItems` (`Description`, `Quantity`, `Unit`, `UnitPrice`, `NetAmount`, `TaxRate`), `TaxBreakdown` (`Rate`, `Net`, `Tax`), `NetTotal`, `TaxTotal`, `GrossTotal`. `TaxExemptionNote` is the sentence that states the supply is exempt from VAT, as printed (`This supply is exempt from VAT under § 6 UStG.`); only its presence counts, whether the exemption applies is not judged. The result page and the CSV show it under "Totals". Decision: [ADR 0003, amendment of 2026-12-01](docs/adr/0003-invoice-model-and-rule-contract.md), [ADR 0007, amendment of 2026-12-01](docs/adr/0007-model-proposes-code-decides.md). `Unit` is the unit printed for a line item's quantity (`h`, `pcs`, `month`, `%`), a text value quoted like every other; the result page, the JSON and the CSV show it under "Line items", after `Quantity`. Decision: [ADR 0003, amendment of 2026-12-01 (unit)](docs/adr/0003-invoice-model-and-rule-contract.md).
- `src/InvoiceCheck/Validation/` holds the rule contract: a rule implements `IValidationRule` (`Id`, `Check(Invoice, string sourceText)`) and returns a `RuleResult` (`Pass`, `Fail` or `NotApplicable` with an English reason). Rules hold no state and read no configuration. `RuleSet` runs every rule once and returns the results ordered by rule id; null rules, empty and duplicate ids are rejected. A rule returns a result under its own id; a test checks that for every rule. Decision: [ADR 0003, amendment of 2026-12-01 (smaller rule contract)](docs/adr/0003-invoice-model-and-rule-contract.md).
- A rule that throws becomes a `Fail` with the fixed reason `The rule could not be completed (internal error).` — the result page and the export never show the exception type or message; the exception is logged at `Error` with the rule id. Decision: [ADR 0015](docs/adr/0015-rule-error-reason.md).
- A result names the field it is about in `Field`, and every field it concerns in `Fields` (empty by default; when not empty, `Fields[0]` equals `Field`). Rules that can name several fields — `line-item-amount`, `tax-per-rate`, `vat-id`, `iban`, `mandatory-fields`, `source-quote` — list every offending path in `Fields` on `Fail`; the single-field rules `net-total`, `tax-total` and `gross-total` set only `Field`, so a consumer falls back to `Field` when `Fields` is empty.
- A result may also list paths in `Unplaced` (empty by default): values the rule found and matched but could not place on their item's line. They do not fail and never appear in `Fields`; only `source-quote` sets it. Decision: [ADR 0003, amendment of 2026-12-01 (unplaced)](docs/adr/0003-invoice-model-and-rule-contract.md).

Decisions: [ADR 0003](docs/adr/0003-invoice-model-and-rule-contract.md); `Fields`: [ADR 0007](docs/adr/0007-model-proposes-code-decides.md).

### Reading PDF invoices

`PdfTextReader` (`src/InvoiceCheck/Extraction/PdfTextReader.cs`) reads the text of a PDF invoice with the PdfPig library (Apache-2.0). Per page, words are grouped into lines by baseline (within 1.0 point), lines run top to bottom and words left to right separated by one space; lines are joined by `\n` and pages by a single `\f`, with no trailing separator. The same file always gives the same text, independent of culture or machine.

**PDFs need a text layer. Scanned invoices are not supported:** a PDF with fewer than 20 non-whitespace characters raises `NoTextLayerException` (`This PDF has no text layer. Scanned invoices are not supported.`). An empty, corrupt or non-PDF file (one that does not start with `%PDF-`, the same check the upload uses) raises `InvoiceReadException` (`This file could not be read as a PDF.`), and a password-protected PDF raises it with `This PDF is password-protected.`; `NoTextLayerException` is an `InvoiceReadException`. The upload shows these messages on the start page.

Decision: [ADR 0008](docs/adr/0008-pdf-text-reading.md).

## Rules

The default rule set holds nine rules, one class each in `src/InvoiceCheck/Validation/Rules/`. Their ids are the constants in `RuleIds.cs` and the sort order of the results.

| Id | Checks | Details |
|---|---|---|
| `line-item-amount` | per line: quantity × unit price = net amount (quantity / 100 × unit price for a `%` unit) | [Arithmetic](#arithmetic-rules) |
| `tax-per-rate` | per tax line: net × rate / 100 = tax | [Arithmetic](#arithmetic-rules) |
| `net-total` | sum of line net amounts = net total | [Arithmetic](#arithmetic-rules) |
| `tax-total` | sum of tax-line taxes = tax total | [Arithmetic](#arithmetic-rules) |
| `gross-total` | net total + tax total = gross total (net total = gross total for an exempt invoice) | [Arithmetic](#arithmetic-rules) |
| `vat-id` | VAT IDs of supplier and recipient: Austrian check digit, other EU formats | [Identifiers](#identifier-rules) |
| `iban` | IBANs of supplier and recipient: mod-97 checksum and EU/EEA country length | [Identifiers](#identifier-rules) |
| `mandatory-fields` | the fields § 11 of the Austrian VAT Act requires, full or small invoice | [Mandatory fields](#mandatory-fields-rule) |
| `source-quote` | every value carries a quote that occurs in the text, matches the value and supports only its own field | [Source quote](#source-quote-rule) |

### Arithmetic rules

These rules recompute the invoice's numbers instead of trusting the extracted ones. All amounts are `decimal`. The computed value is rounded to two decimals (midpoint away from zero) and may differ from the found value by at most 0.01.

- The per-line rules (`line-item-amount`, `tax-per-rate`) return one result for all lines: `Fail` lists every failing line (1-based), `Pass` counts skipped lines, `NotApplicable` when no line could be checked.
- A missing input makes a totals rule `NotApplicable`; it never counts as zero — with one exception: when the tax total is missing, the tax breakdown is empty and a tax exemption note is present, `gross-total` counts the tax as zero and checks net total = gross total (`Gross total matches net total; no tax (tax exemption note).` or `Gross total: expected 100.00, found 110.00 (no tax: tax exemption note).`). Without the note a missing tax total stays unknown. `tax-total` and `tax-per-rate` stay `NotApplicable` for an exempt invoice. Decision: [ADR 0004, amendment of 2026-12-01](docs/adr/0004-arithmetic-rules.md).
- A line item whose unit, trimmed, is `%` is a percentage line: `line-item-amount` checks quantity / 100 × unit price = net amount (25 % of 12.00 = 3.00), with the same rounding and tolerance, and names a failing one `line 2 (percent): expected 3.00, found 3.10`; `Field` stays `LineItems[2].NetAmount`. Every other unit, and a missing unit, keeps quantity × unit price. Decision: [ADR 0004, amendment of 2026-12-01 (unit)](docs/adr/0004-arithmetic-rules.md).
- Reasons use a dot and two decimals in any culture: `expected 120.00, found 121.00`.

Decision: [ADR 0004](docs/adr/0004-arithmetic-rules.md).

### Identifier rules

`vat-id` and `iban` check the supplier's and the recipient's identifiers. Before the check, whitespace (including non-breaking spaces), `-` and `.` are removed and letters are upper-cased; an empty or whitespace-only value counts as missing.

| Id | Checks |
|---|---|
| `vat-id` | Austrian VAT IDs (`ATU` + 8 digits): the official check digit. VAT IDs of the other EU member states (Greece: `EL`): format only, and the reason says `format checked only`. Another two-letter prefix (e.g. `GR`, `XI` or a non-EU country) is not applicable; a value without a letter prefix fails. |
| `iban` | ISO 13616 mod-97 checksum and length 15–34; for EU/EEA countries also the country's IBAN length. For other country codes the reason says `length not checked`. |

Each rule returns one result for both parties: `Fail` when either value fails (the reason names every failing party, `Field` the first one: `Supplier.VatId`, `Recipient.VatId`, `Supplier.Iban`, `Recipient.Iban`), `Pass` when at least one value passed, `NotApplicable` when no value could be checked. Reasons never contain the extracted value or its quote.

Not checked: whether a VAT ID or IBAN actually exists (no network calls), check digits of other member states' VAT IDs, national account check digits, BIC, and whether the IBAN's country matches the supplier's.

Decision: [ADR 0005](docs/adr/0005-identifier-rules.md).

### Mandatory-fields rule

`mandatory-fields` (`MandatoryFieldsRule.cs`) checks that the invoice contains a value for every field § 11 of the Austrian VAT Act (UStG) requires. It checks presence only: an empty or whitespace-only text counts as missing; whether a value is correct is left to the arithmetic and identifier rules.

- **Full invoice** (gross total above EUR 400.00, or gross total missing): supplier and recipient name and address, supplier VAT ID, issue date, invoice number, description of every line and its quantity (see below for a line without one), and net amount, tax rate and tax amount of every tax line. Above EUR 10,000.00 the recipient VAT ID is required too.
- **Small invoice** (gross total up to EUR 400.00 inclusive): supplier name and address, issue date, description of every line and its quantity (see below for a line without one), a tax rate (on any tax line or line item), and the gross total.
- A currency other than `EUR`, `€`, `Euro` or `Euros` (any case, see [Currencies](#currencies)) makes the rule not applicable (the thresholds are in EUR); a missing currency is treated as EUR and the reason says so. A missing gross total is checked as a full invoice without the recipient VAT ID, and the reason says so.
- A line without a quantity is accepted when it has a description and a net amount: a flat fee or a fixed-price service is often printed without a quantity, and § 11 UStG asks only for the kind and scope of a service. The rule cannot tell goods from services, so every such line is named in the reason, after the other notes: `full invoice (gross total 1200.00; quantity not printed on line 1, accepted as a service with description and amount): all mandatory fields present.` The note appears on `Fail` too. A line without a quantity and without a net amount is still reported as `LineItems[<n>].Quantity` missing. Decision: [ADR 0006, amendment of 2026-12-01](docs/adr/0006-mandatory-fields-austrian-vat.md).

- A VAT-exempt invoice prints a note instead of a tax breakdown. When `TaxExemptionNote` is present and the tax breakdown is empty, the tax breakdown is not required on a full invoice and the tax rate is not required on a small invoice; the reason says so: `full invoice (gross total 500.00; tax exemption note instead of tax breakdown): all mandatory fields present.` A note beside a non-empty tax breakdown changes nothing, and a full invoice still needs the supplier VAT ID. Decision: [ADR 0006, amendment of 2026-12-01](docs/adr/0006-mandatory-fields-austrian-vat.md).

The rule returns one result: `Fail` lists every missing field path in a fixed order (`full invoice (gross total 1200.00): missing: Supplier.VatId, LineItems[2].Quantity.`) and names the first in `Field`; `Pass` names the invoice type that was checked.

Not checked, because the model has no field for it: date of supply or service period, the notes for reverse charge and intra-Community supplies, and the sequence of invoice numbers across invoices. The tax exemption note is checked for presence only.

Decision: [ADR 0006](docs/adr/0006-mandatory-fields-austrian-vat.md).

### Source-quote rule

`source-quote` (`SourceQuoteRule.cs`, which orchestrates the checks; each check lives in its own internal class beside it, [ADR 0014](docs/adr/0014-quote-scope.md)) is where "the model proposes, code decides" is enforced. For each value that is present (a `null`, empty or whitespace-only value counts as missing and is skipped), in a fixed order from `Number` to `GrossTotal`:

1. no quote, or an empty or blank one → `quote missing`;
2. the quote does not occur in the text → `quote not found in document`;
3. the value cannot be derived from the quote → `value does not match its quote`.

For a number, money or date value, check 4 (quote too long, below) runs right after check 2: a quote longer than 160 characters gets `quote too long` and the value is not read from it, so it never gets `value does not match its quote`. Text and identifier values keep the order 1–3, then 4. Decision: [ADR 0014, amendment of 2026-12-01 (length before match)](docs/adr/0014-quote-scope.md).

A quote must also support exactly its own field. A value that passes the three checks above then goes through these (a number, money or date value meets check 4 earlier, see above), and the first that fails gives its one reason:

4. the normalised quote is longer than 160 characters → `quote too long (<n> characters, at most 160)`;
5. no occurrence of the quote lies within 3 lines of the invoice text (lines end at `\r\n`, `\n`, `\r` or a page break `\f`; blank lines count) → `quote spans more than 3 lines`;
   - **5a.** for an address (`Supplier.Address`, `Recipient.Address`) only: a part of the value has no occurrence within the 3 lines starting at the first line of the quote → `address part <n> not found near its quote` (see below);
6. two party values of the same kind — the names, the addresses, the VAT IDs or the IBANs of supplier and recipient — have no pair of non-overlapping occurrences, so one printing confirms both → `quote shared with <other path>` for each; this applies only when the other value passed checks 1–3 and has an occurrence within 3 lines; the same text printed twice is fine; an address that failed check 5a still counts as the other value. Two addresses that both passed check 5a are compared by their found parts, not by their quotes: they are separate when each address has an occurrence of the quote whose parts (first part inside the quote, further parts within its 3 lines) can be chosen so that no part of the one overlaps a part of the other. Two addresses printed side by side and quoted with the same block of lines therefore both pass; one printed address used for both values still fails. An address with one part takes part with its whole quote as its one range: two one-part addresses are compared by their quotes as before, and a one-part address beside an address with several parts is compared against that address's found parts, not its quote. Any pair in which an address already has a reason is compared by its quote as before. Decision: [ADR 0014, amendment of 2026-12-01 (address parts in rule 3)](docs/adr/0014-quote-scope.md);
7. a line item's quantity, unit price or net amount has no occurrence on a line of that item's description → `quote not on the line of item <i>`; this applies only when the description itself passed checks 1–5. A description printed on its own line above its numbers is accepted: an occurrence lying on the line directly after the last line of the description also counts, unless that line holds another extracted item's description (one that passed checks 1–3, with an occurrence within 3 lines). One line only — numbers two lines down (a blank line counts) are not on the item's line. The unit is not part of this check. Check 7 does not fail: such a value is reported as **unplaced** (`Unplaced` in the result, `Line not confirmed` on the page), because its quote was found and matches and the arithmetic rules still check the number; only its position is unconfirmed. A value that another rule fails stays `Fail`. Decisions: [ADR 0014, amendment of 2026-12-01 (description above its numbers)](docs/adr/0014-quote-scope.md), [ADR 0014, amendment of 2026-12-01 (unplaced values)](docs/adr/0014-quote-scope.md).

**Address parts.** Supplier and recipient are often printed side by side, and the PDF text then joins the two columns line by line, so no single passage holds a whole address. An address value is therefore split into parts at line breaks and `,` (each part trimmed, empty parts dropped). For check 3 the quote must contain the first part; check 5a then asks every further part to occur within the 3 lines that start at the first line of an occurrence of the quote (one within 3 lines; a part may itself span lines there). One such occurrence holding all parts is enough. Otherwise `<n>` is the 1-based position of the first failing part for the first such occurrence in the text. The reason names the position, never the part's text. A value with one part is checked as before; a printed separator other than `,` (`1 Sample Street • 1010 Sampletown`) passes because the parts are searched on their own.

Checks 5a, 6 and 7 use only occurrences within 3 lines. Check 7 asks only for one shared line between any occurrence of the value's quote and any occurrence of the description's quote. The limits are constants (`MaxQuoteLength`, `MaxQuoteLines`), not settings, so the same invoice gives the same verdict on every machine.

**How a quote is compared.** Text and quote are normalised alike by `TextNormalizer`: Unicode NFKC, whitespace runs (including line breaks and non-breaking spaces) become one space, dashes and the minus sign become `-`, typographic quotes become straight ones; case is kept. Nothing looser is accepted.

- **Numbers:** every number in the quote is a candidate. German and English formats are both read (`1.234,56`, `1,234.56`, `1 234,56`); a single separator followed by exactly three digits (`1,234`) is read both ways. Space-separated parts such as `2 10,00` are also read joined, at most six parts at a time (`NumbersIn`, `MaxJoinedGroups`), which covers every amount below 10^18. Currency symbols, codes and `%` around a number are ignored. The current culture is never used.
- **Dates:** `d.M.yyyy`, `yyyy-MM-dd` and `d/M/yyyy`.
- **Text:** the value must be contained in the quote; for VAT IDs and IBANs whitespace is ignored on both sides, so an IBAN printed in groups of four matches; an address (`Supplier.Address`, `Recipient.Address`) is matched part by part instead (see Address parts above).
- **Currency:** see [Currencies](#currencies) below; any currency not in its tables must appear literally.

One result: `Fail` lists every offending path with its reason (`Supplier.Iban: quote not found in document; GrossTotal: value does not match its quote`) and fills `Field` and `Fields`; `Pass` says how many values were checked; `NotApplicable` (`no extracted values`) when nothing was extracted. Unplaced paths (check 7) go into `Unplaced` in walk order and are appended to the reason as `unplaced: <path> (quote not on the line of item <i>)`, after the failing paths of a `Fail` (`GrossTotal: quote not found in document; unplaced: LineItems[1].NetAmount (quote not on the line of item 1)`) or after the sentence of a `Pass` (`2 values checked; every quote found in the document and matching its value; unplaced: LineItems[1].NetAmount (quote not on the line of item 1).`).

These checks are textual and cannot bind a value to its field with certainty; see [Limits](#limits) for what still passes.

Decisions: [ADR 0007](docs/adr/0007-model-proposes-code-decides.md), [ADR 0014](docs/adr/0014-quote-scope.md) (quote scope, address parts and the prompt wording).

#### Currencies

The currency value matches its quote when the quote contains the value literally, or when value and quote use any of these forms of the same currency:

| Currency | Symbols and codes (exact) | Names (any case, whole words) |
|---|---|---|
| EUR | `€`, `EUR` | `Euro`, `Euros` |
| USD | `$`, `USD` | `US-Dollar`, `US Dollar`, `US dollars` |
| GBP | `£`, `GBP` | `Pound sterling`, `Pfund Sterling` |
| CHF | `Fr.`, `CHF` | `Swiss franc`, `Swiss francs`, `Schweizer Franken` |

So the value `EUR` matches `€ 120,00` and `Prices in euros`, and the value `Euro` matches `EUR 10,00`. A name counts only as a whole word: `Eurozone pricing` does not confirm EUR. A plain `Dollar`, `Pound` or `Franc` is not accepted, because each names more than one currency. The mandatory-fields rule treats `EUR`, `€`, `Euro` and `Euros` (any case) as EUR. Decision: [ADR 0007, amendment of 2026-12-01](docs/adr/0007-model-proposes-code-decides.md).

## Configuration

### Model endpoint

The fields are extracted by a language model behind any OpenAI-compatible chat completions endpoint — on your own hardware or a cloud API — that supports structured output (`response_format: json_schema`). The endpoint is chosen by configuration only; **no endpoint, model or key ships as a default**.

| Key in `appsettings.json` | Environment variable | Default | Meaning |
|---|---|---|---|
| `Model:BaseUrl` | `INVOICECHECK_MODEL__BASEURL` | empty | Base URL `scheme://host[:port]/path`, without query or fragment (no `?` or `#`); `chat/completions` is joined to the path (with or without a trailing `/`) |
| `Model:Model` | `INVOICECHECK_MODEL__MODEL` | empty | Model name sent in the request |
| `Model:ApiKey` | `INVOICECHECK_MODEL__APIKEY` | empty | Sent as `Authorization: Bearer <key>`; leave empty for endpoints without a key |
| `Model:Temperature` | `INVOICECHECK_MODEL__TEMPERATURE` | `0` | Sampling temperature |
| `Model:TimeoutSeconds` | `INVOICECHECK_MODEL__TIMEOUTSECONDS` | `120` | Seconds before a call fails as a timeout |

`appsettings.json` is read from the folder of the executable (under `dotnet run`, the build output folder), whatever the working directory is. Environment variables with the `INVOICECHECK_` prefix win over it. Example with placeholders (`.test` is a reserved domain, replace it with your endpoint):

```bash
export INVOICECHECK_MODEL__BASEURL=https://llm.test/v1
export INVOICECHECK_MODEL__MODEL=<model-name>
export INVOICECHECK_MODEL__APIKEY=<api-key>   # omit for an endpoint without a key
```

`OpenAiCompatibleClient` (`src/InvoiceCheck/Extraction/`) reads the options on every call, so a change takes effect on the next call.

- **Configuration errors.** An empty or invalid `Model:BaseUrl` or an empty `Model:Model` raises `ModelConfigurationException` naming the key (`Model:BaseUrl is not set`). A base URL with a query or fragment is invalid (`Model:BaseUrl must not contain a query or fragment ('?' or '#')`; the URL itself is not repeated). Decision: [ADR 0016](docs/adr/0016-base-url-shape.md).
- **Call errors.** A failed call raises `ModelCallException` with a short cause — `Model endpoint returned HTTP <code>`, `Model endpoint did not answer within <n> s`, `Model endpoint could not be reached`, `Model endpoint response has no choices[0].message.content`, `Model answer is not valid JSON`; cancelling the call raises `OperationCanceledException`. There are no retries.
- **Secrets stay out of messages.** The API key never appears in a message or a log line, and the response body is never shown. The endpoint is logged at `Debug` with scheme, host, port and path only, so user info in a configured base URL (`https://user:pass@…`) never reaches the log.

Decision: [ADR 0009](docs/adr/0009-model-endpoint-client.md).

### Settings page

**Settings** (`/Settings`, linked in the header of every page) shows the model endpoint in effect: whether it comes from the configuration or from this session, base URL, model, temperature, timeout, and `API key: set` or `API key: not set`. The key itself is never shown, not even after saving. The base URL is shown as `scheme://host[:port]/path`: a user name, password or query in a configured base URL never appears on the page.

- **Change for this session.** Edit base URL, model, temperature, timeout or key and press **Save for this session**; the next model call uses the new values. The base URL must be an absolute `http` or `https` URL without user name or password and without query or fragment, the temperature a number from 0 to 2 with a dot as decimal mark, the timeout 1 to 600 seconds. Invalid input shows a message per field and changes nothing. An empty key field keeps the current key; **Clear API key** removes it.
- **The shown URL keeps the configured one.** Saving with the shown base URL unchanged keeps the configured URL as it is, credentials included; an edited URL replaces it. A configured URL with a query therefore stays invalid after such a save, and **Test connection** reports the `Model:BaseUrl` error. The way out: edit `Model:BaseUrl` in `appsettings.json` (or `INVOICECHECK_MODEL__BASEURL`) and restart, or enter a different URL on the Settings page and save it.
- **Not written to disk.** Changes are kept in memory only and are gone after a restart. **Reset to configuration** drops them at once. To change the endpoint permanently, edit the `Model` section of the `appsettings.json` next to the executable (the page shows its full path) or set the `INVOICECHECK_MODEL__*` variables.
- **Test connection** sends one short request with the settings in effect and shows `Connection works.` or the cause of the failure (`Model endpoint returned HTTP 401`, …).

Decision: [ADR 0013](docs/adr/0013-session-settings-and-export.md).

### Other environment variables

| Environment variable | Meaning |
|---|---|
| `INVOICECHECK_NO_BROWSER=1` | Do not open a browser; only log the URL (also `true`). For servers, CI and scripts. |
| `INVOICECHECK_LIVE=1` | Tests only: switches on the optional live repeatability test (see [Tests](#tests)). |
| `NAME_DENYLIST` | Development only: path of the deny-list for `scripts/check-names.sh` (see [Tests](#tests)). |

## Running the app

Prerequisites: .NET SDK 10.0 (pinned in `global.json`) with the ASP.NET Core runtime — or a single-file executable from [Building](#building), which needs no .NET.

```bash
dotnet run --project src/InvoiceCheck
```

**Local only.** The app listens on the loopback interface only, on a port the operating system picks at each start (`http://127.0.0.1:0`), so several copies can run at once and nothing is reachable from other machines. After start it logs `Listening on http://127.0.0.1:<port>/` and opens that URL in the default browser (`cmd /c start` on Windows, `open` on macOS, `xdg-open` on Linux). If the browser cannot be opened, the log says so and names the URL to open by hand; the app keeps running. `ASPNETCORE_URLS`, `--urls` and `Kestrel:Endpoints` settings are ignored: the binding cannot be widened to other interfaces, and there is no HTTPS (the traffic stays on the machine). Only requests whose `Host` header is `127.0.0.1` or `localhost` (any port) are accepted (`AllowedHosts` in `appsettings.json`); any other host name gets HTTP 400 before a page runs, so a web page that points its own host name at the loopback address (DNS rebinding) cannot use the app.

To stop the app, press **Quit** at the bottom of any page (the page then says the tab can be closed), or press Ctrl+C in the terminal.

Decision: [ADR 0010](docs/adr/0010-local-hosting-and-single-stylesheet.md).

### Checking an invoice

On the start page, choose **one PDF of at most 10 MB** and press **Check invoice**. The app reads the text, asks the configured model endpoint for the fields, checks every value and opens the result page `/Result/<id>`.

- **What is accepted.** A file counts as a PDF when it starts with `%PDF-`; its name and type are not trusted. A missing file or anything else gets `Please upload a PDF file.`, a file over 10 MB (10 × 1024 × 1024 bytes) gets `The file is larger than 10 MB.`, both with HTTP 400. The server cuts off requests well beyond 10 MB before reading them.
- **The result page** shows the overall status (`Valid`, `Not valid`, `Unreadable`), a table per section — parties, header, line items, totals — with field, value, source quote, status and reasons, and the result of every rule with its reason. For `Unreadable`, only the reason is shown. Every status is written out, the colour only repeats it:

  | Status | Meaning |
  |---|---|
  | `Pass` | The value was checked against the invoice text and holds. |
  | `Fail` | A rule checked the value and it does not hold; the reasons column says why. |
  | `Line not confirmed` | The quote was found and matches, but it is not printed on the line of its item. Check that the number belongs to this item. |
  | `Not checked` | No rule could confirm the value: the source-quote check did not run to a verdict. Treat it as unverified. |
  | `Missing` | The invoice states no value for this field. |
  | `Not applicable` | A rule could not be applied to this invoice. |

- **Results are kept in memory only**: the last 20 per running app, nothing on disk. An older result link or one from before a restart shows `This result is no longer available. Please upload the file again.` (HTTP 404).
- **Errors** appear above the form as a short message, never as a stack trace: the reader's message for a file without a text layer or an unreadable PDF, `The model endpoint is not configured correctly: <key and problem>. Open Settings.`, `The model could not be reached: <cause>`, or `Something went wrong while checking this invoice.` (the details go to the log). A configuration error links to the Settings page.

Decision: [ADR 0012](docs/adr/0012-upload-and-result-view.md).

### Downloads

The result page offers **Download JSON** and **Download CSV** (`/Result/<id>?handler=Json` / `?handler=Csv`, file names `invoice-check-<id>.json` / `.csv`; an unknown id gives HTTP 404).

- **JSON**: the full report exactly as `CheckReportJson.Serialize` writes it, UTF-8 without BOM, `application/json`. The same check gives the same bytes. A value's `status` is the enum name (`Pass`, `Fail`, `Missing`, `Unchecked`, `Unplaced`); every rule result carries an `unplaced` array after `fields`, empty when nothing is unplaced.
- **CSV**: one row per value with the columns `section,field,value,source quote,status,reason`; RFC 4180 with `,` as separator, CRLF line ends, UTF-8 with BOM so spreadsheet tools detect the encoding. Values appear exactly as in the report, with a dot as decimal mark in every locale (`1234.56`); a missing value is an empty cell; status is `Pass`, `Fail`, `Line not confirmed`, `Not checked` or `Missing`; several reasons are joined with ` | `. A field containing `,`, `"` or a line break is quoted. A cell starting with `=`, `+`, `-`, `@`, tab or carriage return gets a leading `'` so it is not run as a formula — except a plain number such as `-12.50`, which stays a number. An unreadable report gives the header row only.

Neither download contains the API key.

Decision: [ADR 0013](docs/adr/0013-session-settings-and-export.md).

## Building

Prerequisites: .NET SDK 10.0 (pinned in `global.json`) with the ASP.NET Core runtime.

```bash
dotnet build --nologo -warnaserror
scripts/check-styles.sh
scripts/run-tests.sh
scripts/check-names.sh
scripts/check-language.sh
```

The stack is fixed to C# on .NET 10: `Directory.Build.props` sets the target framework and compiler strictness for every project, `Directory.Build.targets` fails the build if a project overrides it, and `scripts/check-language.sh` rejects files in any other language. Decision: [ADR 0001](docs/adr/0001-pinned-stack-csharp-dotnet10.md).

### Single-file executables

```bash
scripts/publish.sh                # linux-x64 and win-x64
scripts/publish.sh osx-arm64      # only on request; unsigned, not tested
```

`scripts/publish.sh [<rid>...]` builds a self-contained single-file executable per runtime identifier into `dist/<rid>/`: `dist/linux-x64/InvoiceCheck` and `dist/win-x64/InvoiceCheck.exe`. The target machine needs no .NET. Each folder holds exactly the executable and `appsettings.json`; the stylesheet is embedded. Copy the folder and start the executable (double click, or from a terminal). An unknown runtime identifier is rejected with exit 2; a failing publish stops the script with its exit code. `dist/` is git-ignored.

The executable reads `appsettings.json` from its own folder, whatever the working directory is, and runs in the `Production` environment. Configure the model endpoint there or with the `INVOICECHECK_MODEL__*` variables (see [Configuration](#configuration)). For a start without a browser, for example to check the build:

```bash
INVOICECHECK_NO_BROWSER=1 dist/linux-x64/InvoiceCheck
```

The Windows executable is cross-built on Linux and was not started on the build machine. No build is code-signed, so Windows SmartScreen and macOS Gatekeeper warn on the first start.

Decision: [ADR 0017](docs/adr/0017-single-file-packaging.md).

### One stylesheet

`src/InvoiceCheck/wwwroot/css/app.css` defines all styling. It is embedded in the assembly and served from there as `/css/app.css`, so a change needs a rebuild to show up, also under `dotnet run`. Every page depends on it: the shared layout (`Pages/Shared/_Layout.cshtml`) links it, and every page uses that layout. The file starts with the design tokens, custom properties for every colour, length, font size, radius and the status colours (pass, fail, not applicable, not checked, missing). They sit between `/* tokens:start */` and `/* tokens:end */`, once for the light scheme and once for the dark scheme (`prefers-color-scheme`). The rules below the tokens use only `var(--…)`. To change the look, change a token. Changing `--color-accent`, for example, changes the links, buttons, card border and focus ring on every page.

`scripts/check-styles.sh [<root>]` enforces this. It walks every file on disk under `src/` (skipping `bin/` and `obj/`) and fails on:

1. a `style=` attribute or `<style>` tag in `*.cshtml`, `*.razor`, `*.html`;
2. any other `*.css` file;
3. `Layout = null` outside `_Layout.cshtml`;
4. a stylesheet `<link>` to anything but `/css/app.css`;
5. `@import` in `app.css`;
6. in `app.css` outside the token blocks, a colour literal (`#hex`, `rgb(`, `rgba(`, `hsl(`, `hsla(`, `hwb(`, `lab(`, `lch(`, `oklab(`, `oklch(`, and the named colours `white`, `black`, `red`, `green`, `blue`, `gray`, `grey`, `orange`, `yellow`, `purple`, `pink`, `brown`) or a `px`, `rem`, `em` or `pt` length in a property value. Comments, selectors and `@media` conditions are not inspected. `transparent`, `currentColor`, `inherit`, `none`, `%`, `vh`, `vw`, `fr`, `ch` and unitless numbers are allowed.

It prints `<file>:<line>: rule <n>: …` per hit and exits 1 on any hit, 0 on none, and 2 when `app.css` is missing (the check did not run). Not checked: styling set from JavaScript or C#, and SVG presentation attributes. The check runs in CI and in `smoke_test`.

Decision: [ADR 0010](docs/adr/0010-local-hosting-and-single-stylesheet.md).

## Tests

### Running the tests

`scripts/run-tests.sh [--junit <path>]` is the single command for running the tests, locally and in CI. It runs `dotnet test --nologo` for the solution and:

- always writes a JUnit XML report — to `<path>` when `--junit` is given, otherwise to a temporary file whose path it prints;
- adds a `file` attribute to every `<testcase>` in the report: the repo-relative path of the `.cs` file under `tests/` that declares the test class. A test whose class cannot be located keeps no `file` attribute, and the script prints a warning naming it;
- ends its output with three summary lines read from the report: `# tests <n>`, `# pass <n>`, `# fail <n>`. A skipped test (the live test below) counts in `# tests` but in neither `# pass` nor `# fail`, so `# pass` + `# fail` can be smaller than `# tests`;
- exits with the exit code of `dotnet test` (non-zero when a test or the build fails). A report that cannot be written or read is a non-zero exit with a message.

The tests are xUnit tests in `tests/InvoiceCheck.Tests`. Every invoice in them is invented (`tests/InvoiceCheck.Tests/Fixtures`), and no test in the default run calls a model: extraction is tested against a fake client that returns recorded answers. Tests never open a browser.

Decision: [ADR 0002](docs/adr/0002-test-entry-point-and-ci.md).

### Optional live repeatability test

The unit tests prove that the code is deterministic. They cannot show whether your model gives the same answer twice. The live test measures that against your configured endpoint:

```bash
export INVOICECHECK_MODEL__BASEURL=https://llm.test/v1
export INVOICECHECK_MODEL__MODEL=<model-name>
INVOICECHECK_LIVE=1 dotnet test --nologo --filter Category=Live --logger "console;verbosity=detailed"
```

- It checks the synthetic sample invoice (`SampleInvoice.Pdf()`) ten times through the real pipeline and asserts that the ten serialised reports are **byte-identical**. On a difference it names the first differing run and the first differing JSON path (`Run 4 differs from run 1 at $.values[12].sourceQuote.`), never the model's answer.
- For every run it prints the report status and the count per value status (`Run 1: status Valid; values: Pass 27, Fail 0, Missing 1, Unchecked (Not checked) 0, Unplaced (Line not confirmed) 0`), so a stable but poor result is visible too. The command passes `--logger "console;verbosity=detailed"` because xUnit shows test output only on failure at default verbosity.
- The endpoint comes from the `INVOICECHECK_MODEL__*` environment variables only; `appsettings.json` is not read. With `INVOICECHECK_LIVE=1` but no base URL or model, the test fails with the message naming the missing key (`Model:BaseUrl is not set`).
- Without `INVOICECHECK_LIVE` set to exactly `1`, the test is skipped: `dotnet test --nologo` and `scripts/run-tests.sh` report it as skipped and make no network call. It never runs in CI.

A pass holds for that endpoint and model only. Decision: [ADR 0018](docs/adr/0018-live-repeatability-test.md).

### Continuous integration and local checks

`.github/workflows/ci.yml` runs on every pull request to `dev` and `main` and on every push to `dev`: one job on `ubuntu-latest` with the .NET SDK from `global.json`, running `dotnet build --nologo -warnaserror`, `scripts/check-styles.sh`, `scripts/run-tests.sh` and `scripts/check-language.sh`.

`scripts/check-names.sh` does not run in CI. Its deny-list is kept outside the repository by design (`$NAME_DENYLIST`, default `~/.config/invoice-check/denylist`), so CI has nothing to check against; the name check stays a local gate, run by hand and as part of `smoke_test` in `AGENTS.md`. Without the list it exits 3 and says the check did not run; that is not a pass.

## Limits

invoice-check is a careful second pair of eyes, not a guarantee.

- **No OCR.** PDFs need a text layer; scanned invoices are rejected (`NoTextLayerException`).
- **Austrian VAT rules for mandatory fields.** `mandatory-fields` applies § 11 UStG with thresholds in EUR; other currencies make it not applicable, and other countries' rules are not checked. Date of supply or service period, the notes for reverse charge and intra-Community supplies, whether a cited tax exemption applies, and the sequence of invoice numbers are not checked.
- **Identifiers are checked for form, not existence.** No network lookup of VAT IDs or IBANs; check digits of other member states' VAT IDs, national account check digits, BIC and whether the IBAN's country matches the supplier's are not checked.
- **Quotes are matched as text.** The source-quote rule makes a quote short, local and owned by one field, but it cannot know what a field means on the page. These still pass the source-quote rule:
  - a value from the right line but the wrong column (the unit price given as the net amount), or a value cut short (`Sample` from `Sample Supplier Ltd`);
  - other values that are wrong in meaning but present in the text: a value quoted from a short passage that belongs to a field of another kind, a total from the wrong total line, or the two parties' values of one kind swapped, each quoted from the other's line;
  - two printings of the same text count as separate, so an IBAN printed twice may confirm both parties;
  - an address part that also occurs in the other party's column within 3 lines of the quote, when the two addresses are printed side by side (the columns cannot be told apart);
  - a value from another line item, through a 2- or 3-line quote that spans its own line and the other item's line, a short number that matches inside another number on its own line (`1` in `100,00`), or a description quote that occurs on several item lines;
  - a line item's number quoted off its item's line (check 7): it is shown as `Line not confirmed`, never as `Pass`, and a report with such values can still be `Valid`. Its quote and the arithmetic rules confirm it, not its position: on an invoice with several items, a number that equals a number of another item may belong to that item without any rule noticing; the status makes every such case visible;
  - a value from the line directly below its item's description when the item printed there was not extracted, or its description failed checks 1–3 or has no occurrence within 3 lines (that line then counts as the item's numbers line); with that item left out, `net-total` still fails, because the sum of the extracted lines lacks its net amount — unless the net total or a line's net amount is missing (the rule is then not applicable) or the left-out item's net amount is zero;
  - a party value of one kind when the other party's value of that kind is missing, or failed checks 1–3, or has no occurrence within 3 lines (check 6 needs a partner that passed checks 1–3 and has such an occurrence);
  - a misassigned party value whose partner is cut short and also occurs elsewhere, so a non-overlapping pair exists.

  Other rules often still make such a report `NotValid` (line-item arithmetic, mandatory fields), but the last two can end in `Valid`. Closing these needs layout or the meaning of labels, which a check over the text layer does not have. See [ADR 0014](docs/adr/0014-quote-scope.md).
- **The model's answer can vary.** The verdict on a given answer is deterministic; the answer itself depends on your model. The live test measures repeatability for your endpoint; nothing here measures extraction accuracy or compares models.
- **One user, one machine.** No user accounts, no hosting as a public service, results in memory only. No mailbox or folder watching, no export into accounting software.
- **Builds are unsigned and partly untested.** The Windows executable was not started on the build machine; macOS builds are built on request only and not tested.
- **Not legal or tax advice.** A `Valid` report means the rules above found nothing wrong, not that the invoice is correct or that its tax may be deducted.

## Decision records

Every decision behind the behaviour above is recorded under `docs/adr/`:

- [ADR 0001](docs/adr/0001-pinned-stack-csharp-dotnet10.md) — the stack is pinned to C# on .NET 10
- [ADR 0002](docs/adr/0002-test-entry-point-and-ci.md) — one test entry point with a JUnit report, and CI
- [ADR 0003](docs/adr/0003-invoice-model-and-rule-contract.md) — invoice model and rule contract
- [ADR 0004](docs/adr/0004-arithmetic-rules.md) — arithmetic rules
- [ADR 0005](docs/adr/0005-identifier-rules.md) — identifier rules
- [ADR 0006](docs/adr/0006-mandatory-fields-austrian-vat.md) — mandatory fields under the Austrian VAT Act
- [ADR 0007](docs/adr/0007-model-proposes-code-decides.md) — the model proposes, code decides
- [ADR 0008](docs/adr/0008-pdf-text-reading.md) — reading the text of PDF invoices
- [ADR 0009](docs/adr/0009-model-endpoint-client.md) — client for OpenAI-compatible endpoints
- [ADR 0010](docs/adr/0010-local-hosting-and-single-stylesheet.md) — local hosting and a single stylesheet
- [ADR 0011](docs/adr/0011-extraction-pipeline.md) — extraction pipeline and report
- [ADR 0012](docs/adr/0012-upload-and-result-view.md) — upload and result view
- [ADR 0013](docs/adr/0013-session-settings-and-export.md) — session settings and export
- [ADR 0014](docs/adr/0014-quote-scope.md) — quote scope, address parts, and the prompt wording
- [ADR 0015](docs/adr/0015-rule-error-reason.md) — a failing rule shows a fixed reason
- [ADR 0016](docs/adr/0016-base-url-shape.md) — base URL shape
- [ADR 0017](docs/adr/0017-single-file-packaging.md) — single-file packaging
- [ADR 0018](docs/adr/0018-live-repeatability-test.md) — the opt-in live repeatability test
- [ADR 0019](docs/adr/0019-typed-field-path.md) — one typed field path, and dependencies that point inward

## For Contributors / AI Agents

This repo uses `AGENTS.md` as the standards spec for AI-assisted
workflows (`/work-issue`, `/create-issue`). Change conventions
there, not inline in code review.

## License

MIT License, see [`LICENSE`](LICENSE).
