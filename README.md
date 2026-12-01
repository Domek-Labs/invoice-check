# invoice-check

Reads an invoice, lets a language model extract the fields, and verifies every value with deterministic code before showing it as valid.

Status: in development.

## Build

Prerequisites: .NET SDK 10.0 (pinned in `global.json`) with the ASP.NET Core runtime.

```bash
dotnet build --nologo -warnaserror
scripts/check-styles.sh
scripts/run-tests.sh
scripts/check-names.sh
scripts/check-language.sh
```

The stack is fixed to C# on .NET 10 (see `docs/adr/0001-pinned-stack-csharp-dotnet10.md`): `Directory.Build.props` sets the target framework and compiler strictness for every project, `Directory.Build.targets` fails the build if a project overrides it, and `scripts/check-language.sh` rejects files in any other language.

## Running the app

```bash
dotnet run --project src/InvoiceCheck
```

The app listens on the loopback interface only, on a port the operating system picks at each start (`http://127.0.0.1:0`), so several copies can run at once and nothing is reachable from other machines. After start it logs `Listening on http://127.0.0.1:<port>/` and opens that URL in the default browser (`cmd /c start` on Windows, `open` on macOS, `xdg-open` on Linux). If the browser cannot be opened, the log says so and names the URL to open by hand; the app keeps running.

`ASPNETCORE_URLS`, `--urls` and `Kestrel:Endpoints` settings are ignored: the binding cannot be widened to other interfaces, and there is no HTTPS (the traffic stays on the machine).

| Environment variable | Meaning |
|---|---|
| `INVOICECHECK_NO_BROWSER=1` | Do not open a browser; only log the URL (also `true`). For servers, CI and scripts. |

To stop the app, press **Quit** at the bottom of any page (the page then says the tab can be closed), or press Ctrl+C in the terminal.

Decision: `docs/adr/0010-local-hosting-and-single-stylesheet.md`.

## Single-file executables

```bash
scripts/publish.sh                # linux-x64 and win-x64
scripts/publish.sh osx-arm64      # only on request; unsigned, not tested
```

`scripts/publish.sh [<rid>...]` builds a self-contained single-file executable per runtime identifier into `dist/<rid>/`: `dist/linux-x64/InvoiceCheck` and `dist/win-x64/InvoiceCheck.exe`. The target machine needs no .NET. Each folder holds exactly the executable and `appsettings.json`; the stylesheet is embedded. Copy the folder and start the executable (double click, or from a terminal). An unknown runtime identifier is rejected with exit 2; a failing publish stops the script with its exit code. `dist/` is git-ignored.

The executable reads `appsettings.json` from its own folder, whatever the working directory is, and runs in the `Production` environment. Configure the model endpoint there or with the `INVOICECHECK_MODEL__*` variables (see "Model endpoint"). For a start without a browser, for example to check the build:

```bash
INVOICECHECK_NO_BROWSER=1 dist/linux-x64/InvoiceCheck
```

The Windows executable is cross-built on Linux and was not started on the build machine. No build is code-signed, so Windows SmartScreen and macOS Gatekeeper warn on the first start.

Decision: `docs/adr/0017-single-file-packaging.md`.

## One stylesheet

`src/InvoiceCheck/wwwroot/css/app.css` defines all styling. It is embedded in the assembly and served from there as `/css/app.css`, so a change needs a rebuild to show up, also under `dotnet run`. Every page depends on it: the shared layout (`Pages/Shared/_Layout.cshtml`) links it, and every page uses that layout. The file starts with the design tokens, custom properties for every colour, length, font size, radius and the status colours (pass, fail, not applicable, not checked, missing). They sit between `/* tokens:start */` and `/* tokens:end */`, once for the light scheme and once for the dark scheme (`prefers-color-scheme`). The rules below the tokens use only `var(--…)`. To change the look, change a token. Changing `--color-accent`, for example, changes the links, buttons, card border and focus ring on every page.

`scripts/check-styles.sh [<root>]` enforces this. It walks every file on disk under `src/` (skipping `bin/` and `obj/`) and fails on:

