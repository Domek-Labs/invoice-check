using System.Globalization;
using System.IO.Compression;
using System.Text;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace InvoiceCheck.Tests.Fixtures;

/// <summary>
/// Generates synthetic fixture PDFs in code, so no PDF file is committed. Every text is invented.
/// Decision: docs/adr/0008-pdf-text-reading.md
/// </summary>
public static class FixturePdf
{
    /// <summary>Lines of the first page of <see cref="TwoPages"/>, top to bottom.</summary>
    public static readonly IReadOnlyList<string> TwoPagesFirstPageLines =
    [
        "Invoice 2026-0042",
        "Sample Supplier Ltd",
        "Total EUR 120,00",
    ];

    /// <summary>Lines of the second page of <see cref="TwoPages"/>, top to bottom.</summary>
    public static readonly IReadOnlyList<string> TwoPagesSecondPageLines =
    [
        "Terms of payment",
        "Due within 14 days",
    ];

    /// <summary>
    /// A two-page PDF with the lines <see cref="TwoPagesFirstPageLines"/> and
    /// <see cref="TwoPagesSecondPageLines"/>, one text run per line.
    /// </summary>
    public static byte[] TwoPages()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        AddLines(builder.AddPage(PageSize.A4), font, TwoPagesFirstPageLines);
        AddLines(builder.AddPage(PageSize.A4), font, TwoPagesSecondPageLines);
        return builder.Build();
    }

    /// <summary>
    /// A one-page PDF whose single line reads <c>Net amount EUR 100,00</c> left to right, but
    /// whose words are drawn right to left. A second line below is drawn first.
    /// </summary>
    public static byte[] WordsOutOfDrawingOrder()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("below", 12, new PdfPoint(50, 680), font);
        page.AddText("100,00", 12, new PdfPoint(260, 700), font);
        page.AddText("EUR", 12, new PdfPoint(200, 700), font);
        page.AddText("amount", 12, new PdfPoint(110, 700), font);
        page.AddText("Net", 12, new PdfPoint(50, 700), font);
        return builder.Build();
    }

    /// <summary>
    /// A one-page PDF with two words whose baselines differ by 0.5 pt, less than
    /// <c>PdfTextReader.BaselineTolerance</c>. The right-hand word <c>Second</c> is drawn first and
    /// placed higher than the left-hand word <c>FirstWordLeftHere</c>, so the line reads
    /// <c>FirstWordLeftHere Second</c> only if both words are grouped into one line and ordered
    /// left to right.
    /// </summary>
    public static byte[] BaselinesWithinTolerance()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("Second", 12, new PdfPoint(200, 700.5), font);
        page.AddText("FirstWordLeftHere", 12, new PdfPoint(50, 700), font);
        return builder.Build();
    }

    /// <summary>
    /// A one-page PDF with the word <c>Second</c> at x=200 on a baseline 1.5 pt above the
    /// baseline of the word <c>Tail</c> at x=300, more than <c>PdfTextReader.BaselineTolerance</c>,
    /// so they are two lines. <c>Tail</c> is 0.5 pt above <c>FirstWordLeftHere</c> at x=50 and
    /// shares its line. The words are drawn top-right first and the left-hand word last.
    /// </summary>
    public static byte[] BaselinesBeyondTolerance()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("Second", 12, new PdfPoint(200, 702), font);
        page.AddText("Tail", 12, new PdfPoint(300, 700.5), font);
        page.AddText("FirstWordLeftHere", 12, new PdfPoint(50, 700), font);
        return builder.Build();
    }

    /// <summary>A one-page PDF with <paramref name="text"/> as its single line.</summary>
    public static byte[] SingleLine(string text)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(PageSize.A4).AddText(text, 12, new PdfPoint(50, 750), font);
        return builder.Build();
    }

    /// <summary>A one-page PDF that carries only an image, no text.</summary>
    public static byte[] ImageOnly()
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage(PageSize.A4).AddPng(TinyPng(), new PdfRectangle(50, 600, 250, 800));
        return builder.Build();
    }

    /// <summary>A one-page PDF whose page has no content at all.</summary>
    public static byte[] EmptyPage()
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage(PageSize.A4);
        return builder.Build();
    }

    /// <summary>
    /// A hand-written one-page PDF whose trailer carries a Standard security handler
    /// (<c>/V 1 /R 2</c>) whose <c>/U</c> entry does not match the empty password, so opening
    /// it requires a password.
    /// </summary>
    public static byte[] PasswordProtected()
    {
        var o = new string('7', 64);
        var u = new string('3', 64);
        var id = "00112233445566778899AABBCCDDEEFF";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>",
            $"<< /Filter /Standard /V 1 /R 2 /O <{o}> /U <{u}> /P -4 >>",
        ];

        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = pdf.Length;
        pdf.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            pdf.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        pdf.Append(CultureInfo.InvariantCulture,
            $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R /Encrypt 4 0 R /ID [<{id}> <{id}>] >>\n");
        pdf.Append(CultureInfo.InvariantCulture, $"startxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static void AddLines(PdfPageBuilder page, PdfDocumentBuilder.AddedFont font, IReadOnlyList<string> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            page.AddText(lines[i], 12, new PdfPoint(50, 750 - (i * 20)), font);
        }
    }

    /// <summary>A 2×2 pixel RGB PNG, built from its chunks.</summary>
    private static byte[] TinyPng()
    {
        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        // Width 2, height 2, bit depth 8, colour type 2 (RGB), compression, filter, interlace 0.
        WriteChunk(png, "IHDR", [0, 0, 0, 2, 0, 0, 0, 2, 8, 2, 0, 0, 0]);

        byte[] rows =
        [
            0, 0x20, 0x40, 0x80, 0xFF, 0xFF, 0xFF,
            0, 0xFF, 0xFF, 0xFF, 0x20, 0x40, 0x80,
        ];
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(rows);
        }

        WriteChunk(png, "IDAT", compressed.ToArray());
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream png, string type, byte[] data)
    {
        var typeBytes = Encoding.ASCII.GetBytes(type);
        WriteBigEndian(png, (uint)data.Length);
        png.Write(typeBytes);
        png.Write(data);
        WriteBigEndian(png, Crc32([.. typeBytes, .. data]));
    }

    private static void WriteBigEndian(Stream stream, uint value)
    {
        stream.Write([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }
}
