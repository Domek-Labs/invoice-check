---
work-issue:
  branch_pattern: "feature/<scope>-<issue>"
  default_branch: dev
  pr_base: dev
  commit_format: "conventional"
  syntax_check: "dotnet build --nologo -warnaserror"
  smoke_test: "scripts/check-names.sh && scripts/check-language.sh && scripts/check-styles.sh && scripts/run-tests.sh"
  junit_xml_arg: "--junit {path}"
  deploy_command: ""
  linter: "dotnet format --verify-no-changes"
  docs_command: ""
  code_language: en
  commit_identity:
    name: "Dominik Scheinecker"
    email: "269312923+domek-at@users.noreply.github.com"
  test_globs:
    - "tests/**"
  unit_test:
    command: "scripts/run-tests.sh"
    paths:
      - "tests/**"
  hard_gates:
    - "No direct edits on default_branch"
    - "No new secrets in repo"
    - "no_unconfigured_coauthors"
    - "No names: no customer, company, project, product or person names, and no names of the author's internal tools, servers, hosts, models or infrastructure — in code, docs, test data, commit messages, branch names, issue and PR text. scripts/check-names.sh must pass"
    - "No machine-specific defaults: the model endpoint, model name and API key come only from configuration or environment; the repo ships no host name, IP address, port of a specific machine or model name as a default"
    - "Synthetic test data only: every invoice in tests is invented; no real invoice, supplier, IBAN or VAT ID of a real business"
    - "The model never has the last word: every extracted value passes a deterministic check in code before it is shown as valid"
    - "English only: UI, code, comments, docs, commit messages"
    # Pinned stack: see docs/adr/0001-pinned-stack-csharp-dotnet10.md
    - "C# on .NET 10 only; no other programming language except Razor views, the CSS and JavaScript the UI needs under src/InvoiceCheck/wwwroot, shell scripts under scripts/ and test fixtures; scripts/check-language.sh must pass"
  default_oos:
    - "OCR for scanned invoices without a text layer"
    - "Reading invoices from mailboxes or folders automatically"
    - "Booking or exporting into accounting software"
    - "User accounts, multi-user operation, hosting as a public service"
  ac_templates:
    - "Code passes dotnet build --nologo -warnaserror"
    - "README updated where behaviour or configuration changed"
    - "No new secrets in repo (secret check passed)"
    - "scripts/check-names.sh passes"

plan-issues:
  areas: ["ui", "extraction", "validation", "packaging", "docs"]

strategy:
  design_docs:
    prd: ""
    sdd: ""
  gates:
    architecture_adr: true
    component_reuse:  false
    test_evidence:    true
    documentation:    true
---

# Agent Instructions for invoice-check

## Purpose and Non-Goals

invoice-check reads invoices and tells the user which values can be trusted. A language model extracts the fields from the invoice text; deterministic code then verifies every value — mandatory fields, net + VAT = gross per rate, line totals, VAT ID check digit, IBAN checksum — and requires the model to quote the passage each value came from. A value whose quote does not appear in the invoice is treated as invented. The user starts one executable, a browser tab opens on a local web UI, and nothing leaves the machine unless the configured model endpoint is remote.

Non-goals: OCR for scans, mailbox or folder watching, accounting export, multi-user hosting.

## Architecture (short)

- `src/InvoiceCheck` — ASP.NET Core app with Razor Pages, self-hosted on `http://127.0.0.1:0` (loopback only, a free port per start); on start it logs the URL and opens the default browser (`src/InvoiceCheck/Hosting/`, `docs/adr/0010-local-hosting-and-single-stylesheet.md`). Published as a self-contained single-file executable per platform.
- `src/InvoiceCheck/Extraction` — PDF text extraction and the call to an OpenAI-compatible chat completions endpoint with a JSON schema for structured output; maps the answer to typed C# records.
- `src/InvoiceCheck/Validation` — pure functions, one rule per class, no I/O; each returns a result with rule id, status (pass/fail/not applicable) and a human-readable reason.
- `tests/InvoiceCheck.Tests` — xUnit; rules tested in isolation; extraction tested against a fake model client.

Configuration (endpoint base URL, model name, API key, temperature) comes from `appsettings.json` next to the executable, overridable by environment variables. The UI shows the current endpoint and lets the user change it for the running session.

### Leading Decision

The model proposes, code decides. Nothing the model returns is shown as valid until a deterministic rule has checked it, and every value must carry a quote from the source text. This is what makes the output reproducible and auditable, and every other design choice follows from it.

## Code Style

- C# with nullable reference types enabled, warnings as errors, file-scoped namespaces, records for data.
- The stack is pinned to C# on .NET 10 (`Directory.Build.props`, `Directory.Build.targets`, `scripts/check-language.sh`); the decision is recorded in `docs/adr/0001-pinned-stack-csharp-dotnet10.md`.
- One validation rule per class implementing a common interface; rules hold no state.
- No static access to configuration inside rules; everything they need comes in as parameters.
- English for all identifiers, comments, UI text and docs.
- One stylesheet: `src/InvoiceCheck/wwwroot/css/app.css` defines all styling. Colours and lengths are design tokens (custom properties) between `/* tokens:start */` and `/* tokens:end */`; every rule uses `var(--…)`. No `style` attributes, no `<style>` blocks, no other CSS file, no other stylesheet link, no `Layout = null` outside `_Layout.cshtml`. `scripts/check-styles.sh` enforces this (`docs/adr/0010-local-hosting-and-single-stylesheet.md`).

## Test Conventions

- xUnit in `tests/InvoiceCheck.Tests`, run with `scripts/run-tests.sh` (wraps `dotnet test`, writes a JUnit report; see `docs/adr/0002-test-entry-point-and-ci.md`).
- Every rule has tests for pass, fail and not-applicable.
- Extraction tests use a fake model client that returns recorded JSON; no test calls a real model.
- An optional repeatability test (`Category=Live`, skipped by default) runs the same invoice ten times against the configured endpoint and asserts identical validated results.
- Test invoices are synthetic and live in `tests/InvoiceCheck.Tests/Fixtures`.
- Done means: build without warnings, all tests green, `scripts/check-names.sh`, `scripts/check-language.sh` and `scripts/check-styles.sh` green.
- Tests never open a browser: the in-memory test server reports no address, and tests that start Kestrel set `NO_BROWSER` or replace `IBrowserLauncher` with a fake.

## Known Gotchas

- `scripts/check-names.sh` reads its deny-list from outside the repository (`$NAME_DENYLIST`, default `~/.config/invoice-check/denylist`). Without the list it exits 3 and says the check did not run; that is not a pass.
