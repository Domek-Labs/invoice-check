using InvoiceCheck.Application;
using InvoiceCheck.Extraction;
using InvoiceCheck.Hosting;
using InvoiceCheck.Pages;
using InvoiceCheck.Validation;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;

// A double-clicked executable starts in an arbitrary working directory, so the content root is the
// folder of the executable: appsettings.json is read from next to it.
// Decision: docs/adr/0017-single-file-packaging.md
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});

// Environment variables with the INVOICECHECK_ prefix come last, so they win over appsettings.json.
// Decision: docs/adr/0009-model-endpoint-client.md
builder.Configuration.AddInvoiceCheckEnvironmentVariables();
builder.Services.AddModelClient(builder.Configuration);

// The pipeline: PDF text, the model's proposal, every rule, the report. The rule set is built
// once; rules hold no state. A throwing rule is logged with its rule id and shown with a fixed
// reason. Decisions: docs/adr/0011-extraction-pipeline.md, docs/adr/0015-rule-error-reason.md
builder.Services.AddSingleton<PdfTextReader>();
builder.Services.AddSingleton(sp => new RuleSet(DefaultRules.Create().Rules, sp.GetRequiredService<ILogger<RuleSet>>()));
builder.Services.AddTransient<InvoiceExtractor>();
builder.Services.AddTransient<InvoiceCheckService>();

// Upload and result view: the last reports in memory only, and request limits of 10 MB plus
// 1 MB for the multipart framing, so a 10 MB file reaches the handler's own size check and
// anything far larger is cut off before it is buffered.
// Decision: docs/adr/0012-upload-and-result-view.md
builder.Services.AddSingleton<ReportStore>();
builder.Services.Configure<FormOptions>(form => form.MultipartBodyLengthLimit = IndexModel.RequestLimitBytes);
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = IndexModel.RequestLimitBytes);

// Loopback only, free port, browser launch, one stylesheet for every page.
// Decision: docs/adr/0010-local-hosting-and-single-stylesheet.md
builder.AddLocalHosting();
builder.Services.AddRazorPages();

var app = builder.Build();

// The stylesheet is embedded in the assembly and served from there, in every environment.
// Decision: docs/adr/0017-single-file-packaging.md
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new ManifestEmbeddedFileProvider(typeof(Program).Assembly, "wwwroot"),
});
app.UseRouting();
app.MapRazorPages();

app.Run();

/// <summary>Entry point type, exposed so integration tests can host the app.</summary>
public partial class Program;
