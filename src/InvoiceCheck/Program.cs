using InvoiceCheck.Extraction;
using InvoiceCheck.Hosting;

var builder = WebApplication.CreateBuilder(args);

// Environment variables with the INVOICECHECK_ prefix come last, so they win over appsettings.json.
// Decision: docs/adr/0009-model-endpoint-client.md
builder.Configuration.AddInvoiceCheckEnvironmentVariables();
builder.Services.AddModelClient(builder.Configuration);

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
