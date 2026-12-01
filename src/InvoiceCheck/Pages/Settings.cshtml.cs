using System.Globalization;
using InvoiceCheck.Extraction;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvoiceCheck.Pages;

/// <summary>
/// <c>/Settings</c>: shows the model endpoint in effect and changes it for the running session.
/// <list type="bullet">
/// <item><c>POST /Settings</c> (antiforgery-protected) validates base URL, model, temperature,
/// timeout and key and sets a session override on <see cref="SessionModelOptionsProvider"/>.
/// Invalid input re-renders the form with HTTP 400, a message per field, and changes nothing.</item>
/// <item><c>?handler=Reset</c> drops the override.</item>
/// <item><c>?handler=Test</c> sends one minimal request with the options in effect.</item>
/// </list>
/// The API key is never rendered, not even the posted one: the page says only whether a key is set,
/// and the key input is always empty. An empty key field keeps the current key; <c>Clear API key</c>
/// removes it. The base URL is shown without user info and query (<see cref="DisplayBaseUrl"/>).
/// A base URL with a query or fragment is rejected (ADR 0016). Amendment (ADR 0016): the saving rule
/// still keeps a configured URL whose redacted display is posted unchanged, a query included; such a
/// URL then fails at call time with a <c>Model:BaseUrl</c> configuration error that never repeats
/// the URL.
/// Nothing is written to disk.
/// Decision: docs/adr/0013-session-settings-and-export.md, docs/adr/0016-base-url-shape.md
/// </summary>
public sealed class SettingsModel(SessionModelOptionsProvider options, IModelClient modelClient) : PageModel
{
    /// <summary>Message after a successful save.</summary>
    public const string SavedMessage = "Settings saved for this session. They are not written to disk.";

    /// <summary>Message after a reset.</summary>
    public const string ResetMessage = "The session settings were dropped. The configuration is in effect again.";

    /// <summary>Message after a successful connection test.</summary>
    public const string ConnectionWorksMessage = "Connection works.";

    /// <summary>Message for a base URL that is not an absolute http or https URL.</summary>
    public const string BaseUrlInvalidMessage = "Enter an absolute http or https URL, for example https://llm.example/v1.";

    /// <summary>Message for a base URL that carries user name or password.</summary>
    public const string BaseUrlUserInfoMessage = "The URL must not contain a user name or password. Use the API key field instead.";

    /// <summary>
    /// Message for a base URL that carries a query or fragment (<c>?</c> or <c>#</c>).
    /// Decision: docs/adr/0016-base-url-shape.md
    /// </summary>
    public const string BaseUrlQueryMessage = "The URL must not contain a query or fragment ('?' or '#'). Enter scheme, host, port and path only.";

    /// <summary>Message for a temperature outside 0–2.</summary>
    public const string TemperatureInvalidMessage = "Enter a number from 0 to 2, with a dot as decimal mark.";

    /// <summary>Message for a timeout outside 1–600.</summary>
    public const string TimeoutInvalidMessage = "Enter a whole number of seconds from 1 to 600.";

    /// <summary>System prompt of the connection test.</summary>
    public const string TestSystemPrompt = "You are a connection test. Answer with the JSON object {\"ok\": true}.";

    /// <summary>User prompt of the connection test.</summary>
    public const string TestUserPrompt = "Reply with {\"ok\": true}.";

    /// <summary>JSON schema of the connection test.</summary>
    public const string TestSchema = """{"type":"object","properties":{"ok":{"type":"boolean"}},"required":["ok"],"additionalProperties":false}""";

    /// <summary>The environment variables that override the configuration, in display order.</summary>
    public static readonly IReadOnlyList<string> EnvironmentVariables =
    [
        ModelClientSetup.EnvironmentPrefix + "MODEL__BASEURL",
        ModelClientSetup.EnvironmentPrefix + "MODEL__MODEL",
        ModelClientSetup.EnvironmentPrefix + "MODEL__APIKEY",
        ModelClientSetup.EnvironmentPrefix + "MODEL__TEMPERATURE",
        ModelClientSetup.EnvironmentPrefix + "MODEL__TIMEOUTSECONDS",
    ];

    /// <summary>Base URL in the form.</summary>
    [BindProperty]
    public string? BaseUrl { get; set; }

    /// <summary>Model name in the form.</summary>
    [BindProperty]
    public string? ModelName { get; set; }

    /// <summary>Temperature in the form, as text with a dot as decimal mark.</summary>
    [BindProperty]
    public string? Temperature { get; set; }

    /// <summary>Timeout in seconds in the form, as text.</summary>
    [BindProperty]
    public string? TimeoutSeconds { get; set; }

    /// <summary>
    /// The posted key. Write-only: never rendered, never logged; empty keeps the current key.
    /// </summary>
    [BindProperty]
    public string? ApiKey { get; set; }

    /// <summary>True when the posted form asks to remove the key.</summary>
    [BindProperty]
    public bool ClearApiKey { get; set; }

    /// <summary>Per-field messages of an invalid save, keyed by property name.</summary>
    public Dictionary<string, string> Errors { get; } = [];

