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
