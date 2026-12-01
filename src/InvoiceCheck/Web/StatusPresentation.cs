using InvoiceCheck.Application;
using InvoiceCheck.Validation;

namespace InvoiceCheck.Web;

/// <summary>How a status is shown: the text the user reads and the CSS class from <c>app.css</c>.</summary>
/// <param name="Label">The status as text; the colour only repeats it.</param>
/// <param name="CssClass">One of the <c>status-*</c> classes of <c>wwwroot/css/app.css</c>.</param>
public sealed record StatusDisplay(string Label, string CssClass);

/// <summary>
/// The one mapping from every status enum to its label and CSS class. No view picks a status
/// class itself. Only a positively checked value or rule and a valid report use
/// <c>status-pass</c>: an <c>Unchecked</c> value is shown as <c>Not checked</c>, never as pass,
/// and an <c>Unplaced</c> value as <c>Line not confirmed</c> with the same unchecked class
/// (amendment of 2026-12-01 in the decision below).
/// A status without an entry throws, so a status added later cannot render without a label.
/// Decision: docs/adr/0012-upload-and-result-view.md
/// </summary>
public static class StatusPresentation
{
    /// <summary>CSS class of a positive verdict.</summary>
    public const string PassClass = "status-pass";

    /// <summary>CSS class of a negative verdict.</summary>
    public const string FailClass = "status-fail";

    /// <summary>CSS class of a value or report that was not checked.</summary>
    public const string UncheckedClass = "status-unchecked";

    /// <summary>CSS class of a missing value.</summary>
    public const string MissingClass = "status-missing";

    /// <summary>CSS class of a rule that does not apply.</summary>
    public const string NotApplicableClass = "status-na";

    /// <summary>Label and class of a value verdict.</summary>
    public static StatusDisplay For(ValueStatus status) => status switch
    {
        ValueStatus.Pass => new("Pass", PassClass),
        ValueStatus.Fail => new("Fail", FailClass),
        ValueStatus.Unchecked => new("Not checked", UncheckedClass),
        ValueStatus.Missing => new("Missing", MissingClass),
        ValueStatus.Unplaced => new("Line not confirmed", UncheckedClass),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "No presentation for this value status."),
    };

    /// <summary>Label and class of a rule result.</summary>
    public static StatusDisplay For(RuleStatus status) => status switch
    {
        RuleStatus.Pass => new("Pass", PassClass),
        RuleStatus.Fail => new("Fail", FailClass),
        RuleStatus.NotApplicable => new("Not applicable", NotApplicableClass),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "No presentation for this rule status."),
    };

    /// <summary>Label and class of the overall report status.</summary>
    public static StatusDisplay For(ReportStatus status) => status switch
    {
        ReportStatus.Valid => new("Valid", PassClass),
        ReportStatus.NotValid => new("Not valid", FailClass),
        ReportStatus.Unreadable => new("Unreadable", UncheckedClass),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "No presentation for this report status."),
    };
}
