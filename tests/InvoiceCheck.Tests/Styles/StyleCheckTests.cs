using System.Diagnostics;

namespace InvoiceCheck.Tests.Styles;

/// <summary>
/// Runs <c>scripts/check-styles.sh</c> against the fixture trees under
/// <c>Fixtures/styles/</c> (one clean tree, one tree per rule, one without <c>app.css</c>) and
/// against the repository itself.
/// Decision: docs/adr/0010-local-hosting-and-single-stylesheet.md
/// </summary>
public class StyleCheckTests
{
    private const string Css = "src/InvoiceCheck/wwwroot/css/app.css";

    [Fact]
    public void CleanTreePasses()
    {
        var result = Run(Fixture("clean"));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("check-styles: ok", result.Output);
        Assert.DoesNotContain(": rule ", result.Output);
    }

    [Fact]
    public void Rule1RejectsStyleAttributesAndStyleTags()
    {
        AssertHits("rule1",
            "src/InvoiceCheck/Pages/Index.cshtml:3: rule 1:",
            "src/InvoiceCheck/Pages/Index.cshtml:4: rule 1:",
            "src/InvoiceCheck/Pages/Widget.razor:1: rule 1:");
    }

    [Fact]
    public void Rule2RejectsAnyOtherCssFile()
    {
        AssertHits("rule2",
            "src/InvoiceCheck/wwwroot/css/extra.css:1: rule 2:",
            "src/InvoiceCheck/wwwroot/lib/vendor.CSS:1: rule 2:");
    }

    [Fact]
    public void Rule3RejectsLayoutNullOutsideTheSharedLayout()
    {
        // The clean _Layout.cshtml of the same tree sets Layout = null too and is not reported.
        AssertHits("rule3", "src/InvoiceCheck/Pages/Plain.cshtml:3: rule 3:");
    }

    [Fact]
    public void Rule4RejectsForeignStylesheetLinks()
    {
        AssertHits("rule4",
            "src/InvoiceCheck/Pages/Shared/_Layout.cshtml:5: rule 4: stylesheet link to 'https://cdn.example.test/theme.css'",
            "src/InvoiceCheck/Pages/Shared/_Layout.cshtml:6: rule 4: stylesheet link to '/css/app.css?v=1'");
    }

    [Fact]
    public void Rule5RejectsImport()
    {
        // Line 1 holds an @import inside a comment and is not reported.
        AssertHits("rule5", $"{Css}:2: rule 5:");
    }

    [Fact]
    public void Rule6RejectsColourAndLengthLiteralsOutsideTheTokenBlocks()
    {
        // Line 5: a custom property outside the markers. Lines 9-18: #rrggbb, #rrggbbaa, #rgba,
        // rgb(, rgba(, hsl(, hsla(, white, Black, grey as a var() fallback. Lines 22-27: px, rem,
        // em, pt, a negative px, a rem inside calc(). Line 32: a hex colour in a value that
        // started on the line before. The token blocks (line 3) are not reported.
        int[] colourLines = [5, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 32];
        int[] lengthLines = [22, 23, 24, 25, 26, 27];

        AssertHits("rule6",
        [
            .. colourLines.Select(line => $"{Css}:{line}: rule 6: colour literal"),
            .. lengthLines.Select(line => $"{Css}:{line}: rule 6: length literal"),
        ]);
    }

    [Fact]
    public void Rule6AllowsCommentsSelectorsMediaConditionsAndKeywords()
    {
        // The clean tree's app.css holds a literal in a comment, ID selectors (#add, #beef), a
        // rem in an @media condition, transparent, currentColor, inherit, none, %, vh, vw, fr,
        // ch, unitless numbers and a var() named --color-red. None of them is a hit.
        var css = File.ReadAllText(Path.Combine(Fixture("clean"), Css));
        Assert.Contains("#add:hover", css);
        Assert.Contains("@media (min-width: 40rem)", css);
        Assert.Contains("currentColor", css);

        Assert.Equal(0, Run(Fixture("clean")).ExitCode);
    }

    [Fact]
    public void MissingStylesheetMeansTheCheckDidNotRun()
    {
        var result = Run(Fixture("missing-app-css"));

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("check NOT run", result.Output);
    }

    [Fact]
    public void FilesOnDiskAreCheckedAndBuildOutputIsSkipped()
    {
        var tree = CopyToTemp(Fixture("clean"));
        try
        {
            var web = Path.Combine(tree, "src", "InvoiceCheck");
            Directory.CreateDirectory(Path.Combine(web, "bin"));
            Directory.CreateDirectory(Path.Combine(web, "obj"));
            File.WriteAllText(Path.Combine(web, "bin", "stray.css"), ".stray { margin: 4px; }\n");
            File.WriteAllText(Path.Combine(web, "obj", "Page.cshtml"), "<p style=\"margin: 4px\"></p>\n");

            Assert.Equal(0, Run(tree).ExitCode);

            // A file that git does not track is still on disk, so it is still found.
            File.WriteAllText(Path.Combine(web, "wwwroot", "probe.css"), ".probe { margin: 0; }\n");
            var result = Run(tree);

            Assert.Equal(1, result.ExitCode);
            Assert.Contains("src/InvoiceCheck/wwwroot/probe.css:1: rule 2:", result.Output);
        }
        finally
        {
            Directory.Delete(tree, recursive: true);
        }
    }

    [Fact]
    public void RepositoryPasses()
    {
        var result = Run(RepositoryRoot());

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Contains("check-styles: ok", result.Output);
    }

    private static void AssertHits(string fixture, params string[] expected)
    {
        var result = Run(Fixture(fixture));

        Assert.Equal(1, result.ExitCode);
        var hits = result.Output.Split('\n').Where(line => line.Contains(": rule ")).ToList();
        foreach (var prefix in expected)
        {
            Assert.True(hits.Any(hit => hit.StartsWith(prefix, StringComparison.Ordinal)),
                $"missing hit '{prefix}' in:\n{result.Output}");
        }

        Assert.True(hits.Count == expected.Length, $"expected {expected.Length} hits, got {hits.Count}:\n{result.Output}");
    }

    private sealed record CheckResult(int ExitCode, string Output);

    private static CheckResult Run(string root)
    {
        var start = new ProcessStartInfo("bash")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(RepositoryRoot(), "scripts", "check-styles.sh"));
        start.ArgumentList.Add(root);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("bash did not start");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return new CheckResult(process.ExitCode, stdout.Result + stderr.Result);
    }

    private static string Fixture(string name) =>
        Path.Combine(RepositoryRoot(), "tests", "InvoiceCheck.Tests", "Fixtures", "styles", name);

    /// <summary>Tests run from <c>bin/</c>; the repository root is the first parent holding the solution.</summary>
    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "InvoiceCheck.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("InvoiceCheck.sln not found above " + AppContext.BaseDirectory);
    }

    private static string CopyToTemp(string source)
    {
        var target = Path.Combine(Path.GetTempPath(), "check-styles-" + Guid.NewGuid().ToString("N"));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }

        return target;
    }
}