1. a `style=` attribute or `<style>` tag in `*.cshtml`, `*.razor`, `*.html`;
2. any other `*.css` file;
3. `Layout = null` outside `_Layout.cshtml`;
4. a stylesheet `<link>` to anything but `/css/app.css`;
5. `@import` in `app.css`;
6. in `app.css` outside the token blocks, a colour literal (`#hex`, `rgb(`, `rgba(`, `hsl(`, `hsla(`, `hwb(`, `lab(`, `lch(`, `oklab(`, `oklch(`, and the named colours `white`, `black`, `red`, `green`, `blue`, `gray`, `grey`, `orange`, `yellow`, `purple`, `pink`, `brown`) or a `px`, `rem`, `em` or `pt` length in a property value. Comments, selectors and `@media` conditions are not inspected. `transparent`, `currentColor`, `inherit`, `none`, `%`, `vh`, `vw`, `fr`, `ch` and unitless numbers are allowed.

It prints `<file>:<line>: rule <n>: …` per hit and exits 1 on any hit, 0 on none, and 2 when `app.css` is missing (the check did not run). Not checked: styling set from JavaScript or C#, and SVG presentation attributes. The check runs in CI and in `smoke_test`.

## Domain model and rule contract

- `src/InvoiceCheck/Domain/` holds the invoice records (`Invoice`, `Party`, `LineItem`, `TaxLine`). Every extracted value is an `Extracted<T>`: the value (or `null` when missing) and the quote from the invoice text it came from. Optional fields default to `Extracted<T>.Missing`; money and rates are `decimal`, a tax rate is a percentage (`19` = 19 %).
- `src/InvoiceCheck/Validation/` holds the rule contract: a rule implements `IValidationRule` (`Id`, `Description`, `Check(Invoice, string sourceText)`) and returns a `RuleResult` (`Pass`, `Fail` or `NotApplicable` with an English reason). `RuleSet` runs every rule once and returns the results ordered by rule id; duplicate ids are rejected, and a rule that throws becomes a `Fail` with the fixed reason `The rule could not be completed (internal error).` — the result page and the export never show the exception type or message; the exception is logged at `Error` with the rule id (decision: `docs/adr/0015-rule-error-reason.md`).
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

All amounts are `decimal`. The computed value is rounded to two decimals (midpoint away from zero) and may differ from the found value by at most 0.01. The per-line rules return one result for all lines: `Fail` lists every failing line (1-based), `Pass` counts skipped lines, `NotApplicable` when no line could be checked. A missing input makes a totals rule `NotApplicable`; it never counts as zero. Reasons use a dot and two decimals in any culture: `expected 120.00, found 121.00`. The rules run in the default rule set (see "Checking one invoice").

Decision: `docs/adr/0004-arithmetic-rules.md`.

## Identifier rules

Two more rules in `src/InvoiceCheck/Validation/Rules/` check the supplier's and the recipient's identifiers. Before the check, whitespace (including non-breaking spaces), `-` and `.` are removed and letters are upper-cased; an empty or whitespace-only value counts as missing.

| Id | Checks |
|---|---|
| `vat-id` | Austrian VAT IDs (`ATU` + 8 digits): the official check digit. VAT IDs of the other EU member states (Greece: `EL`): format only, and the reason says `format checked only`. Another two-letter prefix (e.g. `GR`, `XI` or a non-EU country) is not applicable; a value without a letter prefix fails. |
| `iban` | ISO 13616 mod-97 checksum and length 15–34; for EU/EEA countries also the country's IBAN length. For other country codes the reason says `length not checked`. |

Each rule returns one result for both parties: `Fail` when either value fails (the reason names every failing party, `Field` the first one: `Supplier.VatId`, `Recipient.VatId`, `Supplier.Iban`, `Recipient.Iban`), `Pass` when at least one value passed, `NotApplicable` when no value could be checked. Reasons never contain the extracted value or its quote.

Not checked: whether a VAT ID or IBAN actually exists (no network calls), check digits of other member states' VAT IDs, national account check digits, BIC, and whether the IBAN's country matches the supplier's. Both rules run in the default rule set (see "Checking one invoice").

Decision: `docs/adr/0005-identifier-rules.md`.

## Mandatory-fields rule

The rule `mandatory-fields` (`src/InvoiceCheck/Validation/Rules/MandatoryFieldsRule.cs`) checks that the invoice contains a value for every field § 11 of the Austrian VAT Act (UStG) requires. It checks presence only: an empty or whitespace-only text counts as missing; whether a value is correct is left to the arithmetic and identifier rules.

