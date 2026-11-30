using Microsoft.Extensions.Options;

namespace InvoiceCheck.Extraction;

/// <summary>
/// Settings for the OpenAI-compatible model endpoint, bound from the configuration section
/// <see cref="SectionName"/>. No endpoint or model ships as a default: the string properties
/// default to empty, and an empty base URL or model name is reported at call time.
/// Decision: docs/adr/0009-model-endpoint-client.md
/// </summary>
public sealed class ModelOptions
{
    /// <summary>The configuration section the options are bound from.</summary>
    public const string SectionName = "Model";

    /// <summary>Base URL of the endpoint; <c>chat/completions</c> is appended to it.</summary>
    public string BaseUrl { get; set; } = "";

    /// <summary>Model name sent in the request body.</summary>
    public string Model { get; set; } = "";

    /// <summary>API key sent as a bearer token; empty means no <c>Authorization</c> header.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>Sampling temperature sent in the request body.</summary>
    public double Temperature { get; set; }

    /// <summary>Seconds to wait for the endpoint before the call fails as a timeout.</summary>
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>A new instance with the same values; changing the copy never changes this one.</summary>
    public ModelOptions Copy() => new()
    {
        BaseUrl = BaseUrl,
        Model = Model,
        ApiKey = ApiKey,
        Temperature = Temperature,
        TimeoutSeconds = TimeoutSeconds,
    };
}

/// <summary>
/// Supplies the model options in effect right now. The client reads <see cref="Current"/> on
/// every call, so a replacement takes effect on the next call without a restart.
/// Decision: docs/adr/0009-model-endpoint-client.md
/// </summary>
public interface IModelOptionsProvider
{
    /// <summary>The options to use for the next call.</summary>
    ModelOptions Current { get; }
}

/// <summary>
/// The provider registered by <see cref="ModelClientSetup.AddModelClient"/>: the options bound
/// from configuration, unless the Settings page has set a session override. The override lives
/// in memory for the lifetime of the process and is never written to disk (the app has one user).
/// It is stored as a copy, and the configured options are never mutated, so
/// <see cref="Reset"/> returns to whatever the configuration says at that moment, reloads included.
/// Thread-safe; registered as a singleton.
/// Decision: docs/adr/0013-session-settings-and-export.md
/// </summary>
public sealed class SessionModelOptionsProvider(IOptionsMonitor<ModelOptions> options) : IModelOptionsProvider
{
    private volatile ModelOptions? sessionOverride;

    /// <inheritdoc />
    public ModelOptions Current => sessionOverride ?? options.CurrentValue;

    /// <summary>The options bound from configuration, whether or not an override is set.</summary>
    public ModelOptions Configured => options.CurrentValue;

    /// <summary>True while a session override is in effect.</summary>
    public bool IsOverridden => sessionOverride is not null;

    /// <summary>Uses a copy of <paramref name="session"/> for every following call, until <see cref="Reset"/>.</summary>
    public void SetOverride(ModelOptions session)
    {
        ArgumentNullException.ThrowIfNull(session);
        sessionOverride = session.Copy();
    }

    /// <summary>Drops the session override; the next call uses the configured options again.</summary>
    public void Reset() => sessionOverride = null;
}

/// <summary>
/// Wiring for the model endpoint client, shared by <c>Program.cs</c> and the tests so both build
/// the configuration the same way.
/// Decision: docs/adr/0009-model-endpoint-client.md
/// </summary>
public static class ModelClientSetup
{
    /// <summary>Prefix of the environment variables that override the configuration.</summary>
    public const string EnvironmentPrefix = "INVOICECHECK_";

    /// <summary>
    /// Adds the environment variables starting with <see cref="EnvironmentPrefix"/> as the last
    /// configuration source, so they win over <c>appsettings.json</c>:
    /// <c>INVOICECHECK_MODEL__BASEURL</c> sets <c>Model:BaseUrl</c>.
    /// </summary>
    public static IConfigurationBuilder AddInvoiceCheckEnvironmentVariables(this IConfigurationBuilder builder) =>
        builder.AddEnvironmentVariables(EnvironmentPrefix);

    /// <summary>
    /// Binds <see cref="ModelOptions"/> from the <c>Model</c> section, registers
    /// <see cref="SessionModelOptionsProvider"/> as the singleton <see cref="IModelOptionsProvider"/>
    /// (one instance for both service types) and <see cref="OpenAiCompatibleClient"/> as a typed
    /// <see cref="HttpClient"/> for <see cref="IModelClient"/>. The client enforces
    /// <see cref="ModelOptions.TimeoutSeconds"/> per call, so the <see cref="HttpClient"/>'s own
    /// timeout is switched off.
    /// </summary>
    public static IServiceCollection AddModelClient(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ModelOptions>(configuration.GetSection(ModelOptions.SectionName));
        services.AddSingleton<SessionModelOptionsProvider>();
        services.AddSingleton<IModelOptionsProvider>(provider => provider.GetRequiredService<SessionModelOptionsProvider>());
        services.AddHttpClient<IModelClient, OpenAiCompatibleClient>(client => client.Timeout = Timeout.InfiniteTimeSpan);
        return services;
    }
}
