# ADR 0001: The stack is pinned to C# on .NET 10, enforced by the build and a script

Status: accepted · Date: 2026-11-30 · Issue: #1

## Context

The language was only described in prose in AGENTS.md. Prose does not stop a later change from adding a helper in another language, retargeting a project, or relaxing compiler strictness.

## Decision

- `global.json` pins the SDK to the 10.0 feature band.
- `Directory.Build.props` sets `net10.0`, `LangVersion latest`, `Nullable`, `ImplicitUsings` and `TreatWarningsAsErrors` for every project.
- `Directory.Build.targets` fails the build when a project overrides the target framework.
- `scripts/check-language.sh` rejects tracked files outside an allow-list (C#, project files, JSON, Razor, Markdown, the UI's CSS/JS under `wwwroot`, shell scripts under `scripts/`, test fixtures). It runs in `smoke_test`.
- AGENTS.md carries the matching hard gate.

## Alternatives

- Prose rule only: rejected, nothing checks it.
- An analyzer package: heavier, and it cannot see non-C# files.

## Consequences

Adding a file type means extending the allow-list in `scripts/check-language.sh`, which is a visible, reviewable change.
