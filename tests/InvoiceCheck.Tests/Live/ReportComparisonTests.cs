using System.Reflection;
using System.Text.Json.Nodes;
using InvoiceCheck.Application;
using InvoiceCheck.Extraction;
using InvoiceCheck.Tests.Fakes;
using InvoiceCheck.Tests.Fixtures;
using InvoiceCheck.Validation;

namespace InvoiceCheck.Tests.Live;

// Plain tests of the live test's comparison helper and opt-in switch. They run in every test run
// and in CI: the model answers come from FakeModelClient, no test calls a model or the network.
// Decision: docs/adr/0018-live-repeatability-test.md
public class ReportComparisonTests
{
    private static async Task<string> Serialized(JsonNode answer)
    {
        var service = new InvoiceCheckService(
            new PdfTextReader(),
            new InvoiceExtractor(new FakeModelClient(answer.ToJsonString())),
            DefaultRules.Create());
        using var pdf = new MemoryStream(SampleInvoice.Pdf());
        return CheckReportJson.Serialize(await service.CheckAsync(pdf));
    }

    // A truncated supplier name still passes every rule (ADR 0014, "What still passes"), so the
    // two reports differ in that one value only.
    private static JsonObject AnswerWithTruncatedSupplierName()
    {
        var answer = SampleInvoice.Answer();
        answer["supplier"]!["name"] = new JsonObject { ["value"] = "Sample Supplier", ["sourceQuote"] = "Sample Supplier Ltd" };
        return answer;
    }

    private static int IndexOfPath(string path) => SampleInvoice.Paths.ToList().IndexOf(path);

    [Fact]
    public async Task TwoRunsWithTheSameFakeAnswerAreReportedIdentical()
    {
        var runs = new[] { await Serialized(SampleInvoice.Answer()), await Serialized(SampleInvoice.Answer()) };

        var result = ReportComparison.Compare(runs);

        Assert.True(result.Identical);
        Assert.Null(result.FirstDifferingRun);
        Assert.Null(result.FirstDifferingPath);
        Assert.Equal("All runs are byte-identical.", result.Message);
    }

    [Fact]
    public async Task TwoRunsDifferingInOneValueAreReportedWithThatValuesJsonPath()
    {
        var runs = new[] { await Serialized(SampleInvoice.Answer()), await Serialized(AnswerWithTruncatedSupplierName()) };

        var result = ReportComparison.Compare(runs);

        Assert.False(result.Identical);
        Assert.Equal(2, result.FirstDifferingRun);
        Assert.Equal(2, IndexOfPath("Supplier.Name"));
        Assert.Equal("$.values[2].value", result.FirstDifferingPath);
        Assert.Equal("Run 2 differs from run 1 at $.values[2].value.", result.Message);
    }

    [Fact]
    public async Task TheMessageNamesTheFirstDifferingRunAndNeverTheModelAnswer()
    {
        var same = await Serialized(SampleInvoice.Answer());
        var runs = new[] { same, same, await Serialized(AnswerWithTruncatedSupplierName()), same };

        var result = ReportComparison.Compare(runs);

        Assert.Equal(3, result.FirstDifferingRun);
        Assert.DoesNotContain("Sample Supplier", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ASingleRunIsIdenticalAndNoRunIsRejected()
    {
        Assert.True(ReportComparison.Compare(["{}"]).Identical);
        Assert.Throws<ArgumentException>(() => ReportComparison.Compare([]));
    }

    [Theory]
    [InlineData("""{"a":1,"b":[1,2]}""", """{"a":1,"b":[1,3]}""", "$.b[1]")]
    [InlineData("""{"a":1,"b":[1,2]}""", """{"a":1,"b":[1]}""", "$.b[1]")]
    [InlineData("""{"a":1,"b":[1]}""", """{"a":1,"b":[1,2]}""", "$.b[1]")]
    [InlineData("""{"a":1,"b":2}""", """{"a":1,"c":2}""", "$")]
    [InlineData("""{"a":{"x":null}}""", """{"a":{"x":"1"}}""", "$.a.x")]
    [InlineData("""{"a":{"x":1}}""", """{"a":{"x":1,"y":2}}""", "$.a")]
    [InlineData("""{"a":1}""", """{ "a": 1 }""", "$")]
    [InlineData("""{"a":1}""", "not json", "$")]
    public void FirstDifferingPathNamesTheFirstDifferenceInDocumentOrder(string expected, string actual, string path)
    {
        Assert.Equal(path, ReportComparison.FirstDifferingPath(expected, actual));
    }

    [Fact]
    public async Task TheSummaryPrintsTheStatusAndTheCountPerValueStatus()
    {
        var service = new InvoiceCheckService(
            new PdfTextReader(),
            new InvoiceExtractor(new FakeModelClient(SampleInvoice.Answer().ToJsonString())),
            DefaultRules.Create());
        using var pdf = new MemoryStream(SampleInvoice.Pdf());
        var report = await service.CheckAsync(pdf);

        Assert.Equal(
            $"Run 1: status Valid; values: Pass {SampleInvoice.Paths.Count - 1}, Fail 0, Missing 1, Unchecked (Not checked) 0, Unplaced (Line not confirmed) 0",
            ReportComparison.Summary(1, report));
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("true", false)]
    [InlineData(" 1", false)]
    public void OnlyTheExactValueOneSwitchesLiveTestsOn(string? value, bool enabled)
    {
        Assert.Equal(enabled, LiveFactAttribute.IsEnabled(value));
    }

    [Fact]
    public void TheRepeatabilityTestIsALiveFactInTheLiveCategory()
    {
        var method = typeof(RepeatabilityTests).GetMethod(nameof(RepeatabilityTests.TheSampleInvoiceCheckedTenTimesGivesByteIdenticalReports))!;
        Assert.NotNull(method.GetCustomAttribute<LiveFactAttribute>());

        var trait = typeof(RepeatabilityTests).GetCustomAttributesData()
            .Single(a => a.AttributeType == typeof(TraitAttribute));
        Assert.Equal(["Category", "Live"], trait.ConstructorArguments.Select(a => (string)a.Value!));
        Assert.Equal(10, RepeatabilityTests.Runs);
        Assert.DoesNotContain("http", LiveFactAttribute.SkipReason, StringComparison.OrdinalIgnoreCase);
    }
}
