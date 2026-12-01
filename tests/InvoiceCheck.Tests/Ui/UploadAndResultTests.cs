using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using InvoiceCheck.Application;
using InvoiceCheck.Domain;
using InvoiceCheck.Extraction;
using InvoiceCheck.Pages;
using InvoiceCheck.Tests.Fakes;
using InvoiceCheck.Tests.Fixtures;
using InvoiceCheck.Validation;
using InvoiceCheck.Validation.Rules;
using InvoiceCheck.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace InvoiceCheck.Tests.Ui;

/// <summary>
/// Upload, result page and error messages, end to end through the in-memory test server in the
/// <c>Production</c> environment. The model is a <see cref="FakeModelClient"/>; every invoice is
/// invented (<see cref="SampleInvoice"/>, <see cref="FixturePdf"/>). No test calls a model or the network.
/// Decision: docs/adr/0012-upload-and-result-view.md
/// </summary>
public partial class UploadAndResultTests
{
    [GeneratedRegex("""name="__RequestVerificationToken" type="hidden" value="([^"]+)" """)]
    private static partial Regex AntiforgeryToken();

    [GeneratedRegex("""^/Result/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})$""")]
    private static partial Regex ResultLocation();

    [GeneratedRegex("""<td class="cell-status">(.*?)</td>""", RegexOptions.Singleline)]
    private static partial Regex StatusCell();

    [GeneratedRegex("""^<span class="status (status-[a-z]+)">([^<]+)</span>$""")]
    private static partial Regex StatusSpan();

    [GeneratedRegex("""<tr>(.*?)</tr>""", RegexOptions.Singleline)]
    private static partial Regex Row();

    [GeneratedRegex("""<th scope="row" class="cell-path">([^<]*)</th>""")]
    private static partial Regex RowPath();

    [GeneratedRegex("""<td class="cell-reasons">([^<]*)</td>""")]
    private static partial Regex RowReasons();

    [GeneratedRegex("""<span class="status status-badge (status-[a-z]+)">([^<]+)</span>""")]
    private static partial Regex Badge();

    // ---- upload and result -------------------------------------------------------------------

    [Fact]
    public async Task UploadingAFixturePdfRendersEveryValueWithItsQuoteAndEveryRuleStatus()
    {
        using var app = App(new FakeModelClient(SampleInvoice.Answer().ToJsonString()));
        using var client = Client(app);

        var id = await UploadExpectingResult(client, SampleInvoice.Pdf());
        var report = Store(app).Get(id)!;
        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/Result/{id}"));

        Assert.Equal(ReportStatus.Valid, report.Status);
        Assert.Equal(("status-pass", "Valid"), BadgeOf(html));
        Assert.Equal(SampleInvoice.Paths, report.Values.Select(v => v.Path));
        var rows = Rows(html);
        foreach (var value in report.Values)
        {
            var row = Assert.Single(rows, r => r.Path == value.Path);
            Assert.Contains($"<td class=\"cell-value\">{value.Value}</td>", row.Html);
            Assert.Contains($"<td class=\"cell-quote\">{value.SourceQuote}</td>", row.Html);
            Assert.Equal(StatusPresentation.For(value.Status).Label, row.StatusLabel);
        }

        Assert.Equal(DefaultRules.Create().Rules.Count, report.Results.Count);
        foreach (var result in report.Results)
        {
            var row = Assert.Single(rows, r => r.Path == result.RuleId);
            Assert.Equal(StatusPresentation.For(result.Status).Label, row.StatusLabel);
            Assert.Equal(result.Reason, row.Reasons);
        }

        string[] headings = ["Parties", "Header", "Line items", "Totals", "Rule results"];
        Assert.All(headings, h => Assert.Contains($"class=\"section-title\">{h}</h2>", html));
        Assert.Contains("<th scope=\"col\">Source quote</th>", html);
    }

