# invoice-check

Reads an invoice, lets a language model extract the fields, and verifies every value with deterministic code before showing it as valid.

Status: in development.

## Build

Prerequisites: .NET SDK 10.0 (pinned in `global.json`) with the ASP.NET Core runtime.

```bash
dotnet build --nologo -warnaserror
scripts/run-tests.sh
scripts/check-names.sh
scripts/check-language.sh
```

The stack is fixed to C# on .NET 10 (see `docs/adr/0001-pinned-stack-csharp-dotnet10.md`): `Directory.Build.props` sets the target framework and compiler strictness for every project, `Directory.Build.targets` fails the build if a project overrides it, and `scripts/check-language.sh` rejects files in any other language.

## Domain model and rule contract

- `src/InvoiceCheck/Domain/` holds the invoice records (`Invoice`, `Party`, `LineItem`, `TaxLine`). Every extracted value is an `Extracted<T>`: the value (or `null` when missing) and the quote from the invoice text it came from. Optional fields default to `Extracted<T>.Missing`; money and rates are `decimal`, a tax rate is a percentage (`19` = 19 %).
- `src/InvoiceCheck/Validation/` holds the rule contract: a rule implements `IValidationRule` (`Id`, `Description`, `Check(Invoice, string sourceText)`) and returns a `RuleResult` (`Pass`, `Fail` or `NotApplicable` with an English reason). `RuleSet` runs every rule once and returns the results ordered by rule id; duplicate ids are rejected, and a rule that throws becomes a `Fail` naming the exception type.
- A result names the field it is about in `Field`, and every field it concerns in `Fields` (empty by default; when not empty, `Fields[0]` equals `Field`). Rules that can name several fields — `line-item-amount`, `tax-per-rate`, `vat-id`, `iban`, `mandatory-fields`, `source-quote` — list every offending path in `Fields` on `Fail`; the single-field rules `net-total`, `tax-total` and `gross-total` set only `Field`, so a consumer falls back to `Field` when `Fields` is empty.

Decision: `docs/adr/0003-invoice-model-and-rule-contract.md`; `Fields`: `docs/adr/0007-model-proposes-code-decides.md`.

## Arithmetic rules

`src/InvoiceCheck/Validation/Rules/` recomputes the invoice's numbers instead of trusting the extracted ones. Each rule is one class; the ids are constants in `RuleIds.cs`.

| Id | Checks |
|---|---|
| `line-item-amount` | per line: quantity × unit price = net amount |
| `tax-per-rate` | per tax line: net × rate / 100 = tax |
| `net-total` | sum of line net amounts = net total |
| `tax-total` | sum of tax-line taxes = tax total |
| `gross-total` | net total + tax total = gross total |

All amounts are `decimal`. The computed value is rounded to two decimals (midpoint away from zero) and may differ from the found value by at most 0.01. The per-line rules return one result for all lines: `Fail` lists every failing line (1-based), `Pass` counts skipped lines, `NotApplicable` when no line could be checked. A missing input makes a totals rule `NotApplicable`; it never counts as zero. Reasons use a dot and two decimals in any culture: `expected 120.00, found 121.00`. The rules are not yet registered in a running rule set.

Decision: `docs/adr/0004-arithmetic-rules.md`.

## Identifier rules

Two more rules in `src/InvoiceCheck/Validation/Rules/` check the supplier's and the recipient's identifiers. Before the check, whitespace (including non-breaking spaces), `-` and `.` are removed and letters are upper-cased; an empty or whitespace-only value counts as missing.

| Id | Checks |
|---|---|
| `vat-id` | Austrian VAT IDs (`ATU` + 8 digits): the official check digit. VAT IDs of the other EU member states (Greece: `EL`): format only, and the reason says `format checked only`. Another two-letter prefix (e.g. `GR`, `XI` or a non-EU country) is not applicable; a value without a letter prefix fails. |
| `iban` | ISO 13616 mod-97 checksum and length 15–34; for EU/EEA countries also the country's IBAN length. For other country codes the reason says `length not checked`. |

Each rule returns one result for both parties: `Fail` when either value fails (the reason names every failing party, `Field` the first one: `Supplier.VatId`, `Recipient.VatId`, `Supplier.Iban`, `Recipient.Iban`), `Pass` when at least one value passed, `NotApplicable` when no value could be checked. Reasons never contain the extracted value or its quote.

