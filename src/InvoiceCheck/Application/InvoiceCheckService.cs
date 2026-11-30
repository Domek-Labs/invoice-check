using InvoiceCheck.Extraction;
using InvoiceCheck.Validation;

namespace InvoiceCheck.Application;

/// <summary>
/// Checks one invoice: PDF → text (<see cref="PdfTextReader"/>) → the model's proposal
/// (<see cref="InvoiceExtractor"/>) → every rule of the injected <see cref="RuleSet"/> →
/// <see cref="CheckReport"/>. The model proposes, code decides: the report shows a value as
/// <c>Pass</c> only when a rule positively checked it.
/// <para>
/// A model answer that does not match the schema gives an <c>Unreadable</c> report. Everything
/// else that goes wrong propagates: <see cref="InvoiceReadException"/> and
/// <see cref="NoTextLayerException"/> from the reader, <see cref="ModelCallException"/> and
/// <see cref="ModelConfigurationException"/> from the model client, and
/// <see cref="OperationCanceledException"/> on cancellation.
/// </para>
/// Decision: docs/adr/0011-extraction-pipeline.md
/// </summary>
public sealed class InvoiceCheckService(PdfTextReader reader, InvoiceExtractor extractor, RuleSet rules)
{
    /// <summary>Reads, extracts and checks the invoice in <paramref name="pdf"/> (read to the end, not disposed).</summary>
    public async Task<CheckReport> CheckAsync(Stream pdf, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdf);

        var sourceText = reader.Read(pdf);
        var proposal = await extractor.ExtractAsync(sourceText, cancellationToken);
        if (proposal.Invoice is not { } invoice)
        {
            return CheckReport.Unreadable(sourceText, proposal.UnreadableReason!);
        }

        return CheckReport.Checked(invoice, sourceText, rules.Run(invoice, sourceText));
    }
}
