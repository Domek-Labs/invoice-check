# ADR 0018: An opt-in live test measures repeatability

Status: accepted · Date: 2026-11-30 · Issue: #14

Amended: 2026-12-01 (#49) — the per-run summary line also counts `Unplaced (Line not confirmed)` values. See "Amendment of 2026-12-01: unplaced values in the summary line" below.

## Context

The model proposes, code decides (ADR 0007): no value is shown as valid until a deterministic rule has checked it. That makes the verdict on a *given* model answer reproducible — the same PDF with the same answer gives byte-identical `CheckReportJson.Serialize` output (ADR 0011). It says nothing about whether the model gives the same answer twice. The answer is the one input that is not under the code's control, and every unit test replaces it with a recorded one (`FakeModelClient`). The prompt changes of #32 and #14 (ADR 0011 amendment, ADR 0014 amendment) were made to shape that answer; whether a real model follows them, and does so the same way every time, can only be observed against a real endpoint.

A test that calls a real endpoint cannot be part of the default run: it needs an endpoint the repository must not name (no machine-specific defaults), it costs time and, for a cloud endpoint, money, and its outcome depends on something outside the repository.

## Decision

### Opt-in through one variable

`tests/InvoiceCheck.Tests/Live/LiveFactAttribute.cs` is a fact attribute that sets `Skip` in its constructor unless the environment variable `INVOICECHECK_LIVE` is exactly `1` (not `true`, not ` 1`). The skip reason names the variable and the `INVOICECHECK_MODEL__*` variables, never an endpoint, host or model. A default run — `dotnet test --nologo` or `scripts/run-tests.sh` — therefore reports the test as skipped and makes no network call. The JUnit logger writes `<skipped>`, so `scripts/run-tests.sh` counts it in `# tests` and in neither `# pass` nor `# fail` (ADR 0002).

The test class carries `[Trait("Category", "Live")]`, so it can be selected on its own: `INVOICECHECK_LIVE=1 dotnet test --nologo --filter Category=Live --logger "console;verbosity=detailed"`.

### What the test does

`RepeatabilityTests` builds the real pipeline — `PdfTextReader`, `OpenAiCompatibleClient`, `DefaultRules` — with configuration from the environment only: `new ConfigurationBuilder().AddInvoiceCheckEnvironmentVariables()` and `ModelClientSetup.AddModelClient`, nothing else, so `appsettings.json` is not read and the endpoint comes from the `INVOICECHECK_MODEL__*` variables (ADR 0009). With `INVOICECHECK_LIVE=1` but no base URL or model, the first run raises `ModelConfigurationException`, whose message names the key (`Model:BaseUrl is not set`); the test fails with it, never passes silently.

The input is the synthetic sample invoice `SampleInvoice.Pdf()` (`tests/InvoiceCheck.Tests/Fixtures/SampleInvoice.cs`), a complete invoice generated in code. It is checked ten times.

### What counts as identical

The ten `CheckReportJson.Serialize` outputs must be **byte-identical** — the report equality the pipeline already defines (ADR 0011), with nothing looser. `ReportComparison` (`tests/InvoiceCheck.Tests/Live/ReportComparison.cs`) compares each run with run 1. On a difference the failure message names the first differing run and the first JSON path at which it differs, found by walking both documents in order (`Run 4 differs from run 1 at $.values[12].sourceQuote.`); it never prints the model answer or a value.

For every run the test also prints one line with the report status and the count of values per value status — the enum name, with the UI label where it differs: `Run 1: status Valid; values: Pass 27, Fail 0, Missing 1, Unchecked (Not checked) 0, Unplaced (Line not confirmed) 0` (the last count added by the amendment of 2026-12-01 below). A stable but poor result (ten identical `NotValid` reports) is then visible, not hidden behind a green test. The documented command passes `--logger "console;verbosity=detailed"` because xUnit shows test output only on failure at default verbosity.

`ReportComparisonTests` tests the helper with plain facts and recorded answers, without the `Live` trait and without network; they run in every test run and in CI.

### Never in CI

The CI workflow (`.github/workflows/ci.yml`) sets no `INVOICECHECK_LIVE` and no endpoint, so the test is always skipped there. Running it is a manual step by whoever holds an endpoint; the result is recorded in the pull request without naming the endpoint, host or model.

## Alternatives

- **No live test; rely on the fake client.** Proves the code is deterministic but measures nothing about the model. Rejected: the prompt work of #32 and #14 has no other measurement.
- **Exclude the category with a run-settings filter instead of skipping.** The test would vanish from the report instead of showing as skipped, and a plain `dotnet test --filter Category=Live` without the variable would call the network. Rejected; the attribute keeps the switch in one place.
- **Compare rule results or value statuses only, not bytes.** Looser, and a second definition of "the same report" beside ADR 0011. Rejected; the status counts are printed for information, the assertion is byte equality.
- **Run it in CI with a secret endpoint.** Makes CI depend on an outside service and puts an endpoint into the repository's configuration. Rejected (also out of scope for #14).
- **Read `appsettings.json` as well.** A developer's local settings would silently decide what is measured. Rejected; environment only.

## Consequences

- `dotnet test --nologo` and `scripts/run-tests.sh` report one skipped test more; `# pass` + `# fail` is one less than `# tests`.
- Repeatability is measured by hand, per endpoint and model; a result holds for that endpoint and model only.
- A failure names a run and a JSON path; to see the differing values, run the check in the app and compare the JSON downloads.
- `LiveFactAttribute`, `RepeatabilityTests`, `ReportComparison` and `ReportComparisonTests` link this ADR.

## Amendment of 2026-12-01: unplaced values in the summary line (#49)

**Context.** #49 added the value status `Unplaced`, shown as `Line not confirmed` (ADR 0011 and ADR 0012, amendments of 2026-12-01). A summary line without it would not add up to the number of values.

**Decision.** The per-run line counts it after `Unchecked`, in enum order, with its UI label: `Run 1: status Valid; values: Pass 27, Fail 0, Missing 1, Unchecked (Not checked) 0, Unplaced (Line not confirmed) 0`. The assertion is unchanged: byte equality of the ten JSON outputs.

**Consequences.** `ReportComparisonTests` asserts the extended line.
