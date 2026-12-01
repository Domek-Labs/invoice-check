using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace InvoiceCheck.Tests.Ui;

/// <summary>
/// The stylesheet is served from the copy embedded in the assembly, not from a wwwroot folder on disk.
/// Decision: docs/adr/0017-single-file-packaging.md
/// </summary>
public class StaticAssetsTests
{
    [Fact]
    public async Task StylesheetIsServedFromTheEmbeddedCopyWithoutWwwrootOnDisk()
    {
        var contentRoot = Directory.CreateTempSubdirectory("invoicecheck-static-").FullName;
        try
        {
            using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.UseContentRoot(contentRoot);
            });
            using var client = app.CreateClient();

            var response = await client.GetAsync("/css/app.css");
            var css = await response.Content.ReadAsStringAsync();

            Assert.False(Directory.Exists(Path.Combine(contentRoot, "wwwroot")));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/css", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(await File.ReadAllTextAsync(SourceStylesheet()), css);
        }
        finally
        {
            Directory.Delete(contentRoot, recursive: true);
        }
    }

    [Fact]
    public async Task UnknownStaticPathIsNotFound()
    {
        var contentRoot = Directory.CreateTempSubdirectory("invoicecheck-static-").FullName;
        try
        {
            using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.UseContentRoot(contentRoot);
            });
            using var client = app.CreateClient();

            var response = await client.GetAsync("/css/missing.css");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            Directory.Delete(contentRoot, recursive: true);
        }
    }

    /// <summary>The stylesheet in the source tree, found from the test output folder.</summary>
    private static string SourceStylesheet()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "InvoiceCheck.sln")))
            {
                return Path.Combine(dir.FullName, "src", "InvoiceCheck", "wwwroot", "css", "app.css");
            }
        }

        throw new InvalidOperationException("InvoiceCheck.sln not found above " + AppContext.BaseDirectory);
    }
}
