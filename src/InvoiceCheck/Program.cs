using InvoiceCheck.Extraction;

var builder = WebApplication.CreateBuilder(args);

// Environment variables with the INVOICECHECK_ prefix come last, so they win over appsettings.json.
// Decision: docs/adr/0009-model-endpoint-client.md
builder.Configuration.AddInvoiceCheckEnvironmentVariables();
builder.Services.AddModelClient(builder.Configuration);

var app = builder.Build();

app.MapGet("/", () => Results.Text("invoice-check", "text/plain"));

app.Run();

/// <summary>Entry point type, exposed so integration tests can host the app.</summary>
public partial class Program;
