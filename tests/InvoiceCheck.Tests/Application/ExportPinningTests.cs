using InvoiceCheck.Application;
using InvoiceCheck.Extraction;
using InvoiceCheck.Tests.Fakes;
using InvoiceCheck.Tests.Fixtures;
using InvoiceCheck.Validation;

namespace InvoiceCheck.Tests.Application;

/// <summary>
/// Pins the JSON and CSV download of every fixture invoice byte for byte against stored output in
/// <c>tests/InvoiceCheck.Tests/Fixtures/exports/</c>. The stored files were written from the code
/// before the typed field path refactoring, so a refactoring that changes any report, path,
/// section, status or reason fails here. Every invoice is invented; nothing calls a model.
/// Decision: docs/adr/0013-session-settings-and-export.md
/// </summary>
public class ExportPinningTests
{
    public static TheoryData<string> Fixtures => new() { "sample", "exempt", "unplaced" };

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task JsonDownloadIsByteIdenticalToTheStoredOutput(string fixture)
    {
        var report = await Report(fixture);

        Assert.Equal(Expected(fixture, "json"), ReportExporter.JsonBytes(report));
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task CsvDownloadIsByteIdenticalToTheStoredOutput(string fixture)
    {
        var report = await Report(fixture);

        Assert.Equal(Expected(fixture, "csv"), ReportExporter.CsvBytes(report));
    }

    private static async Task<CheckReport> Report(string fixture)
    {
        switch (fixture)
        {
            case "sample":
                return await Pipeline(SampleInvoice.Pdf(), SampleInvoice.Answer().ToJsonString());
            case "exempt":
                return await Pipeline(ExemptInvoice.Pdf(), ExemptInvoice.Answer().ToJsonString());
            case "unplaced":
                var invoice = UnplacedInvoice.Invoice();
                return CheckReport.Checked(invoice, UnplacedInvoice.Source, DefaultRules.Create().Run(invoice, UnplacedInvoice.Source));
            default:
                throw new ArgumentOutOfRangeException(nameof(fixture), fixture, "Unknown fixture.");
        }
    }

    private static async Task<CheckReport> Pipeline(byte[] pdf, string answer)
    {
        using var stream = new MemoryStream(pdf);
        var service = new InvoiceCheckService(new PdfTextReader(), new InvoiceExtractor(new FakeModelClient(answer)), DefaultRules.Create());
        return await service.CheckAsync(stream);
    }

    private static byte[] Expected(string fixture, string extension) =>
        File.ReadAllBytes(Path.Combine(RepositoryRoot(), "tests", "InvoiceCheck.Tests", "Fixtures", "exports", $"{fixture}.{extension}"));

    /// <summary>Tests run from <c>bin/</c>; the repository root is the first parent holding the solution.</summary>
    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "InvoiceCheck.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("InvoiceCheck.sln not found above " + AppContext.BaseDirectory);
    }
}