- **Full invoice** (gross total above EUR 400.00, or gross total missing): supplier and recipient name and address, supplier VAT ID, issue date, invoice number, quantity and description of every line, and net amount, tax rate and tax amount of every tax line. Above EUR 10,000.00 the recipient VAT ID is required too.
- **Small invoice** (gross total up to EUR 400.00 inclusive): supplier name and address, issue date, quantity and description of every line, a tax rate (on any tax line or line item), and the gross total.
- A currency other than `EUR` or `€` makes the rule not applicable (the thresholds are in EUR); a missing currency is treated as EUR and the reason says so. A missing gross total is checked as a full invoice without the recipient VAT ID, and the reason says so.

The rule returns one result: `Fail` lists every missing field path in a fixed order (`full invoice (gross total 1200.00): missing: Supplier.VatId, LineItems[2].Quantity.`) and names the first in `Field`; `Pass` names the invoice type that was checked.

Not checked, because the model has no field for it: date of supply or service period, the notes for reverse charge and tax exemptions, and the sequence of invoice numbers across invoices. This is not legal advice. The rule runs in the default rule set (see "Checking one invoice").

Decision: `docs/adr/0006-mandatory-fields-austrian-vat.md`.

## Source-quote rule

The model proposes, code decides: every extracted value must carry a quote from the invoice text, and the rule `source-quote` (`src/InvoiceCheck/Validation/Rules/SourceQuoteRule.cs`) checks it. For each value that is present (a `null`, empty or whitespace-only value counts as missing and is skipped), in a fixed order from `Number` to `GrossTotal`:

1. no quote, or an empty or blank one → `quote missing`;
2. the quote does not occur in the text → `quote not found in document`;
3. the value cannot be derived from the quote → `value does not match its quote`.

A quote must also support exactly its own field. A value that passes the three checks above then goes through these, and the first that fails gives its one reason:

4. the normalised quote is longer than 160 characters → `quote too long (<n> characters, at most 160)`;
5. no occurrence of the quote lies within 3 lines of the invoice text (lines end at `\r\n`, `\n`, `\r` or a page break `\f`; blank lines count) → `quote spans more than 3 lines`;
6. two party values of the same kind — the names, the addresses, the VAT IDs or the IBANs of supplier and recipient — have no pair of non-overlapping occurrences, so one printing confirms both → `quote shared with <other path>` for each; this applies only when the other value passed checks 1–3 and has an occurrence within 3 lines; the same text printed twice is fine;
7. a line item's quantity, unit price or net amount has no occurrence on a line of that item's description → `quote not on the line of item <i>`; this applies only when the description itself passed checks 1–5.

Checks 6 and 7 use only occurrences within 3 lines. Check 7 asks only for one shared line between any occurrence of the value's quote and any occurrence of the description's quote. These rules are textual and cannot bind a value to its field with certainty; the following still pass the source-quote rule:

- a value from the right line but the wrong column, or a value cut short (`Sample` from `Sample Supplier Ltd`);
- a value from another line item, through a 2- or 3-line quote that spans its own line and the other item's line, a short number that matches inside another number on its own line (`1` in `100,00`), or a description quote that occurs on several item lines;
- a party value of one kind when the other party's value of that kind is missing, or failed checks 1–3, or has no occurrence within 3 lines (check 6 needs a partner that passed checks 1–3 and has such an occurrence);
- a misassigned party value whose partner is cut short and also occurs elsewhere, so a non-overlapping pair exists.

Other rules often still make such a report `NotValid` (line-item arithmetic, mandatory fields), but the last two can end in `Valid`. See `docs/adr/0014-quote-scope.md`.

Text and quote are normalised alike by `TextNormalizer` before the comparison: Unicode NFKC, whitespace runs (including line breaks and non-breaking spaces) become one space, dashes and the minus sign become `-`, typographic quotes become straight ones; case is kept. Nothing looser is accepted.

