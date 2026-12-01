using System.Globalization;
using System.Text.RegularExpressions;
using InvoiceCheck.Validation.Rules;

namespace InvoiceCheck.Extraction;

/// <summary>
/// The one accessor for the extraction prompt. The text lives only in
/// <c>src/InvoiceCheck/Extraction/Prompts/extract-invoice.md</c>, which is an embedded resource;
/// no prompt text appears in C# source. The file carries the placeholders
/// <c>{{maxQuoteLength}}</c> and <c>{{maxQuoteLines}}</c>, filled at load time from
/// <see cref="SourceQuoteRule.MaxQuoteLength"/> and <see cref="SourceQuoteRule.MaxQuoteLines"/>,
/// so the limits the model is asked for are the limits the rule checks.
/// Decision: docs/adr/0011-extraction-pipeline.md, docs/adr/0014-quote-scope.md (quote limits)
/// </summary>
public static class ExtractionPrompts
{
    /// <summary>Manifest name of the embedded prompt file.</summary>
    public const string ExtractInvoiceResource = "InvoiceCheck.Extraction.Prompts.extract-invoice.md";

    /// <summary>Placeholder in the prompt file for the longest accepted quote, in characters.</summary>
    public const string MaxQuoteLengthPlaceholder = "{{maxQuoteLength}}";

    /// <summary>Placeholder in the prompt file for the most lines a quote may span.</summary>
    public const string MaxQuoteLinesPlaceholder = "{{maxQuoteLines}}";

    // Any {{name}} left after filling: a placeholder the fill does not know.
    private static readonly Regex Placeholder = new(@"\{\{[^{}]*\}\}", RegexOptions.CultureInvariant);

    private static readonly Lazy<string> Cached = new(() =>
        Fill(Load(ExtractInvoiceResource), SourceQuoteRule.MaxQuoteLength, SourceQuoteRule.MaxQuoteLines));

    /// <summary>
    /// The system prompt for extracting an invoice, read from the embedded file once, with the
    /// quote limits of <see cref="SourceQuoteRule"/> filled in.
    /// </summary>
    public static string ExtractInvoice => Cached.Value;

    /// <summary>
    /// Replaces <see cref="MaxQuoteLengthPlaceholder"/> and <see cref="MaxQuoteLinesPlaceholder"/>
    /// in <paramref name="template"/> with the given numbers, written in invariant culture.
    /// </summary>
    /// <exception cref="InvalidOperationException">A <c>{{…}}</c> placeholder remains after filling.</exception>
    public static string Fill(string template, int maxQuoteLength, int maxQuoteLines)
    {
        ArgumentNullException.ThrowIfNull(template);

        var filled = template
            .Replace(MaxQuoteLengthPlaceholder, maxQuoteLength.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(MaxQuoteLinesPlaceholder, maxQuoteLines.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

        var left = Placeholder.Match(filled);
        if (left.Success)
        {
            throw new InvalidOperationException($"The prompt has an unfilled placeholder {left.Value}.");
        }

        return filled;
    }

    private static string Load(string resource)
    {
        using var stream = typeof(ExtractionPrompts).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Embedded resource {resource} is missing from the build.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
