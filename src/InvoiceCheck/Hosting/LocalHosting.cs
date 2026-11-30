using System.Net;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace InvoiceCheck.Hosting;

/// <summary>
/// Local hosting: the app listens on the loopback interface only, on a free port, logs the URL
/// it got and opens it in the default browser.
/// Decision: docs/adr/0010-local-hosting-and-single-stylesheet.md
/// </summary>
public static class LocalHosting
{
    /// <summary>The only address the app listens on: loopback, port 0 (the system picks a free port).</summary>
    public const string ListenUrl = "http://127.0.0.1:0";

    /// <summary>
    /// Configuration key that turns the browser launch off when set to <c>1</c> or <c>true</c>.
    /// With the <c>INVOICECHECK_</c> environment prefix this is <c>INVOICECHECK_NO_BROWSER</c>.
    /// </summary>
    public const string NoBrowserKey = "NO_BROWSER";

    /// <summary>
    /// Binds Kestrel to <see cref="ListenUrl"/> and nothing else. Endpoints set in code replace
    /// the <c>urls</c> setting (<c>ASPNETCORE_URLS</c>, <c>--urls</c>), and the empty loader drops
    /// endpoints from the <c>Kestrel</c> configuration section, so neither can widen the binding.
    /// Registers the browser launcher and the service that announces the URL on start.
    /// </summary>
    public static WebApplicationBuilder AddLocalHosting(this WebApplicationBuilder builder)
    {
        var listen = new Uri(ListenUrl);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Configure(new ConfigurationBuilder().Build());
            kestrel.Listen(IPAddress.Parse(listen.Host), listen.Port);
        });
        builder.Services.AddSingleton<IBrowserLauncher, ProcessBrowserLauncher>();
        builder.Services.AddHostedService<StartupAnnouncer>();
        return builder;
    }

    /// <summary>
    /// The URL to announce and open: the first address the server reports, with a trailing
    /// <c>/</c>; <c>null</c> when the server reports none (as the in-memory test server does).
    /// </summary>
    public static string? AnnouncedUrl(IServer server)
    {
        var address = server.Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault();
        if (string.IsNullOrEmpty(address))
        {
            return null;
        }

        return address.EndsWith('/') ? address : address + "/";
    }

    /// <summary>True when <paramref name="value"/> of <see cref="NoBrowserKey"/> turns the launch off.</summary>
    public static bool IsBrowserDisabled(string? value) =>
        value is not null
        && (value.Trim() == "1" || string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Once the host has started, logs <c>Listening on &lt;url&gt;</c> and opens the URL in the
/// browser, unless the server has no address or <see cref="LocalHosting.NoBrowserKey"/> is set.
/// A launch failure is logged; the app keeps running.
/// </summary>
public sealed class StartupAnnouncer(
    IHostApplicationLifetime lifetime,
    IServer server,
    IBrowserLauncher launcher,
    IConfiguration configuration,
    ILogger<StartupAnnouncer> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        lifetime.ApplicationStarted.Register(Announce);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void Announce()
    {
        var url = LocalHosting.AnnouncedUrl(server);
        if (url is null)
        {
            return;
        }

        logger.LogInformation("Listening on {Url}", url);

        if (LocalHosting.IsBrowserDisabled(configuration[LocalHosting.NoBrowserKey]))
        {
            logger.LogInformation("Browser launch is off ({Key}); open {Url} yourself", LocalHosting.NoBrowserKey, url);
            return;
        }

        try
        {
            launcher.Open(url);
        }
        catch (Exception exception)
        {
            logger.LogWarning("Could not open a browser ({Error}); open {Url} yourself", exception.GetType().Name, url);
        }
    }
}