    [Fact]
    public async Task EveryStatusCellContainsTheStatusAsText()
    {
        using var app = App(new FakeModelClient(SampleInvoice.Answer().ToJsonString()));
        using var client = Client(app);
        var id = await UploadExpectingResult(client, SampleInvoice.Pdf());
        var report = Store(app).Get(id)!;

        var html = await client.GetStringAsync($"/Result/{id}");
        var cells = StatusCell().Matches(html);

        Assert.Equal(report.Values.Count + report.Results.Count, cells.Count);
        Assert.All(cells, cell =>
        {
            var span = StatusSpan().Match(cell.Groups[1].Value);
            Assert.True(span.Success, cell.Value);
            Assert.False(string.IsNullOrWhiteSpace(span.Groups[2].Value), cell.Value);
        });
    }

    [Fact]
    public async Task AFailingValueShowsItsReasons()
    {
        var answer = SampleInvoice.Answer();
        answer["grossTotal"] = new JsonObject { ["value"] = 145.00m, ["sourceQuote"] = "Gross total EUR 144,00" };
        using var app = App(new FakeModelClient(answer.ToJsonString()));
        using var client = Client(app);

        var id = await UploadExpectingResult(client, SampleInvoice.Pdf());
        var verdict = Assert.Single(Store(app).Get(id)!.Values, v => v.Path == "GrossTotal");
        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/Result/{id}"));

        Assert.Equal(ValueStatus.Fail, verdict.Status);
        Assert.NotEmpty(verdict.Reasons);
        var row = Assert.Single(Rows(html), r => r.Path == "GrossTotal");
        Assert.Equal(("status-fail", "Fail"), (row.StatusClass, row.StatusLabel));
        Assert.Equal(string.Join("; ", verdict.Reasons), row.Reasons);
        Assert.All(verdict.Reasons, reason => Assert.Contains(reason, row.Reasons, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnUncheckedValueIsShownAsNotCheckedAndNeverAsPass()
    {
        var rules = new RuleSet(DefaultRules.Create().Rules
            .Where(r => r.Id != RuleIds.SourceQuote)
            .Append(new ThrowingRule(RuleIds.SourceQuote)));
        var answer = SampleInvoice.Answer();
        answer["recipient"]!["address"] = new JsonObject { ["value"] = null, ["sourceQuote"] = null };
        using var app = App(new FakeModelClient(answer.ToJsonString()), rules);
        using var client = Client(app);

        var id = await UploadExpectingResult(client, SampleInvoice.Pdf());
        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/Result/{id}"));

        var valueRows = Rows(html).Where(r => r.IsValueRow).ToList();
        Assert.Equal(SampleInvoice.Paths.Order(StringComparer.Ordinal), valueRows.Select(r => r.Path).Order(StringComparer.Ordinal));
        Assert.All(valueRows, r => Assert.NotEqual("status-pass", r.StatusClass));
        var missing = Assert.Single(valueRows, r => r.Path == "Recipient.Address");
        Assert.Equal(("status-missing", "Missing"), (missing.StatusClass, missing.StatusLabel));
        var notStated = Assert.Single(valueRows, r => r.Path == SampleInvoice.NotStatedPath);
        Assert.Equal(("status-missing", "Missing"), (notStated.StatusClass, notStated.StatusLabel));
        Assert.All(valueRows.Where(r => r.Path is not "Recipient.Address" and not SampleInvoice.NotStatedPath), r =>
        {
            Assert.Equal(("status-unchecked", "Not checked"), (r.StatusClass, r.StatusLabel));
            Assert.StartsWith("source-quote: Fail:", r.Reasons, StringComparison.Ordinal);
            Assert.Contains(RuleSet.InternalErrorReason, r.Reasons, StringComparison.Ordinal);
        });
        Assert.Equal(("status-fail", "Not valid"), BadgeOf(html));
        Assert.DoesNotContain("Exception", html, StringComparison.Ordinal);
        Assert.DoesNotContain("boom", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnreadableReportShowsTheBadgeAndReasonWithoutValueTables()
    {
        using var app = App(new FakeModelClient("{}"));
        using var client = Client(app);

        var id = await UploadExpectingResult(client, SampleInvoice.Pdf());
        var report = Store(app).Get(id)!;
        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/Result/{id}"));

        Assert.Equal(ReportStatus.Unreadable, report.Status);
        Assert.Equal(("status-unchecked", "Unreadable"), BadgeOf(html));
        Assert.Contains(report.UnreadableReason!, html, StringComparison.Ordinal);
        Assert.DoesNotContain("<table", html, StringComparison.Ordinal);
        Assert.DoesNotContain("cell-status", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheUploadRedirectsToTheResultPage()
    {
        using var app = App(new FakeModelClient(SampleInvoice.Answer().ToJsonString()));
        using var client = Client(app);

        var response = await Upload(client, SampleInvoice.Pdf());

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var id = Guid.Parse(ResultLocation().Match(response.Headers.Location!.OriginalString).Groups[1].Value);
        Assert.NotNull(Store(app).Get(id));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/Result/{id}")).StatusCode);
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000001")]
    [InlineData("not-an-id")]
    public async Task AnUnknownResultIdReturns404WithAMessage(string id)
    {
        using var app = App(new FakeModelClient());
        using var client = Client(app);

        var response = await client.GetAsync($"/Result/{id}");
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("This result is no longer available. Please upload the file again.", html);
    }

    [Fact]
    public async Task After21UploadsTheFirstResultIsGone()
    {
        var fake = new FakeModelClient();
        for (var i = 0; i < ReportStore.Capacity + 1; i++)
        {
            fake.Enqueue(SampleInvoice.Answer().ToJsonString());
        }

        using var app = App(fake);
        using var client = Client(app);
        var pdf = SampleInvoice.Pdf();
        var ids = new List<Guid>();
        for (var i = 0; i < ReportStore.Capacity + 1; i++)
        {
            ids.Add(await UploadExpectingResult(client, pdf));
        }

        Assert.Equal(21, ids.Distinct().Count());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Result/{ids[0]}")).StatusCode);
        Assert.All(ids.Skip(1), id => Assert.NotNull(Store(app).Get(id)));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/Result/{ids[1]}")).StatusCode);
    }

    // ---- rejected files ----------------------------------------------------------------------

    [Fact]
    public async Task ATextFileRenamedToPdfIsRejected()
    {
        var fake = new FakeModelClient();
        using var app = App(fake);
        using var client = Client(app);

        var response = await Upload(client, Encoding.UTF8.GetBytes("Invoice 1\nTotal 100.00\n"), "invoice.pdf", "application/pdf");
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(IndexModel.NotAPdfMessage, html);
        Assert.Contains("Please upload a PDF file.", html);
        Assert.Contains("<form method=\"post\" enctype=\"multipart/form-data\"", html);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task APdfWithAnotherNameAndContentTypeIsAccepted()
    {
        using var app = App(new FakeModelClient(SampleInvoice.Answer().ToJsonString()));
        using var client = Client(app);

        var response = await Upload(client, SampleInvoice.Pdf(), "scan.txt", "text/plain");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Fact]
    public async Task AnEmptyUploadIsRejected()
    {
        using var app = App(new FakeModelClient());
        using var client = Client(app);

        var response = await Upload(client, []);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Please upload a PDF file.", html);
    }

    [Fact]
    public async Task APdfOneByteOver10MbIsRejected()
    {
        var fake = new FakeModelClient();
        using var app = App(fake);
        using var client = Client(app);

        var response = await Upload(client, PaddedPdf(IndexModel.MaxFileBytes + 1));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("The file is larger than 10 MB.", html);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task APdfOfExactly10MbIsAccepted()
    {
        var fake = new FakeModelClient(SampleInvoice.Answer().ToJsonString());
        using var app = App(fake);
        using var client = Client(app);
        var pdf = PaddedPdf(IndexModel.MaxFileBytes);

        var response = await Upload(client, pdf);

        Assert.Equal(10 * 1024 * 1024, pdf.Length);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Matches(ResultLocation(), response.Headers.Location!.OriginalString);
        Assert.Single(fake.Calls);
    }

    // ---- errors ------------------------------------------------------------------------------

    [Fact]
    public async Task APdfWithoutTextLayerShowsTheReaderMessage()
    {
        using var app = App(new FakeModelClient());
        using var client = Client(app);

        var (status, html) = await UploadExpectingPage(client, FixturePdf.ImageOnly());

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("This PDF has no text layer. Scanned invoices are not supported.", html);
        AssertNoStackTraceOrTypeName(html);
    }

    [Fact]
    public async Task AFailedModelCallShowsAReadableMessage()
    {
        var fake = new FakeModelClient().EnqueueFailure(new ModelCallException(ModelCallException.ConnectionFailedMessage));
        using var app = App(fake);
        using var client = Client(app);

        var (status, html) = await UploadExpectingPage(client, SampleInvoice.Pdf());

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("The model could not be reached: Model endpoint could not be reached", html);
        AssertNoStackTraceOrTypeName(html);
    }

    [Fact]
    public async Task AConfigurationErrorShowsTheMessageNamingTheKey()
    {
        var fake = new FakeModelClient().EnqueueFailure(
            new ModelConfigurationException(ModelConfigurationException.NotSetMessage("Model:BaseUrl")));
        using var app = App(fake);
        using var client = Client(app);

        var (status, html) = await UploadExpectingPage(client, SampleInvoice.Pdf());

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("The model endpoint is not configured correctly: Model:BaseUrl is not set. Open Settings.", html);
        Assert.Contains("<a href=\"/Settings\">Go to Settings</a>", html);
        AssertNoStackTraceOrTypeName(html);
    }

    [Fact]
    public async Task AnUnexpectedErrorShowsTheGenericMessage()
    {
        var fake = new FakeModelClient().EnqueueFailure(new InvalidOperationException("internal detail 4711"));
        using var app = App(fake);
        using var client = Client(app);

        var (status, html) = await UploadExpectingPage(client, SampleInvoice.Pdf());

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Something went wrong while checking this invoice.", html);
        Assert.DoesNotContain("internal detail 4711", html);
        AssertNoStackTraceOrTypeName(html);
    }

    // ---- status mapping and legend -----------------------------------------------------------

    [Fact]
    public void StatusPresentationCoversEveryStatus()
    {
        var displays = Enum.GetValues<ValueStatus>().Select(StatusPresentation.For)
            .Concat(Enum.GetValues<RuleStatus>().Select(StatusPresentation.For))
            .Concat(Enum.GetValues<ReportStatus>().Select(StatusPresentation.For))
            .ToList();

        Assert.Equal(5 + 3 + 3, displays.Count);
        Assert.All(displays, d =>
        {
            Assert.False(string.IsNullOrWhiteSpace(d.Label));
            Assert.StartsWith("status-", d.CssClass, StringComparison.Ordinal);
        });
        Assert.Equal(new StatusDisplay("Not checked", "status-unchecked"), StatusPresentation.For(ValueStatus.Unchecked));
        Assert.Equal(new StatusDisplay("Missing", "status-missing"), StatusPresentation.For(ValueStatus.Missing));
        Assert.Equal(new StatusDisplay("Line not confirmed", "status-unchecked"), StatusPresentation.For(ValueStatus.Unplaced));
        Assert.Equal(new StatusDisplay("Not applicable", "status-na"), StatusPresentation.For(RuleStatus.NotApplicable));
        Assert.Equal(new StatusDisplay("Unreadable", "status-unchecked"), StatusPresentation.For(ReportStatus.Unreadable));
    }

    [Fact]
    public void OnlyPositiveVerdictsUseThePassClass()
    {
        var pass = Enum.GetValues<ValueStatus>().Where(s => StatusPresentation.For(s).CssClass == "status-pass").ToList();

        Assert.Equal([ValueStatus.Pass], pass);
        Assert.Equal([RuleStatus.Pass], Enum.GetValues<RuleStatus>().Where(s => StatusPresentation.For(s).CssClass == "status-pass"));
        Assert.Equal([ReportStatus.Valid], Enum.GetValues<ReportStatus>().Where(s => StatusPresentation.For(s).CssClass == "status-pass"));
    }

    [Fact]
    public void EveryStatusClassHasColourTokensInBothSchemes()
    {
        var css = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "InvoiceCheck", "wwwroot", "css", "app.css"));
        string[] classes = ["status-pass", "status-fail", "status-na", "status-unchecked", "status-missing"];

        foreach (var cssClass in classes)
        {
            Assert.Contains($".{cssClass} {{", css);
        }

        foreach (var token in new[] { "--color-unchecked:", "--color-unchecked-bg:", "--color-missing:", "--color-missing-bg:" })
        {
            Assert.Equal(2, Regex.Matches(css, Regex.Escape(token)).Count);
        }
    }

    [Fact]
    public async Task TheStartPageLegendListsEveryValueStatus()
    {
        using var app = App(new FakeModelClient());
        using var client = Client(app);

        var html = await client.GetStringAsync("/");

        foreach (var status in Enum.GetValues<ValueStatus>())
        {
            var display = StatusPresentation.For(status);
            Assert.Contains($"<span class=\"status {display.CssClass}\">{display.Label}</span>", html);
        }
    }

    [Fact]
    public async Task TheStartPageLegendExplainsLineNotConfirmed()
    {
        using var app = App(new FakeModelClient());
        using var client = Client(app);

        var html = await client.GetStringAsync("/");

        Assert.Contains(
            "<span class=\"status status-unchecked\">Line not confirmed</span> The quote was found and matches, "
            + "but it is not printed on the line of its item. Check that the number belongs to this item.",
            html);
    }

    [Fact]
    public async Task TheTaxExemptionNoteIsShownInTheTotalsSection()
    {
        using var app = App(new FakeModelClient(ExemptInvoice.Answer().ToJsonString()));
        using var client = Client(app);

        var id = await UploadExpectingResult(client, ExemptInvoice.Pdf());
        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/Result/{id}"));

        Assert.Equal(("status-pass", "Valid"), BadgeOf(html));
        var row = Assert.Single(Rows(html), r => r.Path == "TaxExemptionNote");
        Assert.Contains($"<td class=\"cell-value\">{ExemptInvoice.Note}</td>", row.Html, StringComparison.Ordinal);
        Assert.Contains($"<td class=\"cell-quote\">{ExemptInvoice.Note}</td>", row.Html, StringComparison.Ordinal);
        Assert.Equal("Pass", row.StatusLabel);
        var totals = html.IndexOf("<h2 id=\"values-totals\"", StringComparison.Ordinal);
        Assert.True(totals >= 0);
        Assert.True(html.IndexOf("TaxExemptionNote", StringComparison.Ordinal) > totals);
        Assert.Equal(-1, html.IndexOf("values-other-values", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheUnitOfEachLineItemIsShownInTheLineItemsSection()
    {
        using var app = App(new FakeModelClient(SampleInvoice.Answer().ToJsonString()));
        using var client = Client(app);

        var id = await UploadExpectingResult(client, SampleInvoice.Pdf());
        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/Result/{id}"));

        var row = Assert.Single(Rows(html), r => r.Path == "LineItems[1].Unit");
        Assert.Contains("<td class=\"cell-value\">h</td>", row.Html, StringComparison.Ordinal);
        Assert.Contains("<td class=\"cell-quote\">Consulting hours 2 h x 50,00 = 100,00 20 %</td>", row.Html, StringComparison.Ordinal);
        Assert.Equal("Pass", row.StatusLabel);
        var lineItems = html.IndexOf("<h2 id=\"values-line-items\"", StringComparison.Ordinal);
        var totals = html.IndexOf("<h2 id=\"values-totals\"", StringComparison.Ordinal);
        var unit = html.IndexOf("LineItems[1].Unit", StringComparison.Ordinal);
        Assert.True(lineItems >= 0);
        Assert.True(unit > lineItems && unit < totals);
    }

    [Fact]
    public void EveryValuePathOfTheSampleFallsIntoANamedSection()
    {
        var values = SampleInvoice.Paths.Select(p => new ValueVerdict(p, "x", "x", ValueStatus.Pass, [])).ToList();

        var sections = ResultModel.Group(values);

        Assert.Equal(["Parties", "Header", "Line items", "Totals"], sections.Select(s => s.Title));
        Assert.Equal(values.Count, sections.Sum(s => s.Values.Count));
        Assert.Equal(["Number", "IssueDate", "Currency"], sections[1].Values.Select(v => v.Path));
        Assert.Equal(["TaxExemptionNote", "TaxBreakdown[1].Rate", "TaxBreakdown[1].Net", "TaxBreakdown[1].Tax", "NetTotal", "TaxTotal", "GrossTotal"],
            sections[3].Values.Select(v => v.Path));
    }

    [Fact]
    public void ReportStoreKeepsTheLast20Reports()
    {
        var store = new ReportStore();
        var report = CheckReport.Unreadable("text", "reason");

        var ids = Enumerable.Range(0, ReportStore.Capacity + 1).Select(_ => store.Add(report)).ToList();

        Assert.Null(store.Get(ids[0]));
        Assert.All(ids.Skip(1), id => Assert.Same(report, store.Get(id)));
        Assert.Null(store.Get(Guid.NewGuid()));
    }

    // ---- helpers -----------------------------------------------------------------------------

    private static WebApplicationFactory<Program> App(FakeModelClient fake, RuleSet? rules = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IModelClient>(fake);
                if (rules is not null)
                {
                    services.AddSingleton(rules);
                }
            });
        });

    private static HttpClient Client(WebApplicationFactory<Program> app) =>
        app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static ReportStore Store(WebApplicationFactory<Program> app) => app.Services.GetRequiredService<ReportStore>();

    private static async Task<HttpResponseMessage> Upload(
        HttpClient client, byte[] bytes, string fileName = "invoice.pdf", string contentType = "application/pdf")
    {
        var start = await client.GetStringAsync("/");
        var token = AntiforgeryToken().Match(start).Groups[1].Value;
        Assert.NotEmpty(token);

        using var content = new MultipartFormDataContent();
        content.Add(new StringContent(token), "__RequestVerificationToken");
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        content.Add(file, "file", fileName);
        return await client.PostAsync("/", content);
    }

    private static async Task<Guid> UploadExpectingResult(HttpClient client, byte[] pdf)
    {
        var response = await Upload(client, pdf);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var match = ResultLocation().Match(response.Headers.Location!.OriginalString);
        Assert.True(match.Success, response.Headers.Location.OriginalString);
        return Guid.Parse(match.Groups[1].Value);
    }

    private static async Task<(HttpStatusCode Status, string Html)> UploadExpectingPage(HttpClient client, byte[] pdf)
    {
        var response = await Upload(client, pdf);
        return (response.StatusCode, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
    }

    /// <summary>No stack frame and no exception type name in an error-path response body.</summary>
    private static void AssertNoStackTraceOrTypeName(string html)
    {
        Assert.DoesNotContain("   at ", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", html, StringComparison.Ordinal);
        Assert.DoesNotContain(".cs:line", html, StringComparison.Ordinal);
    }

    private static (string Class, string Label) BadgeOf(string html)
    {
        var match = Badge().Match(html);
        Assert.True(match.Success, "no status badge");
        return (match.Groups[1].Value, match.Groups[2].Value);
    }

    private sealed record RenderedRow(string Html, string Path, string StatusClass, string StatusLabel, string Reasons)
    {
        public bool IsValueRow => Html.Contains("class=\"cell-quote\"", StringComparison.Ordinal);
    }

    private static List<RenderedRow> Rows(string html) =>
    [
        .. Row().Matches(html)
            .Select(m => m.Groups[1].Value)
            .Where(row => row.Contains("cell-status", StringComparison.Ordinal))
            .Select(row =>
            {
                var span = StatusSpan().Match(StatusCell().Match(row).Groups[1].Value);
                return new RenderedRow(
                    row,
                    RowPath().Match(row).Groups[1].Value,
                    span.Groups[1].Value,
                    span.Groups[2].Value,
                    RowReasons().Match(row).Groups[1].Value);
            }),
    ];

    /// <summary>
    /// <see cref="SampleInvoice.Pdf"/> grown to exactly <paramref name="size"/> bytes by a PDF
    /// comment after the end-of-file marker, so it still starts with <c>%PDF-</c> and still parses.
    /// </summary>
    private static byte[] PaddedPdf(long size)
    {
        var pdf = SampleInvoice.Pdf();
        var padded = new byte[size];
        pdf.CopyTo(padded, 0);
        padded[pdf.Length] = (byte)'\n';
        padded[pdf.Length + 1] = (byte)'%';
        Array.Fill(padded, (byte)' ', pdf.Length + 2, (int)(size - pdf.Length - 3));
        padded[^1] = (byte)'\n';
        return padded;
    }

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

    private sealed class ThrowingRule(string id) : IValidationRule
    {
        public string Id => id;

        public string Description => "Throws, to test that an unchecked value is never shown as pass.";

        public RuleResult Check(Invoice invoice, string sourceText) => throw new InvalidOperationException("boom");
    }
}
