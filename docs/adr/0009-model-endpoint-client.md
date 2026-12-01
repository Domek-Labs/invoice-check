# ADR 0009: Client for OpenAI-compatible model endpoints

Status: accepted · Date: 2026-11-30 · Issue: #8

Amended by: `docs/adr/0016-base-url-shape.md` (#30): a base URL carries no query and no fragment, and the request address is joined as a URI.

## Context

The model that extracts the invoice fields may run on the user's own hardware or behind a cloud API. Both speak the OpenAI chat completions protocol, and many support structured output with a JSON schema. The tool must work with any such endpoint, chosen by configuration only, and must not ship an endpoint, a model or a key of its own: a default would point every installation at one particular machine or product. The API key is a secret and must not leak through error messages or logs. The settings page (#12) will change the endpoint for the running session, so the options cannot be fixed at start-up.

## Decision

### Configuration keys and precedence

`ModelOptions` (`src/InvoiceCheck/Extraction/ModelOptions.cs`) is bound from the section `Model`:

| Key | Type | Default |
|---|---|---|
| `Model:BaseUrl` | string | empty |
| `Model:Model` | string | empty |
| `Model:ApiKey` | string | empty |
| `Model:Temperature` | double | `0` |
| `Model:TimeoutSeconds` | int | `120` |

`appsettings.json` ships the section with empty strings for the first three keys and the two numeric defaults. `ModelOptions` itself defaults its string properties to `""`. No base URL, host, port or model name ships anywhere as a default; the README and this ADR use only placeholders such as `https://llm.test/v1` (reserved `.test` domain) and `<model-name>`.

### Environment prefix

`Program.cs` adds `AddEnvironmentVariables("INVOICECHECK_")` after the JSON sources (`ModelClientSetup.AddInvoiceCheckEnvironmentVariables`), so environment variables win over `appsettings.json`. The prefix is stripped and `__` separates sections: `INVOICECHECK_MODEL__BASEURL` sets `Model:BaseUrl`. The tests build their configuration through the same extension method.

### Per-call options provider

`IModelOptionsProvider` exposes `ModelOptions Current`. The client reads it once at the start of every call, so a value changed between two calls is used by the second. The implementation was first `ConfiguredModelOptionsProvider`, which returned the bound configuration (`IOptionsMonitor<ModelOptions>.CurrentValue`). Superseded in part by ADR 0013 (#12): `SessionModelOptionsProvider` returns the bound configuration unless the Settings page has set a session override.

### Configuration errors

Checked at call time, before any request, in this order:

1. empty or blank `BaseUrl` → `ModelConfigurationException("Model:BaseUrl is not set")`;
2. empty or blank `Model` → `Model:Model is not set`;
3. `BaseUrl` not an absolute `http` or `https` URI → `Model:BaseUrl is not an absolute http or https URL`;
4. `BaseUrl` containing `?` or `#` → `Model:BaseUrl must not contain a query or fragment ('?' or '#')` (added by ADR 0016);
5. `TimeoutSeconds` zero or negative → `Model:TimeoutSeconds must be greater than zero`.

An empty `ApiKey` is valid, because local endpoints usually need none. A `jsonSchema` that is not valid JSON raises `ArgumentException` before any request.

### Request shape

`OpenAiCompatibleClient` sends `POST` to `BaseUrl` with a trailing `/` ensured, followed by `chat/completions`, so `…/v1` and `…/v1/` give the same URI. Since ADR 0016 the `/` is added to the parsed path, not to the raw string, and `chat/completions` is joined with `new Uri(baseUri, "chat/completions")`. The body is built with `System.Text.Json`, which writes numbers culture-independently:

```json
{
  "model": "<model-name>",
  "temperature": 0,
  "messages": [
    { "role": "system", "content": "<system prompt>" },
    { "role": "user", "content": "<user prompt>" }
  ],
  "response_format": {
    "type": "json_schema",
    "json_schema": { "name": "invoice", "strict": true, "schema": { } }
  }
}
```

`schema` is the caller's schema, parsed and embedded as JSON (not as a string). With a non-empty key the request carries `Authorization: Bearer <key>`; with an empty key it carries no `Authorization` header. The header is set on the request, not on the shared `HttpClient`, because the key can change between calls.

The client returns `choices[0].message.content` after checking that it parses as JSON. Whether it matches the schema is the caller's check (#9).

### Timeout and cancellation

`TimeoutSeconds` is read per call, so the static `HttpClient.Timeout` cannot enforce it; the typed client is registered with `Timeout.InfiniteTimeSpan`. Each call links a `CancellationTokenSource` to the caller's token and calls `CancelAfter(TimeoutSeconds)`. When an `OperationCanceledException` arrives and the caller's token is cancelled, it is rethrown unchanged; otherwise it is the timeout.

### Error mapping

| Cause | Exception | Message |
|---|---|---|
| non-success HTTP status | `ModelCallException` | `Model endpoint returned HTTP <code>` |
| no answer within `TimeoutSeconds` | `ModelCallException` | `Model endpoint did not answer within <n> s` |
| connection failure (`HttpRequestException`) | `ModelCallException` | `Model endpoint could not be reached` |
| response body not JSON, or without a string at `choices[0].message.content` | `ModelCallException` | `Model endpoint response has no choices[0].message.content` |
| content not JSON | `ModelCallException` | `Model answer is not valid JSON` |
| caller cancelled `ct` | `OperationCanceledException` | unchanged |

Retries, backoff and rate limits are not handled (out of scope for #8).

### Key handling

The key is read from the options on each call and only written into the `Authorization` header. No exception message and no log line contains it, and the response body is never copied into a message or a log line: the client logs the endpoint URI at `Debug` (since ADR 0013 without user info, query and fragment) and the fixed failure message at `Warning`, nothing else. The tests capture every log line and every exception's `ToString()` on each error path and assert that the key is absent.

### Registration

`ModelClientSetup.AddModelClient` binds the options, registers the options provider as `IModelOptionsProvider` (`SessionModelOptionsProvider` since ADR 0013) and `OpenAiCompatibleClient` as a typed `HttpClient` for `IModelClient`. Tests inject an `HttpMessageHandler` stub; their URLs use the reserved `.test` domain, and no test reaches the network. Extraction tests use `FakeModelClient`, which returns recorded answers.

## Alternatives

- **A vendor SDK.** Ties the tool to one provider's client library and its release cycle; the protocol subset used here is a single `POST`.
- **A default base URL pointing at a typical local server.** Convenient for one setup, wrong for every other one, and it would name a specific machine or product. A clear configuration error is better than a silent call to a guessed address.
- **Validating the configuration at start-up.** The app must start without a model, so the user can enter the endpoint later (#12); errors therefore surface at call time.
- **`HttpClient.Timeout`.** Fixed per `HttpClient` instance and indistinguishable from caller cancellation; a linked token source handles a per-call timeout and keeps the two cases apart.

## Consequences

- The tool works with any endpoint that supports `response_format: json_schema`; endpoints without it fail with an HTTP status or a non-JSON answer. A fallback is out of scope.
- A fresh installation cannot extract anything until `Model:BaseUrl` and `Model:Model` are set in `appsettings.json` or through `INVOICECHECK_MODEL__*`.
- Error messages are fixed and short; diagnosing a failing endpoint needs the endpoint's own logs, because the response body is deliberately not shown.
