using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvoiceCheck.Pages;

/// <summary>
/// <c>GET /quit</c> only shows the page. <c>POST /quit</c> (antiforgery-protected, as every
/// Razor Pages POST) renders the "you can close this tab" page and stops the application once
/// that response has been sent.
/// Decision: docs/adr/0010-local-hosting-and-single-stylesheet.md
/// </summary>
public sealed class QuitModel(IHostApplicationLifetime lifetime) : PageModel
{
    /// <summary>True on the response to the POST that stops the application.</summary>
    public bool Stopped { get; private set; }

    public void OnGet()
    {
    }

    public void OnPost()
    {
        Stopped = true;
        Response.OnCompleted(() =>
        {
            lifetime.StopApplication();
            return Task.CompletedTask;
        });
    }
}
