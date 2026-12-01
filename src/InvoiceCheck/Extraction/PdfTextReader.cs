using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Exceptions;

namespace InvoiceCheck.Extraction;

/// <summary>
/// Reads the text of a PDF invoice deterministically, so the model and the source-quote rule see
/// the same text. Per page: words grouped into lines by baseline (within
/// <see cref="BaselineTolerance"/> points), lines top to bottom, words within a line left to right
/// separated by one space, lines joined by <c>\n</c>. Pages are joined by a single <c>\f</c>;
/// there is no <c>\f</c> after the last page and no trailing newline. The output depends only on
/// the bytes of the PDF.
/// Decision: docs/adr/0008-pdf-text-reading.md
/// </summary>
public sealed class PdfTextReader
{
    /// <summary>
    /// A PDF with fewer non-whitespace characters than this over all pages has no text layer.
    /// </summary>
    public const int MinimumNonWhitespaceCharacters = 20;

    /// <summary>
    /// Two words belong to the same line when their baselines differ from the line's first
    /// (topmost) baseline by at most this many PDF points.
    /// </summary>
    public const double BaselineTolerance = 1.0;

    /// <summary>
    /// Reads the stream to the end (without disposing it) and returns the text of all pages.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="pdf"/> is <c>null</c>.</exception>
    /// <exception cref="NoTextLayerException">The PDF has no text layer.</exception>
    /// <exception cref="InvoiceReadException">The file is empty, not a PDF, corrupt or encrypted.</exception>
    public string Read(Stream pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);

        var bytes = ReadAll(pdf);
        if (!StartsWithPdfHeader(bytes))
        {
            throw new InvoiceReadException(InvoiceReadException.NotAPdfMessage);
        }

        string text;
        try
        {
            text = ExtractText(bytes);
        }
        catch (PdfDocumentEncryptedException e)
        {
            throw new InvoiceReadException(InvoiceReadException.PasswordProtectedMessage, e);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new InvoiceReadException(InvoiceReadException.NotAPdfMessage, e);
        }

        if (CountNonWhitespace(text) < MinimumNonWhitespaceCharacters)
        {
            throw new NoTextLayerException();
        }

        return text;
    }

    /// <summary>
    /// <c>true</c> when <paramref name="bytes"/> start with <c>%PDF-</c> at byte 0. The one check
    /// of whether bytes are a PDF: the reader and the upload page both use it. Leading bytes
    /// before the header are not accepted, although ISO 32000-1 tolerates some: an invoice
    /// produced by software does not carry them.
    /// </summary>
    public static bool StartsWithPdfHeader(ReadOnlySpan<byte> bytes) => bytes.StartsWith("%PDF-"u8);

    // A memory stream at its start that exposes its whole buffer (the upload page hands one over)
    // is used as it is, without a copy; any other stream is copied once.
    private static byte[] ReadAll(Stream pdf)
    {
        if (pdf is MemoryStream memory
            && memory.Position == 0
            && memory.TryGetBuffer(out var exposed)
            && exposed.Array is { } array
            && exposed.Offset == 0
            && exposed.Count == array.Length)
        {
            memory.Position = memory.Length;
            return array;
        }

        using var buffer = new MemoryStream();
        pdf.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static string ExtractText(byte[] bytes)
    {
        using var document = PdfDocument.Open(bytes);
        var pages = new List<string>(document.NumberOfPages);
        foreach (var page in document.GetPages())
        {
            pages.Add(PageText(page));
        }

        return string.Join('\f', pages);
    }

    private static string PageText(Page page)
    {
        // Top to bottom (PDF y grows upwards), then left to right; OrderBy is stable, so ties
        // keep the library's order, which depends only on the bytes.
        var words = page.GetWords()
            .Where(w => !string.IsNullOrWhiteSpace(w.Text))
            .Select(w => (Baseline: w.Letters[0].StartBaseLine.Y, Left: w.BoundingBox.Left, w.Text))
            .OrderByDescending(w => w.Baseline)
            .ThenBy(w => w.Left)
            .ToList();

        var lines = new List<string>();
        var index = 0;
        while (index < words.Count)
        {
            var anchor = words[index].Baseline;
            var line = new List<(double Baseline, double Left, string Text)>();
            while (index < words.Count && anchor - words[index].Baseline <= BaselineTolerance)
            {
                line.Add(words[index]);
                index++;
            }

            lines.Add(string.Join(' ', line.OrderBy(w => w.Left).Select(w => w.Text)));
        }

        return string.Join('\n', lines);
    }

    private static int CountNonWhitespace(string text)
    {
        var count = 0;
        foreach (var c in text)
        {
            if (!char.IsWhiteSpace(c))
            {
                count++;
            }
        }

        return count;
    }
}
