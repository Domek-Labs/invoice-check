namespace InvoiceCheck.Extraction;

/// <summary>
/// A call to the model endpoint failed or returned an unusable answer. The message names the
/// cause; it never contains the API key or the response body.
/// Decision: docs/adr/0009-model-endpoint-client.md
/// </summary>
public sealed class ModelCallException : Exception
{
    /// <summary>Message when the endpoint cannot be reached.</summary>
    public const string ConnectionFailedMessage = "Model endpoint could not be reached";

    /// <summary>Message when the response has no <c>choices[0].message.content</c> string.</summary>
    public const string MissingContentMessage = "Model endpoint response has no choices[0].message.content";

    /// <summary>Message when the model's answer does not parse as JSON.</summary>
    public const string ContentNotJsonMessage = "Model answer is not valid JSON";

    /// <summary>Creates the exception.</summary>
    public ModelCallException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }

    /// <summary>Message for a non-success HTTP status.</summary>
    public static string HttpStatusMessage(int statusCode) => $"Model endpoint returned HTTP {statusCode}";

    /// <summary>Message for a call that took longer than the configured timeout.</summary>
    public static string TimeoutMessage(int seconds) => $"Model endpoint did not answer within {seconds} s";
}

/// <summary>
/// The model endpoint options are incomplete or invalid. The message names the configuration key.
/// Decision: docs/adr/0009-model-endpoint-client.md
/// </summary>
public sealed class ModelConfigurationException : Exception
{
    /// <summary>Creates the exception.</summary>
    public ModelConfigurationException(string message)
        : base(message)
    {
    }

    /// <summary>Message for a key without a value, e.g. <c>Model:BaseUrl is not set</c>.</summary>
    public static string NotSetMessage(string key) => $"{key} is not set";
}
