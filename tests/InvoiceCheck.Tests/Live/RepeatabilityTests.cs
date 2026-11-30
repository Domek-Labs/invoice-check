using InvoiceCheck.Application;
using InvoiceCheck.Extraction;
using InvoiceCheck.Tests.Fixtures;
using InvoiceCheck.Validation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace InvoiceCheck.Tests.Live;

// The optional repeatability test: the synthetic sample invoice, ten times through the real pipeline
// against the configured model endpoint. Skipped unless INVOICECHECK_LIVE=1; never runs in CI.
// The endpoint comes from the INVOICECHECK_MODEL__* environment variables only; appsettings.json is
// not read. Without a base URL or model the first run fails with the ModelConfigurationException
// message, which names the missing key.
// Decision: docs/adr/0018-live-repeatability-test.md
[Trait("Category", "Live")]
public class RepeatabilityTests(ITestOutputHelper output)
{
    /// <summary>How many times the invoice is checked.</summary>
    public const int Runs = 10;

    [LiveFact]
    public async Task TheSampleInvoiceCheckedTenTimesGivesByteIdenticalReports()
    {
        var configuration = new ConfigurationBuilder().AddInvoiceCheckEnvironmentVariables().Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddModelClient(configuration);
        using var provider = services.BuildServiceProvider();
        var service = new InvoiceCheckService(
            new PdfTextReader(),
            new InvoiceExtractor(provider.GetRequiredService<IModelClient>()),
            DefaultRules.Create());

        var pdf = SampleInvoice.Pdf();
        var serialized = new List<string>(Runs);
        for (var run = 1; run <= Runs; run++)
        {
            using var stream = new MemoryStream(pdf);
            var report = await service.CheckAsync(stream);
            output.WriteLine(ReportComparison.Summary(run, report));
            serialized.Add(CheckReportJson.Serialize(report));
        }

        var result = ReportComparison.Compare(serialized);
        output.WriteLine(result.Message);
        Assert.True(result.Identical, result.Message);
    }
}
