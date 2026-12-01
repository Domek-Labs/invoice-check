# ADR 0017: Single-file packaging

Status: accepted · Date: 2026-11-30 · Issue: #13

Amends: `docs/adr/0010-local-hosting-and-single-stylesheet.md` (how the stylesheet is served).

## Context

The tool should start with a double click on a machine without .NET installed. A framework-dependent build needs the ASP.NET Core runtime on that machine; a folder with dozens of assemblies is easy to break by copying half of it. A double-clicked program also starts in an arbitrary working directory (the user's home, the desktop, `C:\Windows\System32`), so anything read relative to the working directory — `appsettings.json`, the stylesheet under `wwwroot/` — would be missing.

## Decision

### `scripts/publish.sh [<rid>...]`

Without arguments it builds `linux-x64` and `win-x64`. `osx-arm64` is built only when passed explicitly. Any other argument (and `-h`) is rejected before anything is built, with a usage line and exit 2. Per RID it removes `dist/<rid>/`, runs `dotnet publish src/InvoiceCheck -c Release -r <rid> -o dist/<rid>` and prints the produced executable (`dist/linux-x64/InvoiceCheck`, `dist/win-x64/InvoiceCheck.exe`). It stops at the first failing RID with the exit code of `dotnet publish`. `dist/` is git-ignored.

Cross-publishing works from one Linux machine: the Windows and macOS runtime packs are restored like any other package. A `win-x64` build from Linux is a PE32+ x86-64 executable; it is listed but not started on the build machine.

### Publish properties (`src/InvoiceCheck/InvoiceCheck.csproj`)

- `PublishSingleFile`, `SelfContained`, `IncludeNativeLibrariesForSelfExtract`: one file that carries the runtime and its native libraries.
- `PublishTrimmed=false`: no trimming. Razor Pages compile views that reach types by reflection, and the report and model JSON use reflection-based `System.Text.Json` serialisation; the trimmer cannot see either and would remove what they need at run time.
- `DebugType=none` when a runtime identifier is set (the publish), so no `.pdb` lands next to the executable. Debug builds keep their symbols.
- `StaticWebAssetsEnabled=false`: otherwise the publish writes `InvoiceCheck.staticwebassets.endpoints.json` next to the executable (both RIDs). The static web assets pipeline is not used; see below.
- `IsTransformWebConfigDisabled=true`: otherwise the `win-x64` publish writes a `web.config` for IIS hosting, which a local program does not need.

With these, `dist/<rid>/` holds exactly the executable and `appsettings.json`.

### Content root next to the executable

`Program.cs` creates the builder with `WebApplicationOptions.ContentRootPath = AppContext.BaseDirectory`. For a single-file executable that is the folder of the executable; for `dotnet run` and tests it is the build output folder, where the SDK copies `appsettings.json`. The configuration therefore reads `appsettings.json` from next to the executable whatever the working directory is, which is also the path the Settings page shows (`SettingsModel.ConfigurationFilePath`, ADR 0013). Environment variables with the `INVOICECHECK_` prefix still win (ADR 0009). The published build runs in the `Production` environment, the host default when no environment is set.

`WebApplicationFactory` sets its own content root (`UseContentRoot`), which takes precedence, so tests keep choosing theirs.

### Embedded static assets

`wwwroot/**` is removed from `Content` and added as `EmbeddedResource`; `GenerateEmbeddedFilesManifest=true` writes a manifest of the embedded files into the assembly. `Program.cs` serves static files through `ManifestEmbeddedFileProvider(typeof(Program).Assembly, "wwwroot")`, which keeps the folder structure, so `wwwroot/css/app.css` is served as `/css/app.css`. The provider comes from `Microsoft.Extensions.FileProviders.Embedded` 10.0.0 (exact version, MIT, the same release line as the framework).

The same provider is used in development, in tests and in the published executable: there is one serving path, and a test proves it by serving `/css/app.css` from a content root without `wwwroot`. Editing `app.css` therefore needs a rebuild to show up, also under `dotnet run`.

The prompt resource keeps its explicit `LogicalName` (`InvoiceCheck.Extraction.Prompts.extract-invoice.md`, ADR 0011); the `wwwroot/**` item does not include it.

### macOS

`osx-arm64` can be built on request. It is unsigned and not notarised, so Gatekeeper blocks a double click until the user allows it; it is not started on the build machine and not part of the acceptance.

## Alternatives

- **Framework-dependent build.** Smaller, but requires the matching ASP.NET Core runtime on the user's machine. Rejected: the goal is no .NET installation.
- **Trimming or native ahead-of-time compilation.** Smaller and faster to start, but Razor Pages and reflection-based JSON are not trim-safe; AOT does not support Razor Pages. Rejected.
- **Ship `wwwroot/` next to the executable.** Works only with the right working directory or content root and is one more thing to copy. Rejected for one file plus its settings.
- **Static web assets (`MapStaticAssets`) with the endpoints manifest.** Writes an extra file next to the executable and fingerprints assets, which conflicts with the exact `/css/app.css` link (ADR 0010). Rejected.
- **Content root from the working directory (the default).** Breaks on double click. Rejected.
- **Embed `appsettings.json` as well.** The user could no longer change the endpoint permanently. Rejected; the file stays next to the executable.

## Consequences

- `scripts/publish.sh` gives one executable per RID plus `appsettings.json`; copying the folder is the installation.
- Each executable carries the runtime (tens of MB).
- The first start extracts the native libraries into a temporary folder; this is handled by the runtime.
- No code signing: Windows SmartScreen and macOS Gatekeeper warn on first start.
- The Windows build is produced and listed on Linux but not started there.
