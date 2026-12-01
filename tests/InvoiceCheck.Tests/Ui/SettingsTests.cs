using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using InvoiceCheck.Application;
using InvoiceCheck.Extraction;
using InvoiceCheck.Pages;
using InvoiceCheck.Tests.Application;
using InvoiceCheck.Tests.Extraction;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace InvoiceCheck.Tests.Ui;

/// <summary>
/// The Settings page and the downloads, end to end through the in-memory test server in the
/// <c>Production</c> environment with the real <see cref="OpenAiCompatibleClient"/> behind a stub
/// <see cref="HttpMessageHandler"/>: no test reaches the network or a model. URLs use the reserved
/// <c>.test</c> domain. Each app runs on a temporary content root holding a copy of the shipped
/// <c>appsettings.json</c>; every log line of every category is captured.
/// Decision: docs/adr/0013-session-settings-and-export.md
/// </summary>
public partial class SettingsTests
{
    /// <summary>The configured key; no scanner pattern matches it, and it must never be shown.</summary>
    private const string Sentinel = "test-sentinel-key-123";

    /// <summary>A second invented key, entered on the page.</summary>
    private const string OtherKey = "another-test-key-456";

    private const string ConfiguredBaseUrl = "https://configured.test/v1";
    private const string ConfiguredModel = "configured-model";

    [GeneratedRegex("""name="__RequestVerificationToken" type="hidden" value="([^"]+)" """)]
    private static partial Regex AntiforgeryToken();

    // ---- showing the settings -----------------------------------------------------------------

