# ADR 0012: Upload and result view

Status: accepted · Date: 2026-11-30 · Issue: #11

Amended: 2026-12-01 (#42) — `TaxExemptionNote` is grouped with the totals on the result page and in the CSV export. See the totals list under "Result page" below.

Amended: 2026-12-01 (#49) — a value with status `Unplaced` is shown as `Line not confirmed`, styled like an unchecked value. See "Amendment of 2026-12-01: `Line not confirmed`" below.

Amended: 2026-12-01 (#55) — the page and the reader share one PDF header check (`%PDF-` at byte 0), and the upload is held in memory once. See the PDF check under "Upload: one PDF, at most 10 MB" below and ADR 0008, "Amendment of 2026-12-01: one PDF header check (#55)".

## Context

The pipeline (ADR 0011) turns a PDF into a `CheckReport`, but nothing in the UI reaches it yet. The user should drop one PDF and see at a glance which values hold and which do not, with the evidence next to each value. Four things have to be decided: what the upload accepts and how its limits are enforced, where a report lives between the upload and the result page, how every status is shown so that an unconfirmed value never looks like a confirmed one, and what the user sees when something goes wrong.

## Decision

### Upload: one PDF, at most 10 MB

`POST /` (`Pages/Index.cshtml.cs`, antiforgery-protected as every Razor Pages POST, `multipart/form-data`, field `file`) accepts one file.

- **Size.** The handler rejects `file.Length > 10 × 1024 × 1024` (`IndexModel.MaxFileBytes`) with HTTP 400 and `The file is larger than 10 MB.` The check is on the server; the browser's `accept` attribute is only a convenience.
- **Server limits as a guard.** `FormOptions.MultipartBodyLengthLimit` and Kestrel's `MaxRequestBodySize` are set in `Program.cs` to 10 MB plus 1 MB headroom (`IndexModel.RequestLimitBytes`). A limit of exactly 10 MB would reject the 10 MB file itself, because the multipart framing and the antiforgery field come on top. With the headroom, a 10 MB file and a 10 MB + 1 byte file both reach the handler and its exact check, and a request far beyond that is cut off by the server (HTTP 413 from Kestrel) before it is buffered. That cut-off is outside the tested messages: the in-memory test server does not enforce Kestrel's `MaxRequestBodySize`, so it is recorded here and not tested in-process. Only the upload accepts a body of any size, so the global Kestrel limit costs nothing elsewhere.
- **PDF check.** A file is a PDF when its first bytes are `%PDF-`. File name and content type are not trusted: a text file named `.pdf` is rejected, a PDF named `.txt` is accepted. An empty or missing file and a non-PDF re-render the start page with HTTP 400 and `Please upload a PDF file.` *Amended (#55):* the page and the reader use the one check `PdfTextReader.StartsWithPdfHeader` (ADR 0008, amendment of 2026-12-01, one PDF header check); the reader no longer searches the first 1,024 bytes. The page keeps its own early HTTP 400 and message. The upload is read into memory once and handed to the service without a further copy.

### Report store: in memory, at most 20, random ids

`ReportStore` (`src/InvoiceCheck/Application/ReportStore.cs`, singleton) keeps the `CheckReport` under a random `Guid` and the browser is redirected (302) to `/Result/{id}`. At most 20 reports are kept; adding the 21st drops the oldest. Nothing is written to disk, and a restart forgets every report. The store keeps the `CheckReport` itself, not its JSON, so the downloads (#12) serialise it with `CheckReportJson` when asked.

`GET /Result/{id}` with an unknown, dropped or malformed id answers HTTP 404 with the page `This result is no longer available. Please upload the file again.`

Alternatives: keeping reports in the session or a cookie (too large, and a cookie travels with every request); writing them to a temporary directory (leaves invoice data on disk, needs cleanup); an unbounded dictionary (grows for as long as the app runs). A bound of 20 covers a working session of one user on one machine.

### Result page

`Pages/Result.cshtml` shows

- the overall status badge (`Valid`, `Not valid`, `Unreadable`);
- for a checked report, one table per section of `CheckReport.Values`, grouped by path in `ResultModel.Group`: parties (`Supplier.*`, `Recipient.*`), header (`Number`, `IssueDate`, `Currency`), line items (`LineItems[*]`), totals (`TaxBreakdown[*]`, `NetTotal`, `TaxTotal`, `GrossTotal`, and `TaxExemptionNote` since the amendment of 2026-12-01, #42; ADR 0003). A path that fits none lands in "Other values", so no value is ever dropped. Columns: field, value (as formatted in the report, invariant culture), source quote, status, reasons (`ValueVerdict.Reasons` joined with `; `, empty for `Pass` and `Missing`);
- the rule results in report order with rule id, status and reason;
- for an `Unreadable` report, the reason instead of any table.

Tables have column and row headers. The page uses a wider main column (`site-main-wide`, set through `ViewData["WideMain"]` in the shared layout) so five columns stay readable on a laptop screen; narrower screens scroll the table horizontally.

### One status mapping

`StatusPresentation` (`src/InvoiceCheck/Web/StatusPresentation.cs`) is the only place that turns a status into a label and a CSS class; no view picks a class itself, the start-page legend included.

| Type | Value | Label | Class |
|---|---|---|---|
| `ValueStatus` | `Pass` | `Pass` | `status-pass` |
| `ValueStatus` | `Fail` | `Fail` | `status-fail` |
| `ValueStatus` | `Unchecked` | `Not checked` | `status-unchecked` |
| `ValueStatus` | `Missing` | `Missing` | `status-missing` |
| `RuleStatus` | `Pass` / `Fail` / `NotApplicable` | `Pass` / `Fail` / `Not applicable` | `status-pass` / `status-fail` / `status-na` |
| `ReportStatus` | `Valid` / `NotValid` / `Unreadable` | `Valid` / `Not valid` / `Unreadable` | `status-pass` / `status-fail` / `status-unchecked` |

Only a positive verdict uses `status-pass`. This carries the leading decision — the model never has the last word — into the UI: a value whose quote was not checked is shown as `Not checked` in its own colour, never in the pass style. Every status is text first; the colour repeats it. `status-unchecked` and `status-missing` have their own colour tokens in both token blocks of `app.css` (ADR 0010). A status without an entry throws `ArgumentOutOfRangeException`, and a test enumerates the three enums, so a status added later cannot render without a label.

### Errors: fixed messages, never a stack trace

A failed check re-renders the start page with HTTP 200, the form and one message:

| Exception | Message |
|---|---|
| `InvoiceReadException`, `NoTextLayerException` (ADR 0008) | the exception's message, which is fixed and user-facing |
| `ModelConfigurationException` (ADR 0009) | `The model endpoint is not configured correctly: <message>. Open Settings.` plus a link to `/Settings` |
| `ModelCallException` (ADR 0009) | `The model could not be reached: <message>` |
| anything else | `Something went wrong while checking this invoice.`; the exception is logged |

The configuration message names the key (`Model:BaseUrl is not set`) and never a value, so no secret reaches the page. The settings page is #12; until it exists, the link in the message and in the header leads to a 404. Cancellation of the request is not turned into a message. The developer exception page is on only in the `Development` environment (the ASP.NET Core default); the tests host the app in `Production` and assert that no error response contains a stack frame or an exception type name.

## Consequences

- One PDF per upload; several files, drag-and-drop of folders, progress display and keeping results across restarts are out of scope.
- A result link stops working after 20 further uploads or a restart; the 404 page says so and points back to the upload.
- A file of up to 10 MB is held in memory once during a check: the page reads the upload into one array and the reader uses that array without a copy (amended by #55; before #55 it was held twice, the upload buffer and the reader's copy). That is acceptable for one user on one machine.
- The pages that read reports later (#12) read `ReportStore`; a status shown anywhere goes through `StatusPresentation`.

## Amendment of 2026-12-01: `Line not confirmed` (#49)

**Decision.** `StatusPresentation` maps `ValueStatus.Unplaced` (ADR 0011, amendment of 2026-12-01) to the label `Line not confirmed` and the existing class `status-unchecked`; no new CSS class or colour. The start-page legend gets one entry: `Line not confirmed` — "The quote was found and matches, but it is not printed on the line of its item. Check that the number belongs to this item."

**Why the unchecked class.** The value is not positively placed, so it must not use `status-pass` (only a positive verdict does); it is not a failure either. `status-unchecked` already means "look at this yourself", and the label says what exactly.

**Consequences.** The status test enumerates five value statuses; the legend test covers the new entry.
