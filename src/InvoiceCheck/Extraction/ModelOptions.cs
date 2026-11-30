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

/// <summary>Default provider: returns the options bound from configuration.</summary>
public sealed class ConfiguredModelOptionsProvider(IOptionsMonitor<ModelOptions> options) : IModelOptionsProvider
{
    /// <inheritdoc />
    public ModelOptions Current => options.CurrentValue;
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
    /// Binds <see cref="ModelOptions"/> from the <c>Model</c> section, registers the default
    /// <see cref="IModelOptionsProvider"/> and <see cref="OpenAiCompatibleClient"/> as a typed
    /// <see cref="HttpClient"/> for <see cref="IModelClient"/>. The client enforces
    /// <see cref="ModelOptions.TimeoutSeconds"/> per call, so the <see cref="HttpClient"/>'s own
    /// timeout is switched off.
    /// </summary>
    public static IServiceCollection AddModelClient(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ModelOptions>(configuration.GetSection(ModelOptions.SectionName));
        services.AddSingleton<IModelOptionsProvider, ConfiguredModelOptionsProvider>();
        services.AddHttpClient<IModelClient, OpenAiCompatibleClient>(client => client.Timeout = Timeout.InfiniteTimeSpan);
        return services;
    }
}