- **Numbers:** every number in the quote is a candidate. German and English formats are both read (`1.234,56`, `1,234.56`, `1 234,56`); a single separator followed by exactly three digits (`1,234`) is read both ways. Currency symbols, codes and `%` around a number are ignored. The current culture is never used.
- **Dates:** `d.M.yyyy`, `yyyy-MM-dd` and `d/M/yyyy`.
- **Text:** the value must be contained in the quote; for VAT IDs and IBANs whitespace is ignored on both sides, so an IBAN printed in groups of four matches.
- **Currency:** a fixed table maps `€`, `$`, `£` and `Fr.` to `EUR`, `USD`, `GBP` and `CHF`, so the value `EUR` matches the quote `€ 120,00`; any other currency must appear literally.

One result: `Fail` lists every offending path with its reason (`Supplier.Iban: quote not found in document; GrossTotal: value does not match its quote`) and fills `Field` and `Fields`; `Pass` says how many values were checked; `NotApplicable` (`no extracted values`) when nothing was extracted. The rule runs in the default rule set (see "Checking one invoice").

Decision: `docs/adr/0007-model-proposes-code-decides.md`, `docs/adr/0014-quote-scope.md` (quote scope).

## Reading PDF invoices

`PdfTextReader` (`src/InvoiceCheck/Extraction/PdfTextReader.cs`) reads the text of a PDF invoice with the PdfPig library (Apache-2.0). Per page, words are grouped into lines by baseline (within 1.0 point), lines run top to bottom and words left to right separated by one space; lines are joined by `\n` and pages by a single `\f`, with no trailing separator. The same file always gives the same text, independent of culture or machine.

**PDFs need a text layer. Scanned invoices are not supported:** a PDF with fewer than 20 non-whitespace characters raises `NoTextLayerException` (`This PDF has no text layer. Scanned invoices are not supported.`). An empty, corrupt or non-PDF file raises `InvoiceReadException` (`This file could not be read as a PDF.`), and a password-protected PDF raises it with `This PDF is password-protected.`; `NoTextLayerException` is an `InvoiceReadException`. The upload shows these messages on the start page (see "Checking an invoice in the UI").

Decision: `docs/adr/0008-pdf-text-reading.md`.

## Model endpoint

The fields are extracted by a language model behind any OpenAI-compatible chat completions endpoint — on your own hardware or a cloud API — that supports structured output (`response_format: json_schema`). The endpoint is chosen by configuration only; **no endpoint, model or key ships as a default**.

| Key in `appsettings.json` | Environment variable | Default | Meaning |
|---|---|---|---|
| `Model:BaseUrl` | `INVOICECHECK_MODEL__BASEURL` | empty | Base URL `scheme://host[:port]/path`, without query or fragment (no `?` or `#`); `chat/completions` is joined to the path (with or without a trailing `/`) |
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

`OpenAiCompatibleClient` (`src/InvoiceCheck/Extraction/`) reads the options on every call, so a change takes effect on the next call. An empty or invalid `Model:BaseUrl` or an empty `Model:Model` raises `ModelConfigurationException` naming the key (`Model:BaseUrl is not set`). A base URL with a query or fragment is invalid (`Model:BaseUrl must not contain a query or fragment ('?' or '#')`, the URL itself is not repeated); see `docs/adr/0016-base-url-shape.md`. A failed call raises `ModelCallException` with a short cause — `Model endpoint returned HTTP <code>`, `Model endpoint did not answer within <n> s`, `Model endpoint could not be reached`, `Model endpoint response has no choices[0].message.content`, `Model answer is not valid JSON`; cancelling the call raises `OperationCanceledException`. The API key never appears in a message or a log line, and the response body is never shown. The endpoint is logged at `Debug` with scheme, host, port and path only, so user info in a configured base URL (`https://user:pass@…`) never reaches the log. There are no retries. The upload shows these causes on the start page (see "Checking an invoice in the UI").

Decision: `docs/adr/0009-model-endpoint-client.md`.

## Checking one invoice

`InvoiceCheckService.CheckAsync(Stream pdf, CancellationToken)` (`src/InvoiceCheck/Application/`) runs the whole pipeline:

