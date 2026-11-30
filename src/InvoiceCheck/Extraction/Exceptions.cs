namespace InvoiceCheck.Extraction;

/// <summary>
/// An invoice file could not be read. The message is fixed, English and user-facing: it contains
/// no stack trace, path or document text. The original library exception, if any, is kept as
/// <see cref="Exception.InnerException"/>.
/// Decision: docs/adr/0008-pdf-text-reading.md
/// </summary>
public class InvoiceReadException : Exception
{
    /// <summary>Message for an empty stream, a file that is not a PDF, or a corrupt PDF.</summary>
    public const string NotAPdfMessage = "This file could not be read as a PDF.";

    /// <summary>Message for a PDF that requires a password.</summary>
    public const string PasswordProtectedMessage = "This PDF is password-protected.";

    /// <summary>Creates the exception with a fixed user-facing message.</summary>
    public InvoiceReadException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// The PDF has fewer than <see cref="PdfTextReader.MinimumNonWhitespaceCharacters"/>
/// non-whitespace characters of text over all pages, so it is treated as a scan without a text
/// layer.
/// Decision: docs/adr/0008-pdf-text-reading.md
/// </summary>
public sealed class NoTextLayerException : InvoiceReadException
{
    /// <summary>The fixed user-facing message.</summary>
    public const string NoTextLayerMessage = "This PDF has no text layer. Scanned invoices are not supported.";

    /// <summary>Creates the exception with its fixed message.</summary>
    public NoTextLayerException()
        : base(NoTextLayerMessage)
    {
    }
}
