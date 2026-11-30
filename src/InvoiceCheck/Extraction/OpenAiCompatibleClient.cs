using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace InvoiceCheck.Extraction;

/// <summary>
/// <see cref="IModelClient"/> for any endpoint that speaks the OpenAI chat completions protocol
/// with structured output (<c>response_format: json_schema</c>). The options are read from
/// <see cref="IModelOptionsProvider"/> on every call. The API key is sent only as a bearer token;
/// it never appears in an exception message or a log line, and neither does the response body.
/// The endpoint is logged without user info (<see cref="LoggableEndpoint"/>).
/// Decision: docs/adr/0009-model-endpoint-client.md, docs/adr/0013-session-settings-and-export.md,
/// docs/adr/0016-base-url-shape.md
/// </summary>
public sealed class OpenAiCompatibleClient(
    HttpClient http,
    IModelOptionsProvider optionsProvider,
    ILogger<OpenAiCompatibleClient> logger) : IModelClient
{
    /// <summary>The <c>json_schema.name</c> sent with every request.</summary>
    public const string SchemaName = "invoice";

    /// <summary>Configuration error for a base URL that is not an absolute http or https URL.</summary>
    public const string BaseUrlNotAbsoluteMessage = "Model:BaseUrl is not an absolute http or https URL";

    /// <summary>
    /// Configuration error for a base URL with a query or fragment. It never repeats the URL, which
    /// may carry credentials. Decision: docs/adr/0016-base-url-shape.md
    /// </summary>
    public const string BaseUrlQueryOrFragmentMessage = "Model:BaseUrl must not contain a query or fragment ('?' or '#')";

    /// <summary>
    /// True when <paramref name="baseUrl"/> contains <c>?</c> or <c>#</c> anywhere in the raw string,
    /// so an empty query or fragment counts too. Decision: docs/adr/0016-base-url-shape.md
    /// </summary>
    public static bool HasQueryOrFragment(string baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        return baseUrl.AsSpan().IndexOfAny('?', '#') >= 0;
    }

    /// <inheritdoc />
    public async Task<string> CompleteJsonAsync(string systemPrompt, string userPrompt, string jsonSchema, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(systemPrompt);
        ArgumentNullException.ThrowIfNull(userPrompt);
        ArgumentNullException.ThrowIfNull(jsonSchema);

        var schema = ParseSchema(jsonSchema);
        var options = optionsProvider.Current;
        var endpoint = ResolveEndpoint(options);
        if (options.TimeoutSeconds <= 0)
        {
            throw new ModelConfigurationException("Model:TimeoutSeconds must be greater than zero");
        }

        var body = new JsonObject
        {
            ["model"] = options.Model,
            ["temperature"] = options.Temperature,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = systemPrompt },
                new JsonObject { ["role"] = "user", ["content"] = userPrompt },
            },
            ["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject
                {
                    ["name"] = SchemaName,
                    ["strict"] = true,
                    ["schema"] = schema,
                },
            },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (options.ApiKey.Length > 0)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
        }

        logger.LogDebug("Calling model endpoint {Endpoint}", LoggableEndpoint(endpoint));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));

        string responseBody;
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw Fail(ModelCallException.HttpStatusMessage((int)response.StatusCode));
            }

            responseBody = await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Cancelled by the caller: not a timeout, surfaces unchanged.
            throw;
        }
        catch (OperationCanceledException ex)
        {
            throw Fail(ModelCallException.TimeoutMessage(options.TimeoutSeconds), ex);
        }
        catch (HttpRequestException ex)
        {
            throw Fail(ModelCallException.ConnectionFailedMessage, ex);
        }

        var content = ReadContent(responseBody) ?? throw Fail(ModelCallException.MissingContentMessage);
        if (!IsJson(content))
        {
            throw Fail(ModelCallException.ContentNotJsonMessage);
        }

        return content;
    }

    private static JsonNode ParseSchema(string jsonSchema)
    {
        try
        {
            return JsonNode.Parse(jsonSchema) ?? throw new ArgumentException("The JSON schema must not be null.", nameof(jsonSchema));
        }
        catch (JsonException ex)
        {
            throw new ArgumentException("The JSON schema is not valid JSON.", nameof(jsonSchema), ex);
        }
    }

    private static Uri ResolveEndpoint(ModelOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            throw new ModelConfigurationException(ModelConfigurationException.NotSetMessage("Model:BaseUrl"));
        }

        if (string.IsNullOrWhiteSpace(options.Model))
        {
            throw new ModelConfigurationException(ModelConfigurationException.NotSetMessage("Model:Model"));
        }

        // A base URL is scheme://host[:port]/path: the raw string is checked for '?' and '#', so a
        // bare '?' or '#' (empty query or fragment, invisible on the parsed Uri) is rejected too.
        // Decision: docs/adr/0016-base-url-shape.md
        var baseUrl = options.BaseUrl.Trim();
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ModelConfigurationException(BaseUrlNotAbsoluteMessage);
        }

        if (HasQueryOrFragment(baseUrl))
        {
            throw new ModelConfigurationException(BaseUrlQueryOrFragmentMessage);
        }

        // The relative reference "chat/completions" replaces the last path segment unless the path
        // ends with '/', so the slash is added to the path component, never to the raw string.
        if (!baseUri.AbsolutePath.EndsWith('/'))
        {
            baseUri = new Uri(baseUri.GetComponents(
                UriComponents.Scheme | UriComponents.UserInfo | UriComponents.Host | UriComponents.Port | UriComponents.Path,
                UriFormat.UriEscaped) + "/");
        }

        return new Uri(baseUri, "chat/completions");
    }

    /// <summary>
    /// The endpoint as it may appear in a log line or on the Settings page: scheme, host, port (only
    /// when not the scheme's default) and path. User info (<c>user:pass@</c>), query and fragment are
    /// dropped, so credentials carried in a configured base URL never reach the log or the page.
    /// Decision: docs/adr/0013-session-settings-and-export.md
    /// </summary>
    public static string LoggableEndpoint(Uri endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        return endpoint.GetComponents(
            UriComponents.Scheme | UriComponents.Host | UriComponents.Port | UriComponents.Path,
            UriFormat.UriEscaped);
    }

    private static string? ReadContent(string responseBody)
    {
        try
        {
            using var document = JsonDocument.Parse(responseBody);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("choices", out var choices)
                && choices.ValueKind == JsonValueKind.Array
                && choices.GetArrayLength() > 0
                && choices[0].ValueKind == JsonValueKind.Object
                && choices[0].TryGetProperty("message", out var message)
                && message.ValueKind == JsonValueKind.Object
                && message.TryGetProperty("content", out var content)
                && content.ValueKind == JsonValueKind.String
                ? content.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsJson(string content)
    {
        try
        {
            using var _ = JsonDocument.Parse(content);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private ModelCallException Fail(string message, Exception? inner = null)
    {
        logger.LogWarning("Model call failed: {Reason}", message);
        return new ModelCallException(message, inner);
    }
}
