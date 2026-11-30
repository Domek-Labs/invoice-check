using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using InvoiceCheck.Extraction;
using InvoiceCheck.Tests.Fakes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace InvoiceCheck.Tests.Extraction;

// Tests for the OpenAI-compatible model client. Every request goes to a stub HttpMessageHandler;
// no test reaches the network. URLs use the reserved .test domain.
// Decision: docs/adr/0009-model-endpoint-client.md
public class OpenAiCompatibleClientTests
{
    private const string Key = "test-key-that-must-never-leak-0123456789";
    private const string Schema = """{"type":"object","properties":{"number":{"type":"string"}},"required":["number"]}""";
    private const string Answer = """{"number":"R-0001"}""";

    private static ModelOptions Options(string baseUrl = "https://llm.test/v1", string apiKey = "", int timeoutSeconds = 120) => new()
    {
        BaseUrl = baseUrl,
        Model = "test-model",
        ApiKey = apiKey,
        TimeoutSeconds = timeoutSeconds,
    };

    private static string Completion(string content) =>
        new JsonObject
        {
            ["choices"] = new JsonArray { new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = content } } },
        }.ToJsonString();

    private static (OpenAiCompatibleClient Client, StubHandler Handler, CapturingLogger Logger, MutableOptionsProvider Options) Create(
        ModelOptions options,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? respond = null)
    {
        var handler = new StubHandler(respond ?? ((_, _) => Task.FromResult(Json(HttpStatusCode.OK, Completion(Answer)))));
        var logger = new CapturingLogger();
        var provider = new MutableOptionsProvider { Current = options };
        var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        return (new OpenAiCompatibleClient(http, provider, logger), handler, logger, provider);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task ReturnsTheContentOfTheFirstChoice()
    {
        var (client, _, _, _) = Create(Options());

        var result = await client.CompleteJsonAsync("system", "user", Schema, CancellationToken.None);

        Assert.Equal(Answer, result);
    }

    [Fact]
    public async Task RequestBodyCarriesModelTemperatureMessagesAndSchema()
    {
        var options = Options();
        options.Temperature = 0.2;
        var (client, handler, _, _) = Create(options);

        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            await client.CompleteJsonAsync("the system prompt", "the user prompt", Schema, CancellationToken.None);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Contains("\"temperature\":0.2", request.Body);
        var body = JsonNode.Parse(request.Body)!;
        Assert.Equal("test-model", (string?)body["model"]);
        Assert.Equal(0.2, (double)body["temperature"]!);
        Assert.Equal("system", (string?)body["messages"]![0]!["role"]);
        Assert.Equal("the system prompt", (string?)body["messages"]![0]!["content"]);
        Assert.Equal("user", (string?)body["messages"]![1]!["role"]);
        Assert.Equal("the user prompt", (string?)body["messages"]![1]!["content"]);
        Assert.Equal(2, body["messages"]!.AsArray().Count);
        var format = body["response_format"]!;
        Assert.Equal("json_schema", (string?)format["type"]);
        Assert.Equal("invoice", (string?)format["json_schema"]!["name"]);
        Assert.True((bool)format["json_schema"]!["strict"]!);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Schema), format["json_schema"]!["schema"]));
    }

    [Fact]
    public async Task DefaultTemperatureZeroIsSent()
    {
        var (client, handler, _, _) = Create(Options());

        await client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None);

        Assert.Equal(0, (double)JsonNode.Parse(handler.Requests[0].Body)!["temperature"]!);
    }

    [Theory]
    [InlineData("https://llm.test/v1")]
    [InlineData("https://llm.test/v1/")]
    public async Task BaseUrlWithAndWithoutTrailingSlashGivesTheSameUri(string baseUrl)
    {
        var (client, handler, _, _) = Create(Options(baseUrl));

        await client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None);

        Assert.Equal(new Uri("https://llm.test/v1/chat/completions"), handler.Requests[0].Uri);
    }

    // The trailing slash is added to the path component, then "chat/completions" is joined as a
    // relative URI. Decision: docs/adr/0016-base-url-shape.md
    [Theory]
    [InlineData("https://llm.test", "https://llm.test/chat/completions")]
    [InlineData("https://llm.test/", "https://llm.test/chat/completions")]
    [InlineData("http://llm.test:8080/api/v1", "http://llm.test:8080/api/v1/chat/completions")]
    [InlineData("  https://llm.test/a/b  ", "https://llm.test/a/b/chat/completions")]
    [InlineData("https://llm.test/v%201", "https://llm.test/v%201/chat/completions")]
    public async Task TheRequestAddressIsTheBasePathJoinedWithChatCompletions(string baseUrl, string expected)
    {
        var (client, handler, _, _) = Create(Options(baseUrl));

        await client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None);

        Assert.Equal(expected, Assert.Single(handler.Requests).Uri!.AbsoluteUri);
    }

    // A base URL carries no query and no fragment; the raw string is checked, so a bare '?' or '#'
    // counts too. The message names the key and never repeats the URL.
    // Decision: docs/adr/0016-base-url-shape.md
    [Theory]
    [InlineData("https://llm.test/v1?x=1")]
    [InlineData("https://llm.test/v1#f")]
    [InlineData("https://llm.test/v1?")]
    [InlineData("https://llm.test/v1#")]
    [InlineData("https://llm.test/v1/?x=1")]
    [InlineData("https://usr-4711:pw-4711@llm.test/v1?x=1")]
    public async Task ABaseUrlWithQueryOrFragmentRaisesAConfigurationErrorBeforeAnyRequest(string baseUrl)
    {
        var (client, handler, logger, _) = Create(Options(baseUrl));

        var ex = await Assert.ThrowsAsync<ModelConfigurationException>(
            () => client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None));

        Assert.Equal(OpenAiCompatibleClient.BaseUrlQueryOrFragmentMessage, ex.Message);
        Assert.StartsWith("Model:BaseUrl ", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("llm.test", ex.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("4711", ex.ToString(), StringComparison.Ordinal);
        Assert.Empty(handler.Requests);
        Assert.Empty(logger.Lines);
    }

    [Theory]
    [InlineData("https://llm.test/v1", false)]
    [InlineData("https://llm.test/v1?x=1", true)]
    [InlineData("https://llm.test/v1#f", true)]
    [InlineData("https://llm.test/v1?", true)]
    [InlineData("https://llm.test/v1#", true)]
    [InlineData("https://llm.test/v%3F1", false)]
    public void HasQueryOrFragmentChecksTheRawString(string baseUrl, bool expected)
    {
        Assert.Equal(expected, OpenAiCompatibleClient.HasQueryOrFragment(baseUrl));
    }

    [Fact]
    public async Task EmptyApiKeySendsNoAuthorizationHeader()
    {
        var (client, handler, _, _) = Create(Options(apiKey: ""));

        await client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None);

        Assert.Null(handler.Requests[0].Authorization);
    }

    [Fact]
    public async Task ApiKeyIsSentAsBearerToken()
    {
        var (client, handler, _, _) = Create(Options(apiKey: Key));

        await client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None);

        Assert.Equal($"Bearer {Key}", handler.Requests[0].Authorization);
    }

    [Fact]
    public async Task OptionsChangedThroughTheProviderAreUsedByTheNextCall()
    {
        var (client, handler, _, provider) = Create(Options("https://first.test/v1"));

        await client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None);
        provider.Current = new ModelOptions { BaseUrl = "https://second.test/api", Model = "other-model", ApiKey = Key };
        await client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None);

        Assert.Equal(new Uri("https://first.test/v1/chat/completions"), handler.Requests[0].Uri);
        Assert.Equal(new Uri("https://second.test/api/chat/completions"), handler.Requests[1].Uri);
        Assert.Equal("test-model", (string?)JsonNode.Parse(handler.Requests[0].Body)!["model"]);
        Assert.Equal("other-model", (string?)JsonNode.Parse(handler.Requests[1].Body)!["model"]);
        Assert.Null(handler.Requests[0].Authorization);
        Assert.Equal($"Bearer {Key}", handler.Requests[1].Authorization);
    }

    [Theory]
    [InlineData("", "test-model", "Model:BaseUrl is not set")]
    [InlineData("   ", "test-model", "Model:BaseUrl is not set")]
    [InlineData("https://llm.test/v1", "", "Model:Model is not set")]
    [InlineData("llm.test/v1", "test-model", "Model:BaseUrl is not an absolute http or https URL")]
    [InlineData("ftp://llm.test/v1", "test-model", "Model:BaseUrl is not an absolute http or https URL")]
    public async Task IncompleteOptionsRaiseAConfigurationErrorNamingTheKey(string baseUrl, string model, string expected)
    {
        var (client, handler, _, _) = Create(new ModelOptions { BaseUrl = baseUrl, Model = model });

        var ex = await Assert.ThrowsAsync<ModelConfigurationException>(
            () => client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None));

        Assert.Equal(expected, ex.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task NonPositiveTimeoutIsAConfigurationError()
    {
        var (client, handler, _, _) = Create(Options(timeoutSeconds: 0));

        var ex = await Assert.ThrowsAsync<ModelConfigurationException>(
            () => client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None));

        Assert.Contains("Model:TimeoutSeconds", ex.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task SchemaThatIsNotJsonIsRejectedBeforeAnyRequest()
    {
        var (client, handler, _, _) = Create(Options());

        await Assert.ThrowsAsync<ArgumentException>(
            () => client.CompleteJsonAsync("s", "u", "{not json", CancellationToken.None));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Http500YieldsModelCallExceptionWithoutKeyOrBody()
    {
        var (client, _, logger, _) = Create(
            Options(apiKey: Key),
            (_, _) => Task.FromResult(Json(HttpStatusCode.InternalServerError, "secret-response-body")));

        var ex = await Assert.ThrowsAsync<ModelCallException>(
            () => client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None));

        Assert.Equal("Model endpoint returned HTTP 500", ex.Message);
        AssertNoLeak(ex, logger, "secret-response-body");
    }

    [Fact]
    public async Task TimeoutYieldsModelCallExceptionWithoutKey()
    {
        var (client, _, logger, _) = Create(
            Options(apiKey: Key, timeoutSeconds: 1),
            async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return Json(HttpStatusCode.OK, Completion(Answer));
            });

        var ex = await Assert.ThrowsAsync<ModelCallException>(
            () => client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None));

        Assert.Equal("Model endpoint did not answer within 1 s", ex.Message);
        AssertNoLeak(ex, logger);
    }

    [Fact]
    public async Task ContentThatIsNotJsonYieldsModelCallExceptionWithoutKeyOrBody()
    {
        var (client, _, logger, _) = Create(
            Options(apiKey: Key),
            (_, _) => Task.FromResult(Json(HttpStatusCode.OK, Completion("plain words from the model"))));

        var ex = await Assert.ThrowsAsync<ModelCallException>(
            () => client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None));

        Assert.Equal("Model answer is not valid JSON", ex.Message);
        AssertNoLeak(ex, logger, "plain words from the model");
    }

    [Theory]
    [InlineData("this is not json at all")]
    [InlineData("""{"choices":[]}""")]
    [InlineData("""{"choices":[{"message":{"content":null}}]}""")]
    [InlineData("""{"choices":[{"message":{"content":42}}]}""")]
    [InlineData("""{"choices":["text"]}""")]
    [InlineData("[1,2,3]")]
    public async Task ResponseWithoutContentYieldsModelCallException(string responseBody)
    {
        var (client, _, logger, _) = Create(
            Options(apiKey: Key),
            (_, _) => Task.FromResult(Json(HttpStatusCode.OK, responseBody)));

        var ex = await Assert.ThrowsAsync<ModelCallException>(
            () => client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None));

        Assert.Equal("Model endpoint response has no choices[0].message.content", ex.Message);
        AssertNoLeak(ex, logger);
    }

    [Fact]
    public async Task ConnectionFailureYieldsModelCallExceptionWithoutKey()
    {
        var (client, _, logger, _) = Create(
            Options(apiKey: Key),
            (_, _) => throw new HttpRequestException("connection refused"));

        var ex = await Assert.ThrowsAsync<ModelCallException>(
            () => client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None));

        Assert.Equal("Model endpoint could not be reached", ex.Message);
        Assert.IsType<HttpRequestException>(ex.InnerException);
        AssertNoLeak(ex, logger);
    }

    [Fact]
    public void ErrorMessagesAreDistinct()
    {
        var messages = new[]
        {
            ModelCallException.HttpStatusMessage(500),
            ModelCallException.TimeoutMessage(120),
            ModelCallException.ConnectionFailedMessage,
            ModelCallException.MissingContentMessage,
            ModelCallException.ContentNotJsonMessage,
        };

        Assert.Equal(messages.Length, messages.Distinct().Count());
    }

    [Fact]
    public async Task CallerCancellationThrowsOperationCanceledNotModelCallException()
    {
        using var cts = new CancellationTokenSource();
        var (client, _, _, _) = Create(
            Options(apiKey: Key),
            async (_, token) =>
            {
                cts.Cancel();
                await Task.Delay(Timeout.Infinite, token);
                return Json(HttpStatusCode.OK, Completion(Answer));
            });

        var ex = await Record.ExceptionAsync(() => client.CompleteJsonAsync("s", "u", Schema, cts.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(ex);
        Assert.IsNotType<ModelCallException>(ex);
    }

    [Fact]
    public async Task SuccessfulCallLogsNoKey()
    {
        var (client, _, logger, _) = Create(Options(apiKey: Key));

        await client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None);

        Assert.NotEmpty(logger.Lines);
        Assert.DoesNotContain(logger.Lines, line => line.Contains(Key, StringComparison.Ordinal));
    }

    // A base URL from configuration or environment can carry user info; the debug log line
    // names scheme, host, port and path only. Decision: docs/adr/0013-session-settings-and-export.md
    [Fact]
    public async Task TheEndpointIsLoggedWithoutUserInfo()
    {
        var (client, handler, logger, _) = Create(Options("https://user-4711:pass-4711@llm.test/v1"));

        await client.CompleteJsonAsync("s", "u", Schema, CancellationToken.None);

        Assert.Single(handler.Requests);
        var line = Assert.Single(logger.Lines, l => l.Contains("Calling model endpoint", StringComparison.Ordinal));
        Assert.Contains("https://llm.test/v1/chat/completions", line, StringComparison.Ordinal);
        Assert.All(logger.Lines, l =>
        {
            Assert.DoesNotContain("user-4711", l, StringComparison.Ordinal);
            Assert.DoesNotContain("pass-4711", l, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("https://user:pass@llm.test/v1/chat/completions", "https://llm.test/v1/chat/completions")]
    [InlineData("http://llm.test:8080/chat/completions", "http://llm.test:8080/chat/completions")]
    [InlineData("http://llm.test/api/chat/completions?token=abc#frag", "http://llm.test/api/chat/completions")]
    public void LoggableEndpointKeepsSchemeHostPortAndPathOnly(string endpoint, string expected)
    {
        Assert.Equal(expected, OpenAiCompatibleClient.LoggableEndpoint(new Uri(endpoint)));
    }

    [Fact]
    public async Task FakeModelClientReturnsRecordedAnswersInOrder()
    {
        var fake = new FakeModelClient("""{"a":1}""").Enqueue("""{"b":2}""").EnqueueFailure(new ModelCallException("recorded failure"));

        Assert.Equal("""{"a":1}""", await fake.CompleteJsonAsync("s1", "u1", Schema, CancellationToken.None));
        Assert.Equal("""{"b":2}""", await fake.CompleteJsonAsync("s2", "u2", Schema, CancellationToken.None));
        await Assert.ThrowsAsync<ModelCallException>(() => fake.CompleteJsonAsync("s3", "u3", Schema, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fake.CompleteJsonAsync("s4", "u4", Schema, CancellationToken.None));
        Assert.Equal(["u1", "u2", "u3", "u4"], fake.Calls.Select(c => c.UserPrompt));
    }

    private static void AssertNoLeak(Exception ex, CapturingLogger logger, string? body = null)
    {
        Assert.NotEmpty(logger.Lines);
        var everything = new List<string>(logger.Lines) { ex.ToString() };
        foreach (var text in everything)
        {
            Assert.DoesNotContain(Key, text, StringComparison.Ordinal);
            if (body is not null)
            {
                Assert.DoesNotContain(body, text, StringComparison.Ordinal);
            }
        }
    }
}

// The configuration tests set process environment variables, so they run in a collection that
// is never parallel to any other test, and they restore every variable they touch.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EnvironmentCollection
{
    public const string Name = "Process environment";
}

[Collection(EnvironmentCollection.Name)]
public class ModelOptionsConfigurationTests
{
    private const string BaseUrlVariable = "INVOICECHECK_MODEL__BASEURL";

    [Fact]
    public void OptionsDefaultToEmptyStringsZeroTemperatureAndTwoMinuteTimeout()
    {
        var options = new ModelOptions();

        Assert.Equal("", options.BaseUrl);
        Assert.Equal("", options.Model);
        Assert.Equal("", options.ApiKey);
        Assert.Equal(0, options.Temperature);
        Assert.Equal(120, options.TimeoutSeconds);
    }

    [Fact]
    public void ShippedAppSettingsHasNoEndpointModelOrKey()
    {
        var configuration = new ConfigurationBuilder().AddJsonFile(ShippedAppSettings(), optional: false).Build();

        var section = configuration.GetSection("Model");
        Assert.True(section.Exists());
        Assert.Equal("", section["BaseUrl"]);
        Assert.Equal("", section["Model"]);
        Assert.Equal("", section["ApiKey"]);
        Assert.Equal("0", section["Temperature"]);
        Assert.Equal("120", section["TimeoutSeconds"]);
    }

    [Fact]
    public void OptionsBindFromJsonAndEnvironmentWins()
    {
        var json = Path.Combine(Path.GetTempPath(), $"invoicecheck-{Guid.NewGuid():N}.json");
        File.WriteAllText(json, """
            {"Model":{"BaseUrl":"https://from-json.test/v1","Model":"json-model","ApiKey":"","Temperature":0.5,"TimeoutSeconds":30}}
            """);
        try
        {
            WithEnvironment(BaseUrlVariable, "https://from-env.test/v1", () =>
            {
                // Built the same way as Program.cs: JSON first, then the prefixed environment.
                var configuration = new ConfigurationBuilder()
                    .AddJsonFile(json, optional: false)
                    .AddInvoiceCheckEnvironmentVariables()
                    .Build();
                var services = new ServiceCollection().AddLogging().AddModelClient(configuration).BuildServiceProvider();

                var options = services.GetRequiredService<IModelOptionsProvider>().Current;

                Assert.Equal("https://from-env.test/v1", options.BaseUrl);
                Assert.Equal("json-model", options.Model);
                Assert.Equal(0.5, options.Temperature);
                Assert.Equal(30, options.TimeoutSeconds);
                Assert.IsType<OpenAiCompatibleClient>(services.GetRequiredService<IModelClient>());
            });
        }
        finally
        {
            File.Delete(json);
        }
    }

    [Fact]
    public void EnvironmentVariableOverridesBaseUrlInTheRunningApp()
    {
        WithEnvironment(BaseUrlVariable, "https://from-env.test/v1", () =>
        {
            using var factory = new WebApplicationFactory<Program>();

            var options = factory.Services.GetRequiredService<IModelOptionsProvider>().Current;

            Assert.Equal("https://from-env.test/v1", options.BaseUrl);
        });
    }

    [Fact]
    public void RunningAppWithoutEnvironmentHasEmptyBaseUrl()
    {
        WithEnvironment(BaseUrlVariable, null, () =>
        {
            using var factory = new WebApplicationFactory<Program>();

            var options = factory.Services.GetRequiredService<IModelOptionsProvider>().Current;

            Assert.Equal("", options.BaseUrl);
            Assert.Equal("", options.Model);
        });
    }

    private static void WithEnvironment(string name, string? value, Action action)
    {
        var previous = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
        try
        {
            action();
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, previous);
        }
    }

    private static string ShippedAppSettings()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "InvoiceCheck.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "src", "InvoiceCheck", "appsettings.json");
    }
}

/// <summary>Records each request with its body read up front, then answers through a delegate.</summary>
internal sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    public List<(HttpMethod Method, Uri? Uri, string Body, string? Authorization)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, request.RequestUri, body, request.Headers.Authorization?.ToString()));
        return await respond(request, cancellationToken);
    }
}

internal sealed class MutableOptionsProvider : IModelOptionsProvider
{
    public ModelOptions Current { get; set; } = new();
}

/// <summary>Captures every log line, including exceptions, at every level.</summary>
internal sealed class CapturingLogger : ILogger<OpenAiCompatibleClient>
{
    public List<string> Lines { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        Lines.Add($"{logLevel}: {formatter(state, exception)} {exception}");
    }
}