    /// <summary>The outcome of the last action, or <c>null</c>.</summary>
    public string? StatusMessage { get; private set; }

    /// <summary>True when <see cref="StatusMessage"/> reports a failure.</summary>
    public bool StatusIsError { get; private set; }

    /// <summary>True when a key is set in the options in effect.</summary>
    public bool ApiKeySet => options.Current.ApiKey.Length > 0;

    /// <summary>True while a session override is in effect.</summary>
    public bool IsOverridden => options.IsOverridden;

    /// <summary>Full path of the <c>appsettings.json</c> next to the executable.</summary>
    public static string ConfigurationFilePath => Path.Combine(AppContext.BaseDirectory, "appsettings.json");

    public void OnGet() => Fill(options.Current);

    public IActionResult OnPost()
    {
        var baseUrl = (BaseUrl ?? "").Trim();
        var baseUrlError = ValidateBaseUrl(baseUrl);
        if (baseUrlError is not null)
        {
            Errors[nameof(BaseUrl)] = baseUrlError;
        }

        // double.TryParse accepts the NaN and infinity symbols; NaN slips through a range check.
        if (!double.TryParse(Temperature, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var temperature)
            || !double.IsFinite(temperature)
            || temperature is < 0 or > 2)
        {
            Errors[nameof(Temperature)] = TemperatureInvalidMessage;
        }

        if (!int.TryParse(TimeoutSeconds, NumberStyles.None, CultureInfo.InvariantCulture, out var timeout)
            || timeout is < 1 or > 600)
        {
            Errors[nameof(TimeoutSeconds)] = TimeoutInvalidMessage;
        }

        if (Errors.Count > 0)
        {
            // Re-render what was typed, except the key and the URL's user info and query; nothing is changed.
            BaseUrl = DisplayBaseUrl(baseUrl);
            ApiKey = null;
            ClearApiKey = false;
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return Page();
        }

        var current = options.Current;

        // The page shows the current base URL redacted. Posting that display unchanged keeps the
        // current URL, including user info or a query the page never showed. A kept query makes the
        // next call fail with a Model:BaseUrl configuration error (amendment, docs/adr/0016-base-url-shape.md).
        if (baseUrl == DisplayBaseUrl(current.BaseUrl))
        {
            baseUrl = current.BaseUrl;
        }

        var key = ClearApiKey ? "" : string.IsNullOrEmpty(ApiKey) ? current.ApiKey : ApiKey;
        options.SetOverride(new ModelOptions
        {
            BaseUrl = baseUrl,
            Model = (ModelName ?? "").Trim(),
            ApiKey = key,
            Temperature = temperature,
            TimeoutSeconds = timeout,
        });

        Fill(options.Current);
        StatusMessage = SavedMessage;
        return Page();
    }

    public IActionResult OnPostReset()
    {
        options.Reset();
        Fill(options.Current);
        StatusMessage = ResetMessage;
        return Page();
    }

    public async Task<IActionResult> OnPostTestAsync()
    {
        Fill(options.Current);
        try
        {
            await modelClient.CompleteJsonAsync(TestSystemPrompt, TestUserPrompt, TestSchema, HttpContext.RequestAborted);
            StatusMessage = ConnectionWorksMessage;
        }
        catch (ModelCallException exception)
        {
            StatusMessage = exception.Message;
            StatusIsError = true;
        }
        catch (ModelConfigurationException exception)
        {
            StatusMessage = exception.Message;
            StatusIsError = true;
        }

        return Page();
    }

    /// <summary>
    /// <c>null</c> when <paramref name="baseUrl"/> is an absolute http or https URL without user
    /// info, query or fragment; otherwise the one message to show. User info is checked before the
    /// query, so a URL with both gets the user-info message. A <c>?</c> or <c>#</c> anywhere in the
    /// raw string counts, an empty query or fragment included.
    /// Decision: docs/adr/0013-session-settings-and-export.md, docs/adr/0016-base-url-shape.md
    /// </summary>
    public static string? ValidateBaseUrl(string baseUrl)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return BaseUrlInvalidMessage;
        }

        if (uri.UserInfo.Length > 0)
        {
            return BaseUrlUserInfoMessage;
        }

        return OpenAiCompatibleClient.HasQueryOrFragment(baseUrl) ? BaseUrlQueryMessage : null;
    }

    /// <summary>
    /// <paramref name="url"/> as the page shows it: redacted to scheme, host, port and path by
    /// <see cref="OpenAiCompatibleClient.LoggableEndpoint"/>, the same redaction as the log, when it
    /// parses as an absolute URL; otherwise unchanged.
    /// </summary>
    public static string DisplayBaseUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? OpenAiCompatibleClient.LoggableEndpoint(uri) : url;

    private void Fill(ModelOptions current)
    {
        BaseUrl = DisplayBaseUrl(current.BaseUrl);
        ModelName = current.Model;
        Temperature = current.Temperature.ToString(CultureInfo.InvariantCulture);
        TimeoutSeconds = current.TimeoutSeconds.ToString(CultureInfo.InvariantCulture);
        ApiKey = null;
        ClearApiKey = false;
    }
}
