# invoice-check

Reads an invoice, lets a language model extract the fields, and verifies every value with deterministic code before showing it as valid.

Status: in development.

## Build

Prerequisites: .NET SDK 10.0 (pinned in `global.json`) with the ASP.NET Core runtime.

```bash
dotnet build --nologo -warnaserror
dotnet test --nologo
scripts/check-names.sh
scripts/check-language.sh
```

The stack is fixed to C# on .NET 10 (see `docs/adr/0001-pinned-stack-csharp-dotnet10.md`): `Directory.Build.props` sets the target framework and compiler strictness for every project, `Directory.Build.targets` fails the build if a project overrides it, and `scripts/check-language.sh` rejects files in any other language.

## For Contributors / AI Agents

This repo uses `AGENTS.md` as the standards spec for AI-assisted
workflows (`/work-issue`, `/create-issue`). Change conventions
there, not inline in code review.