Not checked: whether a VAT ID or IBAN actually exists (no network calls), check digits of other member states' VAT IDs, national account check digits, BIC, and whether the IBAN's country matches the supplier's. The rules are not yet registered in a running rule set.

Decision: `docs/adr/0005-identifier-rules.md`.

## Mandatory-fields rule

The rule `mandatory-fields` (`src/InvoiceCheck/Validation/Rules/MandatoryFieldsRule.cs`) checks that the invoice contains a value for every field § 11 of the Austrian VAT Act (UStG) requires. It checks presence only: an empty or whitespace-only text counts as missing; whether a value is correct is left to the arithmetic and identifier rules.

- **Full invoice** (gross total above EUR 400.00, or gross total missing): supplier and recipient name and address, supplier VAT ID, issue date, invoice number, quantity and description of every line, and net amount, tax rate and tax amount of every tax line. Above EUR 10,000.00 the recipient VAT ID is required too.
- **Small invoice** (gross total up to EUR 400.00 inclusive): supplier name and address, issue date, quantity and description of every line, a tax rate (on any tax line or line item), and the gross total.
- A currency other than `EUR` or `€` makes the rule not applicable (the thresholds are in EUR); a missing currency is treated as EUR and the reason says so. A missing gross total is checked as a full invoice without the recipient VAT ID, and the reason says so.

The rule returns one result: `Fail` lists every missing field path in a fixed order (`full invoice (gross total 1200.00): missing: Supplier.VatId, LineItems[2].Quantity.`) and names the first in `Field`; `Pass` names the invoice type that was checked.

Not checked, because the model has no field for it: date of supply or service period, the notes for reverse charge and tax exemptions, and the sequence of invoice numbers across invoices. This is not legal advice. The rule is not yet registered in a running rule set.

Decision: `docs/adr/0006-mandatory-fields-austrian-vat.md`.

## Source-quote rule

The model proposes, code decides: every extracted value must carry a quote from the invoice text, and the rule `source-quote` (`src/InvoiceCheck/Validation/Rules/SourceQuoteRule.cs`) checks it. For each value that is present (a `null`, empty or whitespace-only value counts as missing and is skipped), in a fixed order from `Number` to `GrossTotal`:

1. no quote, or an empty or blank one → `quote missing`;
2. the quote does not occur in the text → `quote not found in document`;
3. the value cannot be derived from the quote → `value does not match its quote`.

Text and quote are normalised alike by `TextNormalizer` before the comparison: Unicode NFKC, whitespace runs (including line breaks and non-breaking spaces) become one space, dashes and the minus sign become `-`, typographic quotes become straight ones; case is kept. Nothing looser is accepted.

- **Numbers:** every number in the quote is a candidate. German and English formats are both read (`1.234,56`, `1,234.56`, `1 234,56`); a single separator followed by exactly three digits (`1,234`) is read both ways. Currency symbols, codes and `%` around a number are ignored. The current culture is never used.
- **Dates:** `d.M.yyyy`, `yyyy-MM-dd` and `d/M/yyyy`.
- **Text:** the value must be contained in the quote; for VAT IDs and IBANs whitespace is ignored on both sides, so an IBAN printed in groups of four matches.
- **Currency:** a fixed table maps `€`, `$`, `£` and `Fr.` to `EUR`, `USD`, `GBP` and `CHF`, so the value `EUR` matches the quote `€ 120,00`; any other currency must appear literally.

One result: `Fail` lists every offending path with its reason (`Supplier.Iban: quote not found in document; GrossTotal: value does not match its quote`) and fills `Field` and `Fields`; `Pass` says how many values were checked; `NotApplicable` (`no extracted values`) when nothing was extracted. The rule is not yet registered in a running rule set.

Decision: `docs/adr/0007-model-proposes-code-decides.md`.

## Reading PDF invoices

`PdfTextReader` (`src/InvoiceCheck/Extraction/PdfTextReader.cs`) reads the text of a PDF invoice with the PdfPig library (Apache-2.0). Per page, words are grouped into lines by baseline (within 1.0 point), lines run top to bottom and words left to right separated by one space; lines are joined by `\n` and pages by a single `\f`, with no trailing separator. The same file always gives the same text, independent of culture or machine.