1. `PdfTextReader` reads the text of the PDF.
2. `InvoiceExtractor` sends the system prompt (`src/InvoiceCheck/Extraction/Prompts/extract-invoice.md`, embedded in the build; the only place the prompt text lives), the invoice text and a JSON schema to the model endpoint. The model returns every field as `{ "value": …, "sourceQuote": … }`, with `null` where the invoice states nothing. The prompt asks for the shortest verbatim quote that contains the value — one line where possible, never more than 3 lines or 160 characters (the limits of checks 4 and 5, filled in from `SourceQuoteRule`) — supporting exactly one field: a line item's quantity, unit price and net amount from that item's line, supplier and recipient values from their own blocks. The source-quote rule still checks every quote; the prompt only makes a failing quote less likely.
3. `InvoiceSchema` maps the answer to the domain records. Every property is required: an absent property, an unknown property, a wrong type, a date not in `yyyy-MM-dd` or a number out of range makes the answer **unreadable**. A property that is present with `null` is a missing value; a `null` list is empty.
4. Every rule of the default rule set (`DefaultRules.Create()`: the nine rules in `RuleIds.cs`) checks the invoice against the text.

The result is a `CheckReport`:

- **Status** `Valid`, `NotValid` or `Unreadable`. `Unreadable` means nothing was checked; `UnreadableReason` names the first problem as a JSON path and what was expected (`$.issueDate.value: expected a date as yyyy-MM-dd or null`), without any model content. `NotValid` means a rule failed or a value failed or could not be checked. `Valid` needs both: no failed rule, and every present value positively checked.
- **Results**: one per rule, ordered by rule id.
- **Values**: one verdict per field path (`Supplier.Name`, `LineItems[1].NetAmount`, …) with the value, its quote, a status and the reasons. The status is decided in this order, and the first match wins:
  1. `Missing` — no value, or text that is empty or whitespace-only;
  2. `Fail` — a failed rule names the path;
  3. `Unchecked` — the `source-quote` rule did not run to a verdict (it threw or is absent), so the value cannot be confirmed and the report is `NotValid`;
  4. `Pass` — the quote was found in the text, the value follows from it, and no rule failed it.

The model never has the last word: no value is `Pass` unless the source-quote rule checked it. Money is shown with at least two decimals, quantities and rates as extracted, never rounded. A file that cannot be read (`InvoiceReadException`, `NoTextLayerException`) and a failed or misconfigured model call (`ModelCallException`, `ModelConfigurationException`) are raised to the caller, not turned into a report. The same PDF with the same model answer gives byte-identical `CheckReportJson.Serialize` output. The upload on the start page runs it (see "Checking an invoice in the UI").

Decision: `docs/adr/0011-extraction-pipeline.md`.

## Checking an invoice in the UI

On the start page, choose **one PDF of at most 10 MB** and press **Check invoice**. The app reads the text, asks the configured model endpoint for the fields, checks every value and opens the result page `/Result/<id>`.

- **What is accepted.** A file counts as a PDF when it starts with `%PDF-`; its name and type are not trusted. A missing file or anything else gets `Please upload a PDF file.`, a file over 10 MB (10 × 1024 × 1024 bytes) gets `The file is larger than 10 MB.`, both with HTTP 400. The server cuts off requests well beyond 10 MB before reading them.
- **The result page** shows the overall status (`Valid`, `Not valid`, `Unreadable`), a table per section — parties, header, line items, totals — with field, value, source quote, status and reasons, and the result of every rule with its reason. For `Unreadable`, only the reason is shown. Every status is written out, the colour only repeats it:

  | Status | Meaning |
  |---|---|
  | `Pass` | The value was checked against the invoice text and holds. |
  | `Fail` | A rule checked the value and it does not hold; the reasons column says why. |
  | `Not checked` | The value could not be confirmed against the invoice text (the source-quote check did not run to a verdict). Treat it as unverified. |
  | `Missing` | The invoice states no value for this field. |
  | `Not applicable` | A rule could not be applied to this invoice. |

- **Results are kept in memory only**: the last 20 per running app, nothing on disk. An older result link or one from before a restart shows `This result is no longer available. Please upload the file again.` (HTTP 404).
- **Errors** appear above the form as a short message, never as a stack trace: the reader's message for a file without a text layer or an unreadable PDF, `The model endpoint is not configured correctly: <key and problem>. Open Settings.`, `The model could not be reached: <cause>`, or `Something went wrong while checking this invoice.` (the details go to the log). A configuration error links to the Settings page (see "Settings and downloads").

Decision: `docs/adr/0012-upload-and-result-view.md`.

## Settings and downloads

