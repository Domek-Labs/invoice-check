namespace InvoiceCheck.Extraction;

/// <summary>
/// Turns invoice text into an invoice proposal: sends the extraction prompt
/// (<see cref="ExtractionPrompts.ExtractInvoice"/>) as the system prompt, the invoice text
/// unchanged as the user prompt and <see cref="InvoiceSchema.Json"/> as the schema to the
/// <see cref="IModelClient"/>, and maps the answer with <see cref="InvoiceSchema.Parse"/>. An
/// answer that does not match the schema is returned as unreadable, not thrown; exceptions of the
/// client (<see cref="ModelCallException"/>, <see cref="ModelConfigurationException"/>,
/// <see cref="OperationCanceledException"/>) propagate. Nothing it returns is trusted yet: the
/// rules decide (ADR 0007).
/// Decision: docs/adr/0011-extraction-pipeline.md
/// </summary>
public sealed class InvoiceExtractor(IModelClient client)
{
    /// <summary>Asks the model for the invoice fields of <paramref name="sourceText"/>.</summary>
    public async Task<InvoiceParseResult> ExtractAsync(string sourceText, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceText);

        var answer = await client.CompleteJsonAsync(ExtractionPrompts.ExtractInvoice, sourceText, InvoiceSchema.Json, cancellationToken);
        return InvoiceSchema.Parse(answer);
    }
}