**PDFs need a text layer. Scanned invoices are not supported:** a PDF with fewer than 20 non-whitespace characters raises `NoTextLayerException` (`This PDF has no text layer. Scanned invoices are not supported.`). An empty, corrupt or non-PDF file raises `InvoiceReadException` (`This file could not be read as a PDF.`), and a password-protected PDF raises it with `This PDF is password-protected.`; `NoTextLayerException` is an `InvoiceReadException`. The reader is not yet wired into the UI.

Decision: `docs/adr/0008-pdf-text-reading.md`.

## Model endpoint

The fields are extracted by a language model behind any OpenAI-compatible chat completions endpoint — on your own hardware or a cloud API — that supports structured output (`response_format: json_schema`). The endpoint is chosen by configuration only; **no endpoint, model or key ships as a default**.

| Key in `appsettings.json` | Environment variable | Default | Meaning |
|---|---|---|---|
| `Model:BaseUrl` | `INVOICECHECK_MODEL__BASEURL` | empty | Base URL; `chat/completions` is appended (with or without a trailing `/`) |
| `Model:Model` | `INVOICECHECK_MODEL__MODEL` | empty | Model name sent in the request |
| `Model:ApiKey` | `INVOICECHECK_MODEL__APIKEY` | empty | Sent as `Authorization: Bearer <key>`; leave empty for endpoints without a key |
| `Model:Temperature` | `INVOICECHECK_MODEL__TEMPERATURE` | `0` | Sampling temperature |
| `Model:TimeoutSeconds` | `INVOICECHECK_MODEL__TIMEOUTSECONDS` | `120` | Seconds before a call fails as a timeout |

Environment variables win over `appsettings.json`. Example with placeholders (`.test` is a reserved domain, replace it with your endpoint):

```bash
export INVOICECHECK_MODEL__BASEURL=https://llm.test/v1
export INVOICECHECK_MODEL__MODEL=<model-name>
export INVOICECHECK_MODEL__APIKEY=<api-key>   # omit for an endpoint without a key
```

`OpenAiCompatibleClient` (`src/InvoiceCheck/Extraction/`) reads the options on every call, so a change takes effect on the next call. An empty or invalid `Model:BaseUrl` or an empty `Model:Model` raises `ModelConfigurationException` naming the key (`Model:BaseUrl is not set`). A failed call raises `ModelCallException` with a short cause — `Model endpoint returned HTTP <code>`, `Model endpoint did not answer within <n> s`, `Model endpoint could not be reached`, `Model endpoint response has no choices[0].message.content`, `Model answer is not valid JSON`; cancelling the call raises `OperationCanceledException`. The API key never appears in a message or a log line, and the response body is never shown. There are no retries. The client is not yet wired into the UI.

Decision: `docs/adr/0009-model-endpoint-client.md`.

## Tests

`scripts/run-tests.sh [--junit <path>]` is the single command for running the tests, locally and in CI (see `docs/adr/0002-test-entry-point-and-ci.md`). It runs `dotnet test --nologo` for the solution and:

- always writes a JUnit XML report — to `<path>` when `--junit` is given, otherwise to a temporary file whose path it prints;
- adds a `file` attribute to every `<testcase>` in the report: the repo-relative path of the `.cs` file under `tests/` that declares the test class. A test whose class cannot be located keeps no `file` attribute, and the script prints a warning naming it;
- ends its output with three summary lines read from the report: `# tests <n>`, `# pass <n>`, `# fail <n>`. A skipped test (for example the `Category=Live` test) counts in `# tests` but in neither `# pass` nor `# fail`, so `# pass` + `# fail` can be smaller than `# tests`;
- exits with the exit code of `dotnet test` (non-zero when a test or the build fails). A report that cannot be written or read is a non-zero exit with a message.

## Continuous integration

`.github/workflows/ci.yml` runs on every pull request to `dev` and `main` and on every push to `dev`: one job on `ubuntu-latest` with the .NET SDK from `global.json`, running `dotnet build --nologo -warnaserror`, `scripts/run-tests.sh` and `scripts/check-language.sh`.

`scripts/check-names.sh` does not run in CI. Its deny-list is kept outside the repository by design (`$NAME_DENYLIST`, default `~/.config/invoice-check/denylist`), so CI has nothing to check against; the name check stays a local gate, run by hand and as part of `smoke_test` in `AGENTS.md`.

## For Contributors / AI Agents

This repo uses `AGENTS.md` as the standards spec for AI-assisted
workflows (`/work-issue`, `/create-issue`). Change conventions
there, not inline in code review.