**Settings** (`/Settings`, linked in the header of every page) shows the model endpoint in effect: whether it comes from the configuration or from this session, base URL, model, temperature, timeout, and `API key: set` or `API key: not set`. The key itself is never shown, not even after saving. The base URL is shown as `scheme://host[:port]/path`: a user name, password or query in a configured base URL never appears on the page. Saving with that shown URL unchanged keeps the configured URL as it is, credentials included; an edited URL replaces it. A configured URL with a query stays invalid after such a save, and **Test connection** reports the `Model:BaseUrl` error.

- **Change for this session.** Edit base URL, model, temperature, timeout or key and press **Save for this session**; the next model call uses the new values. The base URL must be an absolute `http` or `https` URL without user name or password and without query or fragment, the temperature a number from 0 to 2 with a dot as decimal mark, the timeout 1 to 600 seconds. Invalid input shows a message per field and changes nothing. An empty key field keeps the current key; **Clear API key** removes it.
- **Not written to disk.** Changes are kept in memory only and are gone after a restart. **Reset to configuration** drops them at once. To change the endpoint permanently, edit the `Model` section of the `appsettings.json` next to the executable (the page shows its full path) or set the `INVOICECHECK_MODEL__*` variables (see "Model endpoint").
- **Test connection** sends one short request with the settings in effect and shows `Connection works.` or the cause of the failure (`Model endpoint returned HTTP 401`, …).

**Downloads.** The result page offers **Download JSON** and **Download CSV** (`/Result/<id>?handler=Json` / `?handler=Csv`, file names `invoice-check-<id>.json` / `.csv`; an unknown id gives HTTP 404).

- **JSON**: the full report exactly as `CheckReportJson.Serialize` writes it, UTF-8 without BOM, `application/json`. The same check gives the same bytes.
- **CSV**: one row per value with the columns `section,field,value,source quote,status,reason`; RFC 4180 with `,` as separator, CRLF line ends, UTF-8 with BOM so spreadsheet tools detect the encoding. Values appear exactly as in the report, with a dot as decimal mark in every locale (`1234.56`); a missing value is an empty cell; status is `Pass`, `Fail`, `Not checked` or `Missing`; several reasons are joined with ` | `. A field containing `,`, `"` or a line break is quoted. A cell starting with `=`, `+`, `-`, `@`, tab or carriage return gets a leading `'` so it is not run as a formula — except a plain number such as `-12.50`, which stays a number. An unreadable report gives the header row only.

Neither download contains the API key.

Decision: `docs/adr/0013-session-settings-and-export.md`.

## Tests

`scripts/run-tests.sh [--junit <path>]` is the single command for running the tests, locally and in CI (see `docs/adr/0002-test-entry-point-and-ci.md`). It runs `dotnet test --nologo` for the solution and:

- always writes a JUnit XML report — to `<path>` when `--junit` is given, otherwise to a temporary file whose path it prints;
- adds a `file` attribute to every `<testcase>` in the report: the repo-relative path of the `.cs` file under `tests/` that declares the test class. A test whose class cannot be located keeps no `file` attribute, and the script prints a warning naming it;
- ends its output with three summary lines read from the report: `# tests <n>`, `# pass <n>`, `# fail <n>`. A skipped test (for example the `Category=Live` test) counts in `# tests` but in neither `# pass` nor `# fail`, so `# pass` + `# fail` can be smaller than `# tests`;
- exits with the exit code of `dotnet test` (non-zero when a test or the build fails). A report that cannot be written or read is a non-zero exit with a message.

## Continuous integration

`.github/workflows/ci.yml` runs on every pull request to `dev` and `main` and on every push to `dev`: one job on `ubuntu-latest` with the .NET SDK from `global.json`, running `dotnet build --nologo -warnaserror`, `scripts/check-styles.sh`, `scripts/run-tests.sh` and `scripts/check-language.sh`.

`scripts/check-names.sh` does not run in CI. Its deny-list is kept outside the repository by design (`$NAME_DENYLIST`, default `~/.config/invoice-check/denylist`), so CI has nothing to check against; the name check stays a local gate, run by hand and as part of `smoke_test` in `AGENTS.md`.

## For Contributors / AI Agents

This repo uses `AGENTS.md` as the standards spec for AI-assisted
workflows (`/work-issue`, `/create-issue`). Change conventions
there, not inline in code review.