    [Fact]
    public async Task TheSettingsPageShowsEndpointAndModelAndOnlyWhetherAKeyIsSet()
    {
        using var app = new SettingsApp();
        using var client = app.Client();

        var response = await client.GetAsync("/Settings");
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains($"value=\"{ConfiguredBaseUrl}\"", html, StringComparison.Ordinal);
        Assert.Contains($"value=\"{ConfiguredModel}\"", html, StringComparison.Ordinal);
        Assert.Contains("API key: set", html, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentinel, html, StringComparison.Ordinal);
        Assert.Contains("<input id=\"api-key\" name=\"ApiKey\" type=\"password\" class=\"text-input\" value=\"\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAKeyThePageSaysNotSet()
    {
        using var app = new SettingsApp(apiKey: "");
        using var client = app.Client();

        var html = await client.GetStringAsync("/Settings");

        Assert.Contains("API key: not set", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePageNamesTheConfigurationFileAndTheEnvironmentVariablesAndSaysNothingIsWritten()
    {
        using var app = new SettingsApp();
        using var client = app.Client();

        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/Settings"));

        Assert.Contains(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), html, StringComparison.Ordinal);
        foreach (var variable in SettingsModel.EnvironmentVariables)
        {
            Assert.Contains($"<code>{variable}</code>", html, StringComparison.Ordinal);
        }

        Assert.Contains("INVOICECHECK_MODEL__BASEURL", html, StringComparison.Ordinal);
        Assert.Contains("Nothing is", html, StringComparison.Ordinal);
        Assert.Contains("written to disk", html, StringComparison.Ordinal);
    }

    // ---- the key never leaks ------------------------------------------------------------------

    [Fact]
    public async Task TheSentinelKeyAppearsInNoPageStateDownloadOrLogLine()
    {
        using var app = new SettingsApp();
        using var client = app.Client();
        var id = app.Store.Add(ReportExporterTests.Report());
        var unreadableId = app.Store.Add(CheckReport.Unreadable("text", "$.number: expected an object"));

        var bodies = new List<string> { await client.GetStringAsync("/Settings") };

        var saved = await Post(client, "/Settings", ValidForm());
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        bodies.Add(await saved.Content.ReadAsStringAsync());

        var savedWithKey = await Post(client, "/Settings", ValidForm(apiKey: Sentinel));
        Assert.Equal(HttpStatusCode.OK, savedWithKey.StatusCode);
        bodies.Add(await savedWithKey.Content.ReadAsStringAsync());

        var invalid = await Post(client, "/Settings", ValidForm(temperature: "3", apiKey: Sentinel));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        bodies.Add(await invalid.Content.ReadAsStringAsync());

        var tested = await Post(client, "/Settings?handler=Test", []);
        bodies.Add(await tested.Content.ReadAsStringAsync());
        app.Respond = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var failed = await Post(client, "/Settings?handler=Test", []);
        bodies.Add(await failed.Content.ReadAsStringAsync());

        foreach (var reportId in new[] { id, unreadableId })
        {
            bodies.Add(await client.GetStringAsync($"/Result/{reportId}?handler=Json"));
            bodies.Add(await client.GetStringAsync($"/Result/{reportId}?handler=Csv"));
            bodies.Add(await client.GetStringAsync($"/Result/{reportId}"));
        }

        // The key was in use: the stub saw it as the bearer token of both test calls.
        Assert.Equal(2, app.Handler.Requests.Count);
        Assert.All(app.Handler.Requests, r => Assert.Equal($"Bearer {Sentinel}", r.Authorization));
        Assert.Contains("Connection works.", bodies[4], StringComparison.Ordinal);
        Assert.Contains("Model endpoint returned HTTP 401", bodies[5], StringComparison.Ordinal);

        Assert.All(bodies, body => Assert.DoesNotContain(Sentinel, body, StringComparison.Ordinal));
        Assert.Contains(app.Logs.Lines, line => line.Contains("Calling model endpoint", StringComparison.Ordinal));
        Assert.All(app.Logs.Lines, line => Assert.DoesNotContain(Sentinel, line, StringComparison.Ordinal));
    }

    // ---- validation ---------------------------------------------------------------------------

    [Fact]
    public async Task ABaseUrlWithUserInfoIsRejectedAndNeverReachesTheEndpointOrTheLog()
    {
        using var app = new SettingsApp();
        using var client = app.Client();

        var response = await Post(client, "/Settings", ValidForm(baseUrl: "https://user:pass-4711@llm.test/v1"));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        await Post(client, "/Settings?handler=Test", []);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(SettingsModel.BaseUrlUserInfoMessage, html, StringComparison.Ordinal);
        Assert.DoesNotContain("pass-4711", html, StringComparison.Ordinal);
        Assert.False(app.Options.IsOverridden);
        Assert.Equal(new Uri($"{ConfiguredBaseUrl}/chat/completions"), Assert.Single(app.Handler.Requests).Uri);
        Assert.All(app.Logs.Lines, line => Assert.DoesNotContain("pass-4711", line, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("llm.test/v1", null, SettingsModel.BaseUrlInvalidMessage)]
    [InlineData("ftp://llm.test/v1", null, SettingsModel.BaseUrlInvalidMessage)]
    [InlineData("", null, SettingsModel.BaseUrlInvalidMessage)]
    [InlineData("https://llm.test/v1?x=1", null, SettingsModel.BaseUrlQueryMessage)]
    [InlineData("https://llm.test/v1#f", null, SettingsModel.BaseUrlQueryMessage)]
    [InlineData("https://llm.test/v1?", null, SettingsModel.BaseUrlQueryMessage)]
    [InlineData("https://llm.test/v1#", null, SettingsModel.BaseUrlQueryMessage)]
    [InlineData("https://user:pass@llm.test/v1?x=1", null, SettingsModel.BaseUrlUserInfoMessage)]
    [InlineData(null, "3", SettingsModel.TemperatureInvalidMessage)]
    [InlineData(null, "-0.1", SettingsModel.TemperatureInvalidMessage)]
    [InlineData(null, "0,5", SettingsModel.TemperatureInvalidMessage)]
    [InlineData(null, "NaN", SettingsModel.TemperatureInvalidMessage)]
    [InlineData(null, "Infinity", SettingsModel.TemperatureInvalidMessage)]
    [InlineData(null, "-Infinity", SettingsModel.TemperatureInvalidMessage)]
    public async Task InvalidInputReRendersWithAMessageAndChangesNothing(string? baseUrl, string? temperature, string message)
    {
        using var app = new SettingsApp();
        using var client = app.Client();
        var before = app.Options.Current;

        var response = await Post(client, "/Settings", ValidForm(baseUrl: baseUrl ?? "https://session.test/v2", temperature: temperature ?? "0.5"));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"<p class=\"field-error\" role=\"alert\">{message}</p>", html, StringComparison.Ordinal);
        Assert.Contains("Nothing was changed.", html, StringComparison.Ordinal);
        Assert.False(app.Options.IsOverridden);
        Assert.Same(before, app.Options.Current);
        Assert.Equal(ConfiguredBaseUrl, app.Options.Current.BaseUrl);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("601")]
    [InlineData("ten")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    public async Task AnInvalidTimeoutIsRejected(string timeout)
    {
        using var app = new SettingsApp();
        using var client = app.Client();

        var response = await Post(client, "/Settings", ValidForm(timeout: timeout));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(SettingsModel.TimeoutInvalidMessage, html, StringComparison.Ordinal);
        Assert.False(app.Options.IsOverridden);
    }

    [Fact]
    public async Task APostWithoutAntiforgeryTokenIsRejected()
    {
        using var app = new SettingsApp();
        using var client = app.Client();

        using var content = new FormUrlEncodedContent(ValidForm());
        var response = await client.PostAsync("/Settings", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(app.Options.IsOverridden);
    }

    // ---- host filtering -----------------------------------------------------------------------

    [Theory]
    [InlineData("127.0.0.1:5123")]
    [InlineData("localhost:5123")]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    public async Task ALoopbackHostIsAccepted(string host)
    {
        using var app = new SettingsApp();
        using var client = app.Client();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Host = host;

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AnyOtherHostIsRejectedWith400AndChangesNoSetting()
    {
        // The shipped appsettings.json is the only source of AllowedHosts here; the test sets none.
        using var app = new SettingsApp();
        using var client = app.Client();

        using var get = new HttpRequestMessage(HttpMethod.Get, "/");
        get.Headers.Host = "attacker.example:5123";
        var getResponse = await client.SendAsync(get);

        // A valid token, fetched through an allowed host, so the 400 comes from host filtering.
        var page = await client.GetStringAsync("/Settings");
        var token = AntiforgeryToken().Match(page).Groups[1].Value;
        Assert.NotEmpty(token);
        using var post = new HttpRequestMessage(HttpMethod.Post, "/Settings")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>(ValidForm(baseUrl: "https://attacker.test/v1"))
            {
                ["__RequestVerificationToken"] = token,
            }),
        };
        post.Headers.Host = "attacker.example";
        var postResponse = await client.SendAsync(post);

        Assert.Equal(HttpStatusCode.BadRequest, getResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, postResponse.StatusCode);
        Assert.False(app.Options.IsOverridden);
        var after = WebUtility.HtmlDecode(await client.GetStringAsync("/Settings"));
        Assert.Contains($"value=\"{ConfiguredBaseUrl}\"", after, StringComparison.Ordinal);
        Assert.DoesNotContain("attacker.test", after, StringComparison.Ordinal);

        // The same form through an allowed host is accepted.
        var allowed = await Post(client, "/Settings", ValidForm(baseUrl: "https://session.test/v2"));
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    // ---- session override and reset -----------------------------------------------------------

    [Fact]
    public async Task AfterSavingTheNextCallGoesToTheNewBaseUrlAndAfterResetToTheConfiguredOne()
    {
        using var app = new SettingsApp();
        using var client = app.Client();

        var saved = await Post(client, "/Settings", ValidForm(baseUrl: "https://session.test/v2"));
        await Post(client, "/Settings?handler=Test", []);
        var reset = await Post(client, "/Settings?handler=Reset", []);
        await Post(client, "/Settings?handler=Test", []);

        Assert.Contains(SettingsModel.SavedMessage, await saved.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Contains(SettingsModel.ResetMessage, await reset.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(
            [new Uri("https://session.test/v2/chat/completions"), new Uri($"{ConfiguredBaseUrl}/chat/completions")],
            app.Handler.Requests.Select(r => r.Uri));
        var first = JsonNode.Parse(app.Handler.Requests[0].Body)!;
        Assert.Equal("session-model", (string?)first["model"]);
        Assert.Equal(0.5, (double)first["temperature"]!);
        Assert.Equal(ConfiguredModel, (string?)JsonNode.Parse(app.Handler.Requests[1].Body)!["model"]);
        Assert.False(app.Options.IsOverridden);
    }

    [Fact]
    public async Task SavingNeverChangesTheConfiguredOptions()
    {
        using var app = new SettingsApp();
        using var client = app.Client();
        var configured = app.Options.Configured;

        await Post(client, "/Settings", ValidForm(baseUrl: "https://session.test/v2", clearKey: true));

        Assert.Equal("https://session.test/v2", app.Options.Current.BaseUrl);
        Assert.Same(configured, app.Options.Configured);
        Assert.Equal(ConfiguredBaseUrl, configured.BaseUrl);
        Assert.Equal(Sentinel, configured.ApiKey);
    }

    [Fact]
    public void TheOverrideIsACopyOfTheObjectPassedIn()
    {
        using var app = new SettingsApp();
        var session = new ModelOptions { BaseUrl = "https://session.test/v2", Model = "session-model", Temperature = 0.5, TimeoutSeconds = 30 };

        app.Options.SetOverride(session);
        session.BaseUrl = "https://mutated.test/v9";
        session.Model = "mutated-model";
        session.Temperature = 1.5;
        session.TimeoutSeconds = 7;

        Assert.NotSame(session, app.Options.Current);
        Assert.Equal("https://session.test/v2", app.Options.Current.BaseUrl);
        Assert.Equal("session-model", app.Options.Current.Model);
        Assert.Equal(0.5, app.Options.Current.Temperature);
        Assert.Equal(30, app.Options.Current.TimeoutSeconds);
    }

    // ---- a configured base URL with credentials ------------------------------------------------

    // Operator decision on #12: the page shows a configured base URL as scheme://host[:port]/path,
    // the same redaction as the log. Decision: docs/adr/0013-session-settings-and-export.md
    private const string ConfiguredWithCredentials = "https://usr-4711:pw-4711@configured.test/v1?tok=q-4711";

    [Fact]
    public async Task AConfiguredBaseUrlIsShownWithoutUserInfoOrQueryInEveryPageState()
    {
        using var app = new SettingsApp(baseUrl: ConfiguredWithCredentials);
        using var client = app.Client();

        var pages = new List<string>
        {
            await client.GetStringAsync("/Settings"),
            await (await Post(client, "/Settings?handler=Test", [])).Content.ReadAsStringAsync(),
            await (await Post(client, "/Settings?handler=Reset", [])).Content.ReadAsStringAsync(),
            await (await Post(client, "/Settings", ValidForm(temperature: "3"))).Content.ReadAsStringAsync(),
            await (await Post(client, "/Settings", ValidForm(baseUrl: ConfiguredWithCredentials))).Content.ReadAsStringAsync(),
        };

        Assert.Contains("value=\"https://configured.test/v1\"", WebUtility.HtmlDecode(pages[0]), StringComparison.Ordinal);
        Assert.All(pages.Select(WebUtility.HtmlDecode), html =>
        {
            Assert.DoesNotContain("usr-4711", html, StringComparison.Ordinal);
            Assert.DoesNotContain("pw-4711", html, StringComparison.Ordinal);
            Assert.DoesNotContain("q-4711", html, StringComparison.Ordinal);
            Assert.DoesNotContain("tok=", html, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task SavingTheRedactedBaseUrlUnchangedKeepsTheConfiguredOne()
    {
        using var app = new SettingsApp(baseUrl: ConfiguredWithCredentials);
        using var client = app.Client();

        var response = await Post(client, "/Settings", ValidForm(baseUrl: "https://configured.test/v1"));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(SettingsModel.SavedMessage, html, StringComparison.Ordinal);
        Assert.True(app.Options.IsOverridden);
        Assert.Equal(ConfiguredWithCredentials, app.Options.Current.BaseUrl);
        Assert.Equal("session-model", app.Options.Current.Model);
        Assert.DoesNotContain("pw-4711", html, StringComparison.Ordinal);
    }

    // Amendment of the saving rule by docs/adr/0016-base-url-shape.md: the kept configured URL still
    // carries its query, so the next call fails with a Model:BaseUrl configuration error that
    // repeats nothing of the URL, and no request is sent.
    [Fact]
    public async Task AKeptConfiguredBaseUrlWithAQueryFailsAtCallTimeWithoutShowingTheUrl()
    {
        using var app = new SettingsApp(baseUrl: ConfiguredWithCredentials);
        using var client = app.Client();

        await Post(client, "/Settings", ValidForm(baseUrl: "https://configured.test/v1"));
        var html = WebUtility.HtmlDecode(await (await Post(client, "/Settings?handler=Test", [])).Content.ReadAsStringAsync());

        Assert.Equal(ConfiguredWithCredentials, app.Options.Current.BaseUrl);
        Assert.Contains(OpenAiCompatibleClient.BaseUrlQueryOrFragmentMessage, html, StringComparison.Ordinal);
        Assert.DoesNotContain("q-4711", html, StringComparison.Ordinal);
        Assert.DoesNotContain("pw-4711", html, StringComparison.Ordinal);
        Assert.Empty(app.Handler.Requests);
        Assert.All(app.Logs.Lines, line => Assert.DoesNotContain("4711", line, StringComparison.Ordinal));
    }

    [Fact]
    public async Task SavingAnEditedBaseUrlReplacesTheConfiguredOne()
    {
        using var app = new SettingsApp(baseUrl: ConfiguredWithCredentials);
        using var client = app.Client();

        await Post(client, "/Settings", ValidForm(baseUrl: "https://configured.test/v2"));

        Assert.Equal("https://configured.test/v2", app.Options.Current.BaseUrl);
    }

    [Fact]
    public async Task AnEmptyKeyFieldKeepsTheKeyAndClearApiKeyRemovesIt()
    {
        using var app = new SettingsApp();
        using var client = app.Client();

        var kept = WebUtility.HtmlDecode(await (await Post(client, "/Settings", ValidForm(apiKey: ""))).Content.ReadAsStringAsync());
        Assert.Equal(Sentinel, app.Options.Current.ApiKey);
        Assert.Contains("API key: set", kept, StringComparison.Ordinal);
        await Post(client, "/Settings?handler=Test", []);

        var cleared = WebUtility.HtmlDecode(await (await Post(client, "/Settings", ValidForm(clearKey: true))).Content.ReadAsStringAsync());
        Assert.Equal("", app.Options.Current.ApiKey);
        Assert.Contains("API key: not set", cleared, StringComparison.Ordinal);
        await Post(client, "/Settings?handler=Test", []);

        Assert.Equal($"Bearer {Sentinel}", app.Handler.Requests[0].Authorization);
        Assert.Null(app.Handler.Requests[1].Authorization);
    }

    [Fact]
    public async Task ANewKeyReplacesTheCurrentOne()
    {
        using var app = new SettingsApp(apiKey: "");
        using var client = app.Client();

        await Post(client, "/Settings", ValidForm(apiKey: OtherKey));
        await Post(client, "/Settings?handler=Test", []);

        Assert.Equal($"Bearer {OtherKey}", Assert.Single(app.Handler.Requests).Authorization);
    }

    // ---- test connection ----------------------------------------------------------------------

    [Fact]
    public async Task TestConnectionReportsSuccessAndSendsTheFixedSchema()
    {
        using var app = new SettingsApp();
        using var client = app.Client();

        var html = await (await Post(client, "/Settings?handler=Test", [])).Content.ReadAsStringAsync();

        Assert.Contains("<p class=\"message-text\">Connection works.</p>", html, StringComparison.Ordinal);
        var body = JsonNode.Parse(Assert.Single(app.Handler.Requests).Body)!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(SettingsModel.TestSchema), body["response_format"]!["json_schema"]!["schema"]));
        Assert.Equal(
            """{"type":"object","properties":{"ok":{"type":"boolean"}},"required":["ok"],"additionalProperties":false}""",
            SettingsModel.TestSchema);
    }

    [Fact]
    public async Task TestConnectionReportsTheModelCallExceptionMessage()
    {
        using var app = new SettingsApp
        {
            Respond = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)),
        };
        using var client = app.Client();

        var response = await Post(client, "/Settings?handler=Test", []);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains($"<p class=\"message-text\">{ModelCallException.HttpStatusMessage(500)}</p>", html, StringComparison.Ordinal);
        Assert.Contains("message-error", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Connection works.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TestConnectionReportsAConfigurationError()
    {
        using var app = new SettingsApp(baseUrl: "");
        using var client = app.Client();

        var html = await (await Post(client, "/Settings?handler=Test", [])).Content.ReadAsStringAsync();

        Assert.Contains(ModelConfigurationException.NotSetMessage("Model:BaseUrl"), html, StringComparison.Ordinal);
        Assert.Empty(app.Handler.Requests);
    }

    // ---- nothing on disk ----------------------------------------------------------------------

    [Fact]
    public async Task SavingWritesNothingToDisk()
    {
        using var app = new SettingsApp();
        using var client = app.Client();
        var contentRootBefore = Snapshot(app.ContentRoot);
        var besideExecutable = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        var besideExecutableBefore = File.Exists(besideExecutable) ? File.ReadAllBytes(besideExecutable) : null;

        var saved = await Post(client, "/Settings", ValidForm(baseUrl: "https://session.test/v2", apiKey: OtherKey));
        await Post(client, "/Settings?handler=Reset", []);
        await Post(client, "/Settings", ValidForm(clearKey: true));

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(contentRootBefore, Snapshot(app.ContentRoot));
        Assert.Equal(besideExecutableBefore, File.Exists(besideExecutable) ? File.ReadAllBytes(besideExecutable) : null);
    }

    // ---- downloads ----------------------------------------------------------------------------

    [Fact]
    public async Task TheJsonDownloadIsTheSerializedReportByteForByte()
    {
        using var app = new SettingsApp();
        using var client = app.Client();
        foreach (var report in new[] { ReportExporterTests.Report(), CheckReport.Unreadable("text", "$.number: expected an object") })
        {
            var id = app.Store.Add(report);

            var response = await client.GetAsync($"/Result/{id}?handler=Json");
            var bytes = await response.Content.ReadAsByteArrayAsync();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
            Assert.Equal($"invoice-check-{id:D}.json", response.Content.Headers.ContentDisposition!.FileName);
            Assert.Equal(Encoding.UTF8.GetBytes(CheckReportJson.Serialize(report)), bytes);
            Assert.Equal((byte)'{', bytes[0]);
        }
    }

    [Fact]
    public async Task TheCsvDownloadHasBomHeaderAndOneRowPerValue()
    {
        using var app = new SettingsApp();
        using var client = app.Client();
        var report = ReportExporterTests.Report();
        var id = app.Store.Add(report);

        var response = await client.GetAsync($"/Result/{id}?handler=Csv");
        var bytes = await response.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType.CharSet);
        Assert.Equal($"invoice-check-{id:D}.csv", response.Content.Headers.ContentDisposition!.FileName);
        Assert.Equal(ReportExporter.CsvBytes(report), bytes);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.StartsWith(ReportExporter.CsvHeader + "\r\n", text, StringComparison.Ordinal);
        Assert.Equal(report.Values.Count + 1, text[..^2].Split("\r\n").Length);
    }

    [Fact]
    public async Task TheResultPageOffersBothDownloads()
    {
        using var app = new SettingsApp();
        using var client = app.Client();
        var id = app.Store.Add(ReportExporterTests.Report());

        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/Result/{id}"));

        Assert.Contains($"<a class=\"button\" href=\"/Result/{id:D}?handler=Json\" download>Download JSON</a>", html, StringComparison.Ordinal);
        Assert.Contains($"<a class=\"button\" href=\"/Result/{id:D}?handler=Csv\" download>Download CSV</a>", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000001", "Json")]
    [InlineData("00000000-0000-0000-0000-000000000001", "Csv")]
    [InlineData("not-an-id", "Json")]
    [InlineData("not-an-id", "Csv")]
    public async Task ADownloadOfAnUnknownIdReturns404(string id, string handler)
    {
        using var app = new SettingsApp();
        using var client = app.Client();

        var response = await client.GetAsync($"/Result/{id}?handler={handler}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- helpers ------------------------------------------------------------------------------

    private static Dictionary<string, string> ValidForm(
        string baseUrl = "https://session.test/v2",
        string temperature = "0.5",
        string timeout = "30",
        string apiKey = "",
        bool clearKey = false)
    {
        var form = new Dictionary<string, string>
        {
            ["BaseUrl"] = baseUrl,
            ["ModelName"] = "session-model",
            ["Temperature"] = temperature,
            ["TimeoutSeconds"] = timeout,
            ["ApiKey"] = apiKey,
        };
        if (clearKey)
        {
            form["ClearApiKey"] = "true";
        }

        return form;
    }

    /// <summary>Posts <paramref name="fields"/> with the antiforgery token of a fresh <c>GET /Settings</c>.</summary>
    private static async Task<HttpResponseMessage> Post(HttpClient client, string url, Dictionary<string, string> fields)
    {
        var page = await client.GetStringAsync("/Settings");
        var token = AntiforgeryToken().Match(page).Groups[1].Value;
        Assert.NotEmpty(token);

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = token });
        return await client.PostAsync(url, content);
    }

    /// <summary>Every file below <paramref name="root"/> with its content, sorted by path.</summary>
    private static List<(string Path, string Content)> Snapshot(string root) =>
    [
        .. Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(path => (Path.GetRelativePath(root, path), Convert.ToBase64String(File.ReadAllBytes(path)))),
    ];

    /// <summary>
    /// The app on a temporary content root with a copy of the shipped <c>appsettings.json</c>, a
    /// configured endpoint and key, the real client behind a stub handler and a log capture.
    /// </summary>
    private sealed class SettingsApp : IDisposable
    {
        private readonly WebApplicationFactory<Program> factory;

        public SettingsApp(string baseUrl = ConfiguredBaseUrl, string apiKey = Sentinel)
        {
            ContentRoot = Directory.CreateTempSubdirectory("invoicecheck-settings-").FullName;
            File.Copy(ShippedAppSettings(), Path.Combine(ContentRoot, "appsettings.json"));
            Handler = new StubHandler((request, ct) => Respond(request, ct));
            factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.UseContentRoot(ContentRoot);
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Model:BaseUrl"] = baseUrl,
                    ["Model:Model"] = ConfiguredModel,
                    ["Model:ApiKey"] = apiKey,
                    ["Model:Temperature"] = "0",
                    ["Model:TimeoutSeconds"] = "120",
                }));
                builder.ConfigureLogging(logging =>
                {
                    logging.AddProvider(Logs);
                    logging.AddFilter<CapturingLoggerProvider>(null, LogLevel.Trace);
                });
                builder.ConfigureTestServices(services =>
                    services.AddHttpClient<IModelClient, OpenAiCompatibleClient>(client => client.Timeout = Timeout.InfiniteTimeSpan)
                        .ConfigurePrimaryHttpMessageHandler(() => Handler));
            });
        }

        public string ContentRoot { get; }

        public StubHandler Handler { get; }

        public CapturingLoggerProvider Logs { get; } = new();

        /// <summary>The stub's answer; a successful connection-test answer by default.</summary>
        public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Respond { get; set; } =
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"choices":[{"message":{"role":"assistant","content":"{\"ok\":true}"}}]}""",
                    Encoding.UTF8,
                    "application/json"),
            });

        public ReportStore Store => factory.Services.GetRequiredService<ReportStore>();

        public SessionModelOptionsProvider Options => factory.Services.GetRequiredService<SessionModelOptionsProvider>();

        public HttpClient Client() => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        public void Dispose()
        {
            factory.Dispose();
            Directory.Delete(ContentRoot, recursive: true);
        }

        private static string ShippedAppSettings()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "InvoiceCheck.sln")))
                {
                    return Path.Combine(dir.FullName, "src", "InvoiceCheck", "appsettings.json");
                }
            }

            throw new InvalidOperationException("InvoiceCheck.sln not found above " + AppContext.BaseDirectory);
        }
    }

    /// <summary>Captures every log line of every category at every level, exceptions included.</summary>
    internal sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> lines = new();

        public IReadOnlyList<string> Lines => [.. lines];

        public ILogger CreateLogger(string categoryName) => new Logger(categoryName, lines);

        public void Dispose()
        {
        }

        private sealed class Logger(string category, ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                lines.Enqueue($"{logLevel} {category}: {formatter(state, exception)} {exception}");
        }
    }
}
