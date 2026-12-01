namespace InvoiceCheck.Extraction;

/// <summary>
/// The one accessor for the extraction prompt. The text lives only in
/// <c>src/InvoiceCheck/Extraction/Prompts/extract-invoice.md</c>, which is an embedded resource;
/// no prompt text appears in C# source.
/// Decision: docs/adr/0011-extraction-pipeline.md
/// </summary>
public static class ExtractionPrompts
{
    /// <summary>Manifest name of the embedded prompt file.</summary>
    public const string ExtractInvoiceResource = "InvoiceCheck.Extraction.Prompts.extract-invoice.md";

    private static readonly Lazy<string> Cached = new(() => Load(ExtractInvoiceResource));

    /// <summary>The system prompt for extracting an invoice, read from the embedded file once.</summary>
    public static string ExtractInvoice => Cached.Value;

    private static string Load(string resource)
    {
        using var stream = typeof(ExtractionPrompts).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Embedded resource {resource} is missing from the build.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
