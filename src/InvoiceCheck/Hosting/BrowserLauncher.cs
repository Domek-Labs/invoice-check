using System.Diagnostics;
using System.Runtime.InteropServices;

namespace InvoiceCheck.Hosting;

/// <summary>
/// Opens a URL in the user's default browser. Behind an interface so tests can replace the
/// process launch with a fake and assert the URL it was given.
/// Decision: docs/adr/0010-local-hosting-and-single-stylesheet.md
/// </summary>
public interface IBrowserLauncher
{
    /// <summary>Opens <paramref name="url"/>; throws when the browser could not be started.</summary>
    void Open(string url);
}

/// <summary>The program and arguments that open a URL on one operating system.</summary>
public sealed record BrowserCommand(string FileName, IReadOnlyList<string> Arguments)
{
    /// <summary>
    /// <c>cmd /c start "" &lt;url&gt;</c> on Windows, <c>open &lt;url&gt;</c> on macOS and
    /// <c>xdg-open &lt;url&gt;</c> everywhere else. The empty argument after <c>start</c> is the
    /// window title, so a URL is never taken as one.
    /// </summary>
    public static BrowserCommand For(OSPlatform platform, string url)
    {
        if (platform == OSPlatform.Windows)
        {
            return new BrowserCommand("cmd", ["/c", "start", "", url]);
        }

        if (platform == OSPlatform.OSX)
        {
            return new BrowserCommand("open", [url]);
        }

        return new BrowserCommand("xdg-open", [url]);
    }

    /// <summary>The platform this process runs on, as one of the three cases of <see cref="For"/>.</summary>
    public static OSPlatform CurrentPlatform() =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? OSPlatform.Windows
        : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? OSPlatform.OSX
        : OSPlatform.Linux;
}

/// <summary>Starts the platform's URL opener as a child process and does not wait for it.</summary>
public sealed class ProcessBrowserLauncher : IBrowserLauncher
{
    public void Open(string url)
    {
        var command = BrowserCommand.For(BrowserCommand.CurrentPlatform(), url);
        var start = new ProcessStartInfo(command.FileName) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in command.Arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)
            ?? throw new InvalidOperationException($"{command.FileName} did not start");
    }
}
