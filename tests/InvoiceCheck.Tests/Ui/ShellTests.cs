using System.Collections.Concurrent;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using InvoiceCheck.Application;
using InvoiceCheck.Hosting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace InvoiceCheck.Tests.Ui;

/// <summary>
/// The UI shell: layout, the one stylesheet on every page, loopback binding, browser launch and quit.
/// Decision: docs/adr/0010-local-hosting-and-single-stylesheet.md
/// </summary>
public partial class ShellTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [GeneratedRegex("""<link\b[^>]*\brel\s*=\s*["']?stylesheet[^>]*>""", RegexOptions.IgnoreCase)]
    private static partial Regex StylesheetLink();

    [GeneratedRegex("""\bhref\s*=\s*["']([^"']*)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex Href();

    [GeneratedRegex("""name="__RequestVerificationToken" type="hidden" value="([^"]+)" """)]
    private static partial Regex AntiforgeryToken();

    [GeneratedRegex(@"^http://127\.0\.0\.1:[1-9][0-9]*$")]
    private static partial Regex LoopbackWithPort();

    [Fact]
    public async Task StartPageHasHeaderSettingsLinkAndStylesheet()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("""<link rel="stylesheet" href="/css/app.css">""", html);
        Assert.Contains("""<header class="site-header">""", html);
        Assert.Contains("""<a class="nav-link" href="/Settings">Settings</a>""", html);
        Assert.Contains("""<main id="main" class="site-main" tabindex="-1">""", html);
        Assert.Contains("""<footer class="site-footer">""", html);
    }

    [Fact]
    public async Task StylesheetIsServed()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/css/app.css");
        var css = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/css", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("--color-accent:", css);
    }

    [Fact]
    public async Task EveryRoutedPageLinksExactlyTheOneStylesheet()
    {
        var routes = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<PageActionDescriptor>() is not null)
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText?.TrimStart('/'))
            .Distinct()
            .ToList();

        // Index ("/" and "/Index") and Quit at least; an empty list must not pass.
        Assert.Contains("/", routes);
        Assert.Contains("/quit", routes);
        Assert.Contains("/Result/{id}", routes);

        // A route with a parameter is requested with a value that exists: the result page with
        // the id of a stored report. Any other parameterised route fails here until it is mapped.
        var resultId = factory.Services.GetRequiredService<ReportStore>().Add(CheckReport.Unreadable("text", "reason"));
        using var client = factory.CreateClient();
        foreach (var pattern in routes)
        {
            var route = pattern.Replace("{id}", resultId.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("{", route, StringComparison.Ordinal);
            var response = await client.GetAsync(route);
            var html = await response.Content.ReadAsStringAsync();

            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{route}: {response.StatusCode}");
            var links = StylesheetLink().Matches(html);
            Assert.True(links.Count == 1, $"{route}: {links.Count} stylesheet links");
            Assert.Equal("/css/app.css", Href().Match(links[0].Value).Groups[1].Value);
            Assert.DoesNotContain("<style", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(" style=", html, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ListenAddressIsLoopbackOnAFreePort()
    {
        Assert.Equal("http://127.0.0.1:0", LocalHosting.ListenUrl);
    }

    [Fact]
    public void ServerBindsToLoopbackOnlyEvenWhenUrlsSettingsAskForMore()
    {
        var launcher = new FakeLauncher();
        using var kestrel = KestrelFactory(launcher, noBrowser: "1", extra: new()
        {
            ["urls"] = "http://0.0.0.0:0;http://[::]:0",
            ["Kestrel:Endpoints:Wide:Url"] = "http://0.0.0.0:0",
        });

        var addresses = Addresses(kestrel);

        var address = Assert.Single(addresses);
        Assert.Matches(LoopbackWithPort(), address);
    }

    [Fact]
    public async Task TwoInstancesGetDifferentPorts()
    {
        using var first = KestrelFactory(new FakeLauncher(), noBrowser: "1");
        using var second = KestrelFactory(new FakeLauncher(), noBrowser: "1");

        var a = Assert.Single(Addresses(first));
        var b = Assert.Single(Addresses(second));

        Assert.NotEqual(a, b);
        using var client = new HttpClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(a + "/")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(b + "/")).StatusCode);
    }

    [Fact]
    public async Task LauncherIsNotInvokedUnderTheTestServer()
    {
        var launcher = new FakeLauncher();
        var logs = new LogSink();
        using var app = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration(config =>
                config.AddInMemoryCollection(new Dictionary<string, string?> { [LocalHosting.NoBrowserKey] = "" }));
            builder.ConfigureLogging(logging => logging.AddProvider(logs));
            builder.ConfigureTestServices(services => services.AddSingleton<IBrowserLauncher>(launcher));
        });
        using var client = app.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);

        Assert.Null(LocalHosting.AnnouncedUrl(app.Services.GetRequiredService<IServer>()));
        Assert.Empty(launcher.Urls);
        Assert.DoesNotContain(logs.Messages, message => message.StartsWith("Listening on", StringComparison.Ordinal));
    }

    [Fact]
    public void LauncherIsNotInvokedWhenNoBrowserIsSet()
    {
        var launcher = new FakeLauncher();
        var logs = new LogSink();
        using var kestrel = KestrelFactory(launcher, noBrowser: "1", logs: logs);

        var address = Assert.Single(Addresses(kestrel));

        Assert.Empty(launcher.Urls);
        Assert.Contains($"Listening on {address}/", logs.Messages);
    }

    [Fact]
    public void LauncherReceivesTheLoggedUrl()
    {
        var launcher = new FakeLauncher();
        var logs = new LogSink();
        using var kestrel = KestrelFactory(launcher, noBrowser: "", logs: logs);

        var address = Assert.Single(Addresses(kestrel));
        var url = Assert.Single(launcher.Urls);

        Assert.Equal(address + "/", url);
        Assert.Matches(@"^http://127\.0\.0\.1:[1-9][0-9]*/$", url);
        Assert.Contains($"Listening on {url}", logs.Messages);
    }

    [Fact]
    public async Task LaunchFailureIsLoggedAndTheAppKeepsRunning()
    {
        var launcher = new FakeLauncher { Fail = true };
        var logs = new LogSink();
        using var kestrel = KestrelFactory(launcher, noBrowser: "", logs: logs);

        var address = Assert.Single(Addresses(kestrel));

        Assert.Contains(logs.Messages, message => message.StartsWith("Could not open a browser", StringComparison.Ordinal)
            && message.EndsWith($"open {address}/ yourself", StringComparison.Ordinal));
        using var client = new HttpClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(address + "/")).StatusCode);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData(" TRUE ", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("false", false)]
    public void NoBrowserValues(string? value, bool disabled)
    {
        Assert.Equal(disabled, LocalHosting.IsBrowserDisabled(value));
    }

    [Fact]
    public void BrowserCommandPerPlatform()
    {
        const string url = "http://127.0.0.1:5000/";

        var windows = BrowserCommand.For(OSPlatform.Windows, url);
        var mac = BrowserCommand.For(OSPlatform.OSX, url);
        var linux = BrowserCommand.For(OSPlatform.Linux, url);

        Assert.Equal("cmd", windows.FileName);
        Assert.Equal(["/c", "start", "", url], windows.Arguments);
        Assert.Equal("open", mac.FileName);
        Assert.Equal([url], mac.Arguments);
        Assert.Equal("xdg-open", linux.FileName);
        Assert.Equal([url], linux.Arguments);
    }

    [Fact]
    public async Task GetQuitShowsThePageAndDoesNotStop()
    {
        using var app = new WebApplicationFactory<Program>();
        using var client = app.CreateClient();
        var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();

        var response = await client.GetAsync("/quit");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Quit invoice-check", html);
        Assert.False(lifetime.ApplicationStopping.IsCancellationRequested);
    }

    [Fact]
    public async Task PostQuitWithoutTokenIsRejected()
    {
        using var app = new WebApplicationFactory<Program>();
        using var client = app.CreateClient();
        var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();

        var response = await client.PostAsync("/quit", new FormUrlEncodedContent([]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(lifetime.ApplicationStopping.IsCancellationRequested);
    }

    [Fact]
    public async Task PostQuitWithTokenStopsTheApplication()
    {
        // A factory of its own: stopping the shared fixture would stop the other tests' host.
        using var app = new WebApplicationFactory<Program>();
        using var client = app.CreateClient();
        var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
        var start = await client.GetStringAsync("/");
        var token = AntiforgeryToken().Match(start).Groups[1].Value;
        Assert.NotEmpty(token);

        var response = await client.PostAsync("/quit", new FormUrlEncodedContent(
            [new KeyValuePair<string, string>("__RequestVerificationToken", token)]));
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("You can close this tab.", html);
        var stopped = new TaskCompletionSource();
        using var registration = lifetime.ApplicationStopping.Register(() => stopped.TrySetResult());
        Assert.Same(stopped.Task, await Task.WhenAny(stopped.Task, Task.Delay(TimeSpan.FromSeconds(10))));
    }

    /// <summary>A real Kestrel server on the app's own binding, with a fake browser launcher.</summary>
    private static WebApplicationFactory<Program> KestrelFactory(
        FakeLauncher launcher, string noBrowser, LogSink? logs = null, Dictionary<string, string?>? extra = null)
    {
        var settings = new Dictionary<string, string?> { [LocalHosting.NoBrowserKey] = noBrowser };
        foreach (var (key, value) in extra ?? [])
        {
            settings[key] = value;
        }

        var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(settings));
            builder.ConfigureTestServices(services => services.AddSingleton<IBrowserLauncher>(launcher));
            if (logs is not null)
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
            }
        });
        app.UseKestrel();
        app.StartServer();
        return app;
    }

    private static IReadOnlyList<string> Addresses(WebApplicationFactory<Program> app) =>
        app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.ToList() ?? [];

    private sealed class FakeLauncher : IBrowserLauncher
    {
        public ConcurrentQueue<string> Urls { get; } = new();

        public bool Fail { get; init; }

        public void Open(string url)
        {
            Urls.Enqueue(url);
            if (Fail)
            {
                throw new InvalidOperationException("no browser");
            }
        }
    }

    private sealed class LogSink : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(Messages);

        public void Dispose()
        {
        }

        private sealed class Logger(ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) => messages.Enqueue(formatter(state, exception));
        }
    }
}
