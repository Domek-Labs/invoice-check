namespace InvoiceCheck.Extraction;

/// <summary>
/// Asks a language model for a JSON answer that follows a given JSON schema.
/// Decision: docs/adr/0009-model-endpoint-client.md
/// </summary>
public interface IModelClient
{
    /// <summary>
    /// Sends the two prompts and the schema and returns the model's answer. The answer is
    /// guaranteed to parse as JSON; whether it matches the schema is the caller's check.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="jsonSchema"/> is not valid JSON.</exception>
    /// <exception cref="ModelConfigurationException">The endpoint options are incomplete or invalid.</exception>
    /// <exception cref="ModelCallException">The call failed or the answer is unusable.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
    Task<string> CompleteJsonAsync(string systemPrompt, string userPrompt, string jsonSchema, CancellationToken ct);
}
