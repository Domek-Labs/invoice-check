# ADR 0010: Local hosting and a single stylesheet

Status: accepted · Date: 2026-11-30 · Issue: #10

Amended by: `docs/adr/0017-single-file-packaging.md` (#13): `app.css` is embedded in the assembly and served through `ManifestEmbeddedFileProvider`, not from `wwwroot/` on disk; the path `/css/app.css` and the one-stylesheet rule are unchanged.

Amended: 2026-12-01 (#53) — only the `Host` names `127.0.0.1` and `localhost` are accepted. See "Amendment of 2026-12-01: allowed hosts (#53)" below.

## Context

The user starts one program and works in a browser tab. There is no terminal to read and no port to remember, and two copies of the program may run at once. The app holds invoices and, once configured, an API key, so it must not be reachable from other machines. The UI will grow page by page (upload and results, settings). Its look must stay consistent and must be changeable in one place, so it cannot be spread over inline styles, page-level style blocks and further stylesheets.

## Decision

### Binding: loopback, free port

`LocalHosting.AddLocalHosting` (`src/InvoiceCheck/Hosting/LocalHosting.cs`) configures Kestrel in code to listen on `LocalHosting.ListenUrl` = `http://127.0.0.1:0`: the IPv4 loopback address, port 0, so the operating system picks a free port for every start. Nothing else is bound:

- An endpoint set in code makes Kestrel ignore the `urls` setting, so `ASPNETCORE_URLS`, `--urls` and `UseUrls` cannot widen the binding (Kestrel logs `Overriding address(es) ...`).
- The Kestrel configuration loader is replaced by one over an empty configuration, so endpoints from a `Kestrel:Endpoints` section (in `appsettings.json` or as `Kestrel__Endpoints__...` environment variables) are not added either.
- No HTTPS: the traffic never leaves the machine, and a loopback certificate would need a trust step the user cannot be expected to take.

After start, the actual URL is read from the server's `IServerAddressesFeature` and logged as `Listening on http://127.0.0.1:<port>/`.

### Browser launch and its opt-out

`StartupAnnouncer` (a hosted service) runs once on `IHostApplicationLifetime.ApplicationStarted`. It takes the first server address, adds a trailing `/`, logs it and passes it to `IBrowserLauncher.Open`. `ProcessBrowserLauncher` starts `cmd /c start "" <url>` on Windows, `open <url>` on macOS and `xdg-open <url>` on Linux and other systems, without waiting for the process (`BrowserCommand.For`). A failure to start it is logged as a warning (`Could not open a browser (...); open <url> yourself`) and the app keeps running.

The launch is skipped:

- when the server reports no address. The in-memory test server of `WebApplicationFactory` reports none, so a test never opens a browser;
- when the configuration key `NO_BROWSER` is `1` or `true`. With the `INVOICECHECK_` environment prefix (ADR 0009) this is the variable `INVOICECHECK_NO_BROWSER=1`. This guard does not depend on the first one.

The process launch sits behind `IBrowserLauncher`, so tests replace it with a fake and assert the URL it receives.

### Quit

Every page carries a `Quit` button in the footer. It posts to `/quit` (`Pages/Quit.cshtml`). Razor Pages validate the antiforgery token on every POST, so a request without a valid token is rejected with 400. The handler renders a page saying the tab can be closed and calls `IHostApplicationLifetime.StopApplication()` from `Response.OnCompleted`, so the page is sent before the host shuts down. `GET /quit` only shows the page. Ctrl+C (SIGINT) and SIGTERM use the default host shutdown.

### One stylesheet

`src/InvoiceCheck/wwwroot/css/app.css` is the only stylesheet. `Pages/Shared/_Layout.cshtml` links it as `~/css/app.css`, which is rendered as `/css/app.css`. `Pages/_ViewStart.cshtml` gives every page that layout. The link carries no `asp-append-version`, because the query string would break the exact-`href` check below. Static files are served by `UseStaticFiles`, not by fingerprinting static assets, for the same reason. *Amended by ADR 0017:* `UseStaticFiles` serves the copy of `wwwroot/` embedded in the assembly (`ManifestEmbeddedFileProvider`), so the single-file executable needs no `wwwroot/` folder; editing `app.css` needs a rebuild to show up.

The file has two parts:

1. **Design tokens**: every colour, length, font size, the radius and the pass / fail / not-applicable status colours, as custom properties on `:root`. They sit between the comment markers `/* tokens:start */` and `/* tokens:end */`, once for the light scheme and once inside `@media (prefers-color-scheme: dark)`.
2. **Rules**: they take colours and lengths only from `var(--...)`.

Changing one token (for example `--color-accent`) therefore changes every place that uses it.

### The check: `scripts/check-styles.sh [<root>]`

Bash with `grep`, `find`, `sed` and `awk`. It walks the files on disk under `<root>/src/` (default: the repository root) with `find`, not `git ls-files`, so an untracked file is caught too. It skips `bin/` and `obj/`, and fails on:

1. a `style=` attribute or a `<style` tag in `*.cshtml`, `*.razor`, `*.html`;
2. any `*.css` file (any case) other than `src/InvoiceCheck/wwwroot/css/app.css`;
3. `Layout = null` in any `*.cshtml` other than `_Layout.cshtml`;
4. a `<link` with `rel="stylesheet"` whose `href` is not exactly `/css/app.css` or `~/css/app.css`;
5. `@import` in `app.css`;
6. in `app.css`, outside the token blocks, a literal in a property value:
   - colours: `#rgb`, `#rgba`, `#rrggbb`, `#rrggbbaa`; `rgb(`, `rgba(`, `hsl(`, `hsla(`, `hwb(`, `lab(`, `lch(`, `oklab(`, `oklch(`; the named colours `white`, `black`, `red`, `green`, `blue`, `gray`, `grey`, `orange`, `yellow`, `purple`, `pink`, `brown` as whole words, in any case;
   - lengths: `<number>px`, `<number>rem`, `<number>em`, `<number>pt`, negative numbers included.

Rule 6 details:

- **Allowed:** `var(--...)` (also a custom property name such as `--color-red`), `transparent`, `currentColor`, `inherit`, `none`, `%`, `vh`, `vw`, `fr`, `ch` and unitless numbers (`0`, a line height).
- **Comments are removed first**, so a literal in a comment is never a hit. The marker comments themselves start and end the token blocks.
- **Property values only:** text that ends in `{` is a selector or an at-rule prelude and is not inspected. Text that ends in `;` or `}` is a declaration, and only its part after the first `:` is inspected. An ID selector such as `#add` is never mistaken for a colour.
- **`@media` conditions:** custom properties cannot be used in them, so a `px`, `em` or `rem` in an `@media (...)` condition is allowed. Because the condition is a prelude, it is not inspected at all.

The check prints `<file>:<line>: rule <n>: <what>` per hit (path relative to `<root>`). It exits 1 on any hit, 0 on none, and 2 when `<root>/src/InvoiceCheck/wwwroot/css/app.css` is missing or the arguments are wrong (the check did not run).

It runs in `AGENTS.md` `smoke_test` before `scripts/run-tests.sh`, which stays last, because tooling appends `--junit <path>` to it (ADR 0002). It also runs as a CI step. It needs nothing outside the repository.

### Proof

`tests/InvoiceCheck.Tests/Styles/StyleCheckTests.cs` runs the script against fixture trees under `tests/InvoiceCheck.Tests/Fixtures/styles/`. The `clean` tree exits 0; it holds the allowed edge cases listed above. One tree per rule 1-6 exits 1 with the expected `file:line` hits and no others. `missing-app-css` exits 2. A copy of the clean tree with a stray stylesheet in `bin/` and a styled page in `obj/` exits 0; the same copy with an untracked `probe.css` exits 1. The repository root exits 0. The fixtures are outside `<root>/src/` of the repository, so the real check never sees them.

`tests/InvoiceCheck.Tests/Ui/ShellTests.cs` enumerates every routed Razor page from the endpoint data sources, requests it and asserts exactly one stylesheet link, `href="/css/app.css"`, and no `<style` or `style=` in the HTML.

### Known limits

The check reads markup files and `app.css` line by line. It does not see:

- styling set from JavaScript (`element.style`, `setAttribute('style', ...)`, `cssText`);
- a `style` attribute written from C# (tag helpers, `HtmlString`, `TagBuilder`);
- SVG presentation attributes (`fill=`, `stroke=`) in markup;
- a `<link>` tag or a declaration split so that the attribute or the literal is on a different line from the part the pattern needs;
- colour and length forms not listed under rule 6: other named colours, `color(`, `color-mix(`, and absolute units such as `cm`, `mm`, `in`, `pc`.

This issue adds no JavaScript, no C# that writes markup attributes and no SVG. A follow-up issue should widen the check before the first of these arrives.

## Alternatives

- **Bind `localhost` or all interfaces with a fixed port.** `localhost` may resolve to IPv6 and IPv4 differently between systems. All interfaces expose the app to the network. A fixed port collides with a second instance or another program. Rejected.
- **Bind through `UseUrls` only.** The `urls` setting can be overridden by environment variables and arguments. Rejected in favour of an endpoint set in code.
- **Leave opening the browser to the user.** The user would have to find the URL in the log and copy it. Rejected; the log line stays as the fallback.
- **Stop when the browser tab closes.** Out of scope for this issue. A reload or a second tab would look like a close.
- **A CSS framework, a preprocessor or several stylesheets per page or component.** More files to keep consistent, and assets that would have to be served locally anyway. Rejected; one hand-written file is enough for a small UI.
- **A CSS parser for the check.** It would be exact, but it would add a dependency or a language outside the pinned stack (ADR 0001). The line-based check with comment stripping and declaration splitting covers the forms that occur. Its limits are listed above.
- **`git ls-files` instead of `find`.** An untracked probe file would pass silently. Rejected.

## Consequences

- The program prints its URL and opens it. Users without a working opener see the URL in the log.
- Tests must not rely on a port: use `WebApplicationFactory`, or its Kestrel mode, which binds through the same code.
- New pages inherit the layout and the stylesheet. A page that needs a new colour or size adds a token in both schemes and uses it through `var(--...)`.
- The `INVOICECHECK_NO_BROWSER` variable is the documented way to run the program headless (servers, CI, scripts).

## Amendment of 2026-12-01: allowed hosts (#53)

**Context.** The app binds to the loopback interface only, but `appsettings.json` shipped `"AllowedHosts": "*"`, so it answered a request with any `Host` header. A web page open in the same browser can point its own host name at `127.0.0.1` (DNS rebinding) and, once it has found the port, make same-origin requests to the app: load the Settings page, read its antiforgery token and post a new model endpoint, so the next invoice text would go to a server of its choosing.

**Decision.** `src/InvoiceCheck/appsettings.json` sets `"AllowedHosts": "127.0.0.1;localhost"`. `WebApplication.CreateBuilder` adds ASP.NET Core host filtering, which reads this setting: a request whose `Host` is neither name (any port) gets HTTP 400 before routing, so no page or handler runs. `127.0.0.1` is the name of the URL the app opens in the browser (`LocalHosting.ListenUrl`); `localhost` is allowed because a user may type it by hand. The setting names no machine and is the same on every system. As every setting in `appsettings.json`, it can be changed next to the executable; widening it to `*` brings the gap back.

**Proof.** `tests/InvoiceCheck.Tests/Ui/SettingsTests.cs` runs the app on a copy of the shipped `appsettings.json` and sets nothing about hosts itself: `GET /` with `Host: 127.0.0.1:<port>`, `localhost:<port>` and both names without a port returns 200; `GET /` and `POST /Settings` with `Host: attacker.example` return 400 — the POST carries a valid antiforgery token fetched through an allowed host — and afterwards the session override is unset and the page still shows the configured endpoint.

**Alternatives.** Checking the `Origin` or `Referer` header in each handler: more code per page, and a GET that leaks data would still be served. A random secret in the launch URL: a user who types the address by hand would be locked out, and the secret would sit in the browser history. Accepting `[::1]` as well: the app does not bind IPv6, so the name never reaches it.
