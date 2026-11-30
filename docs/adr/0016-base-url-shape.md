# ADR 0016: A base URL carries no query and is joined as a URI

Status: accepted · Date: 2026-11-30 · Issue: #30

Amends: `docs/adr/0009-model-endpoint-client.md` (configuration errors, request shape) and `docs/adr/0013-session-settings-and-export.md` (Settings form validation, saving rule).

## Context

ADR 0009 builds the request address by appending `/` to the raw base URL string and then resolving `chat/completions` against it. For a base URL with a query, the slash lands inside the query (`https://llm.test/v1?x=1/`), so `v1` stays the last path segment without a trailing slash and is replaced: the request goes to `https://llm.test/chat/completions`. A fragment has the same effect. Some hosted endpoints expect parameters such as an API version in the query, so such a base URL is plausible, and the failure is silent: the call reaches a different address than configured.

## Decision

- A base URL has the shape `scheme://host[:port]/path`. It carries **no query and no fragment**.
- The check looks at the **raw trimmed string**: a `?` or `#` anywhere is rejected, so a bare `?` or `#` (an empty query or fragment, which `Uri.Query` and `Uri.Fragment` do not distinguish from none) is rejected too (operator decision on #30). An escaped `%3F` or `%23` in the path is not a query or fragment and is accepted. The one implementation is `OpenAiCompatibleClient.HasQueryOrFragment`; the Settings form calls it.
- **Configuration.** `OpenAiCompatibleClient` raises `ModelConfigurationException` with the fixed message `Model:BaseUrl must not contain a query or fragment ('?' or '#')` (`OpenAiCompatibleClient.BaseUrlQueryOrFragmentMessage`) at call time, before any request. The message never repeats the URL, which may carry credentials. Order of the checks (ADR 0009, extended): `BaseUrl` not set, `Model` not set, `BaseUrl` not an absolute `http`/`https` URL, **`BaseUrl` with query or fragment**, `TimeoutSeconds` not positive.
- **Request address.** The base URL is parsed as a `Uri` first. When its path does not end with `/`, a `/` is appended to the **path component** (`Uri.GetComponents(Scheme | UserInfo | Host | Port | Path)`), never to the raw string; then `new Uri(baseUri, "chat/completions")` joins the relative path. `https://llm.test/v1` and `https://llm.test/v1/` both give `https://llm.test/v1/chat/completions`; `https://llm.test` gives `https://llm.test/chat/completions`. User info in a configured base URL is kept for the request, as before (ADR 0013).
- **Settings form.** A base URL with a query or fragment is rejected with the per-field message `SettingsModel.BaseUrlQueryMessage` (HTTP 400, nothing changed), like user info. A URL with both user info and a query gets the **user-info** message (operator decision on #30); the form shows one message per field and the order is fixed.
- **Saving rule kept** (operator decision on #30). ADR 0013 keeps the configured base URL when its redacted display is posted unchanged, a query included. That rule stays: the form never accepts a typed query, and a configured URL with a query now fails at call time with the `Model:BaseUrl` message above, which the user sees through **Test connection** or on the next check. The message does not repeat the URL, so the redaction of ADR 0013 still holds on the page and in the log.

## Alternatives

- **Support queries by combining with `UriBuilder` and keeping the query.** Some endpoints would work, but which parameters a provider expects, and whether they belong in the query or in headers, is a separate feature (out of scope for #30). Rejecting is explicit; silently calling another address is not.
- **Drop the query silently.** The call would go to the right path but without the parameters the user configured, a quieter version of the same surprise.
- **Check `Uri.Query` / `Uri.Fragment` instead of the raw string.** An empty query or fragment (`…/v1?`, `…/v1#`) yields an empty property and would pass, although the user typed a delimiter that has no place in the shape. Rejected.
- **Drop a configured query in the saving rule** (replace the kept URL by its redacted form). Would change a configured value behind the user's back and turn a visible configuration error into a silent change of the endpoint. Rejected in favour of the call-time error.
- **Show the query message first when a URL has both user info and a query.** Either order is valid; user info is the credential leak the form already guards against, so its message wins.

## Consequences

- A configured base URL with a query or fragment no longer reaches any endpoint; every call fails with a `ModelConfigurationException` naming `Model:BaseUrl`, shown on the upload page and by **Test connection**.
- The request address no longer depends on string concatenation; a base URL with or without trailing slash, with or without a path, gives the expected address.
- Endpoints that need query parameters are not supported; that is a separate feature.
