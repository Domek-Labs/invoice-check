var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/", () => Results.Text("invoice-check", "text/plain"));

app.Run();

/// <summary>Entry point type, exposed so integration tests can host the app.</summary>
public partial class Program;
