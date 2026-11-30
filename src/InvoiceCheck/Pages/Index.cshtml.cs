using InvoiceCheck.Application;
using InvoiceCheck.Extraction;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvoiceCheck.Pages;

/// <summary>
/// The start page and the upload. <c>POST /</c> (antiforgery-protected, <c>multipart/form-data</c>,
/// field <c>file</c>) accepts one PDF of at most <see cref="MaxFileBytes"/>, runs
/// <see cref="InvoiceCheckService"/>, stores the report in <see cref="ReportStore"/> and redirects
/// to <c>/Result/{id}</c>. A rejected file re-renders this page with HTTP 400; a failed check
/// re-renders it with HTTP 200 and a fixed message. No response ever carries a stack trace.
/// Decision: docs/adr/0012-upload-and-result-view.md
/// </summary>
public sealed class IndexModel(InvoiceCheckService service, ReportStore store, ILogger<IndexModel> logger) : PageModel
{
    /// <summary>The largest accepted file: 10 MB.</summary>
    public const long MaxFileBytes = 10L * 1024 * 1024;

    /// <summary>
    /// The request size and multipart body limit: <see cref="MaxFileBytes"/> plus 1 MB for the
    /// multipart framing and the antiforgery field, so a 10 MB file reaches the handler and its
    /// size check, and anything far larger is cut off by the server before it is buffered.
    /// </summary>
    public const long RequestLimitBytes = MaxFileBytes + (1L * 1024 * 1024);

    /// <summary>Message for a missing file or a file that does not start with <c>%PDF-</c>.</summary>
    public const string NotAPdfMessage = "Please upload a PDF file.";

    /// <summary>Message for a file larger than <see cref="MaxFileBytes"/>.</summary>
    public const string TooLargeMessage = "The file is larger than 10 MB.";

    /// <summary>Message for an error no other message covers.</summary>
    public const string GenericErrorMessage = "Something went wrong while checking this invoice.";

    private static readonly byte[] PdfMagic = "%PDF-"u8.ToArray();

    /// <summary>The message shown above the form, or <c>null</c>.</summary>
    public string? ErrorMessage { get; private set; }

    /// <summary>True when the message is about the model endpoint configuration, so the page links to Settings.</summary>
    public bool ShowSettingsLink { get; private set; }

    /// <summary>Text of a configuration error, which names the key and carries no secret.</summary>
    public static string ConfigurationMessage(string detail) =>
        $"The model endpoint is not configured correctly: {detail}. Open Settings.";

    /// <summary>Text of a failed model call.</summary>
    public static string ModelCallMessage(string detail) => $"The model could not be reached: {detail}";

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync(IFormFile? file)
    {
        if (file is null || file.Length == 0)
        {
            return Rejected(NotAPdfMessage);
        }

        // The size is checked on the server, whatever the browser sent.
        if (file.Length > MaxFileBytes)
        {
            return Rejected(TooLargeMessage);
        }

        // A PDF is recognised by its first bytes; file name and content type are not trusted.
        await using var buffer = new MemoryStream();
        await using (var upload = file.OpenReadStream())
        {
            await upload.CopyToAsync(buffer, HttpContext.RequestAborted);
        }

        if (!StartsWithPdfMagic(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)))
        {
            return Rejected(NotAPdfMessage);
        }

        buffer.Position = 0;
        try
        {
            var report = await service.CheckAsync(buffer, HttpContext.RequestAborted);
            var id = store.Add(report);
            return RedirectToPage("/Result", new { id });
        }
        catch (InvoiceReadException exception)
        {
            // Includes NoTextLayerException; both carry a fixed user-facing message.
            ErrorMessage = exception.Message;
        }
        catch (ModelConfigurationException exception)
        {
            ErrorMessage = ConfigurationMessage(exception.Message);
            ShowSettingsLink = true;
        }
        catch (ModelCallException exception)
        {
            ErrorMessage = ModelCallMessage(exception.Message);
        }
        catch (Exception exception) when (!HttpContext.RequestAborted.IsCancellationRequested)
        {
            logger.LogError(exception, "Checking an uploaded invoice failed");
            ErrorMessage = GenericErrorMessage;
        }

        return Page();
    }

    /// <summary>True when <paramref name="bytes"/> start with <c>%PDF-</c>.</summary>
    public static bool StartsWithPdfMagic(ReadOnlySpan<byte> bytes) => bytes.StartsWith(PdfMagic);

    private PageResult Rejected(string message)
    {
        ErrorMessage = message;
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return Page();
    }
}
