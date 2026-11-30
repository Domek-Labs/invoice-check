using InvoiceCheck.Application;
using InvoiceCheck.Extraction;
using InvoiceCheck.Hosting;
using InvoiceCheck.Validation;

var builder = WebApplication.CreateBuilder(args);

// Environment variables with the INVOICECHECK_ prefix come last, so they win over appsettings.json.
// Decision: docs/adr/0009-model-endpoint-client.md
builder.Configuration.AddInvoiceCheckEnvironmentVariables();
builder.Services.AddModelClient(builder.Configuration);

// The pipeline: PDF text, the model's proposal, every rule, the report. The rule set is built
// once; rules hold no state. Decision: docs/adr/0011-extraction-pipeline.md
builder.Services.AddSingleton<PdfTextReader>();
builder.Services.AddSingleton(DefaultRules.Create());
builder.Services.AddTransient<InvoiceExtractor>();
builder.Services.AddTransient<InvoiceCheckService>();

// Loopback only, free port, browser launch, one stylesheet for every page.
// Decision: docs/adr/0010-local-hosting-and-single-stylesheet.md
builder.AddLocalHosting();
builder.Services.AddRazorPages();

var app = builder.Build();

app.UseStaticFiles();
app.UseRouting();
app.MapRazorPages();

app.Run();

/// <summary>Entry point type, exposed so integration tests can host the app.</summary>
public partial class Program;
