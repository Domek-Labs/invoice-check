# ADR 0002: One test entry point with a JUnit report, and CI for pull requests

Status: accepted · Date: 2026-11-30 · Issue: #16

## Context

`dotnet test` printed its results only in its console format. The test-evidence tooling that reads the loop's test runs cannot count that format, so every run was recorded as "collected: unknown", and the check that reverts a change and expects its new tests to fail could not run at all. The repository also had no CI: nothing outside a developer machine confirmed that a pull request builds and its tests pass, and a merge step that waits for CI had nothing to read.

## Decision

- `scripts/run-tests.sh [--junit <path>]` is the single command for running the tests, locally and in CI. It runs `dotnet test --nologo` for the solution and always writes a JUnit XML report through the `JunitXml.TestLogger` package in the test project — to `<path>`, or to a temporary file.
- After the run the script adds a `file` attribute to every `<testcase>`: the repo-relative path of the `.cs` file under `tests/` that declares the test class, found by the class name. The logger only writes the class name; tooling that maps a test result back to a changed test file (for the revert check) needs the path. A class that cannot be located gets no attribute and a warning, never a guessed path.
- The script ends with `# tests <n>`, `# pass <n>`, `# fail <n>`, counted from the `<testcase>` elements of the report. Skipped tests count in `# tests` only.
- The script exits with the exit code of `dotnet test`; post-processing never masks it. A report that cannot be written or read is a non-zero exit.
- The post-processing is bash, `grep`, `sed` and `awk` only — no other language enters the repository (ADR 0001), and nothing beyond a stock CI runner is needed.
- AGENTS.md: `smoke_test` ends with `scripts/run-tests.sh` (so an argument appended by tooling reaches it), `junit_xml_arg: "--junit {path}"`, `unit_test.command: "scripts/run-tests.sh"`.
- `.github/workflows/ci.yml` runs on pull requests to `dev` and `main` and on push to `dev`: build with warnings as errors, `scripts/run-tests.sh`, `scripts/check-language.sh`. `scripts/check-language.sh` allows `.github/workflows/*.yml`.
- `scripts/check-names.sh` stays a local gate and does not run in CI: its deny-list is kept outside the repository by design, so it is not available there, and committing it would publish exactly the names it exists to keep out.

## Alternatives

- `dotnet test --logger trx` and converting TRX: needs an XML tool or another language for the conversion; JUnit is what the tooling reads directly.
- Writing the `file` attribute from C# (a custom logger): a second project and more code for what a short text pass does; the class-to-file lookup is the same either way.
- Running the name check in CI with the deny-list as a repository secret: the list would live in a second place and drift; a check that silently passes in CI without its list would give false confidence.

## Consequences

- Every test run, local or in CI, produces a report the tooling can count and map to files.
- The `file` lookup assumes one declaring file per test class under `tests/`; a partial class split across files maps to the first file in sorted order.
- Pull requests get a CI result; names are still only checked on a machine that holds the deny-list.
