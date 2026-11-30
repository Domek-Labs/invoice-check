namespace InvoiceCheck.Tests.Live;

/// <summary>
/// A fact that runs only when the environment variable <see cref="Variable"/> is exactly <c>1</c>;
/// otherwise it is reported as skipped, so a default test run makes no network call. A skipped test
/// counts in <c># tests</c> of <c>scripts/run-tests.sh</c> but in neither <c># pass</c> nor
/// <c># fail</c> (ADR 0002).
/// Decision: docs/adr/0018-live-repeatability-test.md
/// </summary>
public sealed class LiveFactAttribute : FactAttribute
{
    /// <summary>The environment variable that switches live tests on.</summary>
    public const string Variable = "INVOICECHECK_LIVE";

    /// <summary>The skip reason of a live test that is switched off.</summary>
    public const string SkipReason = "Live test: set INVOICECHECK_LIVE=1 and configure the model endpoint with the INVOICECHECK_MODEL__* variables to run it.";

    /// <summary>Skips the test unless <see cref="Variable"/> is exactly <c>1</c>.</summary>
    public LiveFactAttribute()
    {
        if (!IsEnabled(Environment.GetEnvironmentVariable(Variable)))
        {
            Skip = SkipReason;
        }
    }

    /// <summary>True only for the exact value <c>1</c>; <c>true</c>, <c>yes</c> or <c> 1</c> do not count.</summary>
    public static bool IsEnabled(string? value) => string.Equals(value, "1", StringComparison.Ordinal);
}
