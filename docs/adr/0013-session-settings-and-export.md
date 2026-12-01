# ADR 0013: Session settings and export

Status: accepted · Date: 2026-11-30 · Issue: #12

Amended by: `docs/adr/0016-base-url-shape.md` (#30): the form also rejects a base URL with a query or fragment; the saving rule below is kept, and a kept configured URL with a query fails at call time.

Amended: 2026-12-01 (#49) — the downloads carry the status `Unplaced` and an `unplaced` array per rule result. See "Amendment of 2026-12-01: unplaced values in the downloads" below.

Amended: 2026-12-01 (#54) — the CSV `section` column comes from `ValueSections.TitleOf(path)` (formerly `ResultModel.SectionTitle(path)`), still the one classification the result page groups by; the output is unchanged. See ADR 0019 (`docs/adr/0019-typed-field-path.md`).

## Context

The model endpoint is set by configuration only (ADR 0009). The user must see which endpoint is in use and be able to point the tool at another one without editing files, and the checked values must be usable outside the tool. Four things have to be decided: how a change made in the UI reaches the next model call and how it is undone, how the API key is handled on a page that edits it, what the two download formats look like byte for byte, and how a CSV opened in a spreadsheet tool is kept from running cell content as a formula.

## Decision

### Session override

`SessionModelOptionsProvider` (`src/InvoiceCheck/Extraction/ModelOptions.cs`) replaces `ConfiguredModelOptionsProvider` as the singleton `IModelOptionsProvider` registered by `ModelClientSetup.AddModelClient`; the same instance is registered under its own type for the Settings page.

- `Current` is the session override when one is set, otherwise `IOptionsMonitor<ModelOptions>.CurrentValue`.
- `SetOverride(options)` stores a **copy** (`ModelOptions.Copy()`); the configured instance is never mutated. `Reset()` drops the override, so the next call reads the configuration as it is at that moment, a reload of `appsettings.json` included.
- The override lives in memory for the lifetime of the process. The app has one user (ADR 0010), so one process-wide override is the session. Nothing is written to `appsettings.json` or any other file; a restart returns to the configuration.

`OpenAiCompatibleClient` already reads `Current` on every call (ADR 0009), so a saved change is used by the next call without a restart.

Alternatives: writing the change to `appsettings.json` (out of scope; a UI that edits files next to the executable can fail on read-only installs and leaves a key on disk); a per-browser session cookie (the app is single-user and loopback-only, a cookie adds state without a second user to separate); mutating the `IOptionsMonitor` value in place (reset could not restore it, and a reload would silently overwrite the user's change).

### Settings page

`/Settings` (`Pages/Settings.cshtml`, `Pages/Settings.cshtml.cs`) shows the options in effect — whether they come from the configuration or the session, base URL, model, temperature, timeout — and `API key: set` or `API key: not set`. It names the full path of `appsettings.json` next to the executable (`AppContext.BaseDirectory`) and the five `INVOICECHECK_MODEL__*` variables, and says that changes on the page are kept in memory only.

The form is antiforgery-protected (every Razor Pages POST). Validation, all fields at once, a message per field:

| Field | Rule |
|---|---|
| Base URL | absolute `http` or `https` URI (`Uri.TryCreate`, `UriKind.Absolute`), trimmed; **no user info** (`user:pass@`); **no query or fragment** (`?` or `#`, since ADR 0016; user info is reported first) |
| Model | free text, trimmed (an empty model is reported at call time, ADR 0009) |
| Temperature | `double.TryParse` with `NumberStyles.AllowDecimalPoint` and the invariant culture, 0–2 inclusive (`0,5` is rejected, so the meaning never depends on the browser's culture) |
| Timeout | `int.TryParse` with `NumberStyles.None`, 1–600 inclusive |

Invalid input re-renders the form with HTTP 400 and the messages, keeps what was typed (except the key, and a base URL is shown as `scheme://host[:port]/path`, without its user info and query, see §Credentials in the base URL), and changes nothing. A valid save sets the override and re-renders the page with `Settings saved for this session. They are not written to disk.` `?handler=Reset` drops the override.

**Test connection** (`?handler=Test`) calls `IModelClient.CompleteJsonAsync` with a fixed minimal prompt and the schema `{"type":"object","properties":{"ok":{"type":"boolean"}},"required":["ok"],"additionalProperties":false}`, using the options in effect. Success shows `Connection works.`; a `ModelCallException` or `ModelConfigurationException` shows its message (ADR 0009 keeps both free of the key and the response body).

### API key handling

- The key is never rendered: the page shows only set / not set. The key input is a plain `<input type="password" value="">`, written by hand without a tag helper or model binding, so not even a posted key is echoed on an invalid re-render.
- An empty key field keeps the current key; a new value replaces it; the `Clear API key` checkbox removes it.
- The key is not part of a `CheckReport`, so it cannot appear in a download.
- No log line contains it (ADR 0009). The tests run the whole app with a sentinel key and a log provider that captures every category at `Trace`, and assert the sentinel is absent from the page after GET, save, invalid re-render and both connection-test outcomes, from both downloads and from every log line.

### Credentials in the base URL

A base URL with user info is rejected by the form, so credentials typed into the UI never become the endpoint. A base URL from `appsettings.json` or an environment variable is not validated by the form and can still carry user info. For that case the client's `Debug` log line no longer writes the endpoint as is: `OpenAiCompatibleClient.LoggableEndpoint` keeps scheme, host, port (only when it is not the scheme's default) and path only (`Uri.GetComponents(Scheme | Host | Port | Path)`); user info, query and fragment are dropped. The request itself still goes to the configured URI unchanged.

The Settings page uses the same redaction (operator decision on #12): it never shows the user info or the query of a base URL. `SettingsModel.DisplayBaseUrl` renders the base URL in effect, and the re-rendered input of an invalid save, as `scheme://host[:port]/path` by calling `LoggableEndpoint`; there is no second copy of the redaction. Saving rule: when the posted base URL equals the redacted display of the current one, the current URL is kept, including the user info or query the page did not show. So a save that changes only the model, temperature, timeout or key never drops or overwrites a configured URL that carries credentials. A base URL the user edits replaces the current one and goes through the form validation (no user info; since ADR 0016 no query or fragment either). Amendment (ADR 0016): the rule is kept for a configured URL with a query; such a URL fails at call time with `Model:BaseUrl must not contain a query or fragment ('?' or '#')`, which never repeats the URL, so **Test connection** shows the problem without showing the query. Alternatives: showing the configured URL as is (puts a credential into the page and makes it impossible to save other fields, because the form rejects the pre-filled user info); a separate hidden field carrying the original (would put the credential into the page source).

### Downloads

`GET /Result/{id}?handler=Json` and `?handler=Csv` (`Pages/Result.cshtml.cs`) read the report from `ReportStore` (ADR 0012). An unknown, dropped or malformed id returns a plain HTTP 404 (`NotFound()`), unlike the result page itself, which renders a message. File names are `invoice-check-<id>.json` / `.csv` with the store id; the invoice number is never part of a file name. `ReportExporter` (`src/InvoiceCheck/Application/ReportExporter.cs`) writes both.

**JSON.** The body is exactly `CheckReportJson.Serialize(report)` (ADR 0011) encoded as UTF-8 **without** BOM, content type `application/json`. There is no second serializer and no re-shaping: every value is the string the report holds, already formatted with the invariant culture.

**CSV.** RFC 4180, UTF-8 **with** BOM (written explicitly before the body), content type `text/csv; charset=utf-8`.

- Header `section,field,value,source quote,status,reason`; one record per `CheckReport.Values` entry in report order; every record, the last one included, ends with CRLF. An `Unreadable` report has the header only.
- `section` is `ValueSections.TitleOf(path)` (`ResultModel.SectionTitle(path)` before #54, see ADR 0019), the same classification the result page groups by (no second copy of the path rules). In report order (`Number`, `IssueDate`, `Supplier.*`, …, `Currency`, …) the column is not monotonic; that is expected.
- `value` and `source quote` are written as the report holds them; `null` (a `Missing` value) is an empty cell. Numbers and dates therefore appear exactly as formatted in the report (`1234.56`, `-12.50`, `2026-11-30`); the current culture is never consulted.
- `status` is the label from `StatusPresentation` (`Pass`, `Fail`, `Not checked`, `Missing`); `reason` joins the value's reasons with ` | `.
- Quoting: a field containing `,`, `"`, CR or LF is enclosed in `"`, with `"` doubled.

**Formula-injection guard.** Applied to every cell (section, field, value, quote, status, reason) before quoting: a cell whose first character is `=`, `+`, `-`, `@`, tab or CR gets a leading `'`, so spreadsheet tools show it as text instead of evaluating it. Exempt is a cell that parses **completely** as a decimal with `decimal.TryParse(cell, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _)`: an optional sign, digits, an optional decimal point. So `-12.50` and `+3` stay numbers, while `-x`, `=SUM(A1)`, `-12.50 EUR`, `-1,234.50` and `-1e5` are guarded. The style was chosen narrower than `NumberStyles.Number`, which would also accept surrounding whitespace (a tab-led cell would then escape the guard) and thousands separators; none of those occur in a report value, which is formatted without them.

Alternatives: `;` as separator with the culture's decimal comma (ties the file to one locale; the operator decision on #12 is `,` with invariant numbers so separator and decimal mark never collide); guarding every cell starting with `-` (would turn negative amounts into text); no guard (a quote copied from an invoice could run as a formula when the file is opened).

## Consequences

- A change on the Settings page takes effect on the next model call and is gone after a restart or `Reset to configuration`. The page states both.
- The key can be entered and removed but never read back through the UI, a download or the log.
- A base URL with user info from configuration still works for the request but is logged without it; the form does not accept one at all.
- The JSON download is byte-identical to the report's definition of equality (ADR 0011), so two downloads of the same check can be compared with `cmp`.
- The CSV opens in spreadsheet tools with the right encoding and columns in any locale; a text cell that looks like a formula shows a leading `'`.
- New styling (form fields, field errors, success message, button rows) is in `wwwroot/css/app.css` with tokens only (ADR 0010).

## Amendment of 2026-12-01: unplaced values in the downloads (#49)

**Decision.** The JSON download writes a value with status `Unplaced` as `"status":"Unplaced"` and gives every rule result a new array `"unplaced"` after `"fields"`, empty when the rule reports no unplaced path (ADR 0003 and ADR 0011, amendments of 2026-12-01). The CSV `status` column shows the label `Line not confirmed` from `StatusPresentation`; the `reason` column holds `source-quote: quote not on the line of item <i>`.

**Consequences.** A JSON consumer that reads rule results by property order sees one more property; JSON downloads of the same check stay byte-identical to each other.
