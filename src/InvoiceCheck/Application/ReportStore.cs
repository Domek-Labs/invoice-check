namespace InvoiceCheck.Application;

/// <summary>
/// Keeps the most recent <see cref="Capacity"/> reports in memory under a random id, so the
/// result page and the downloads can read them. Adding a report beyond the capacity drops the
/// oldest one. Nothing is written to disk; a restart forgets every report. Thread-safe;
/// registered as a singleton.
/// Decision: docs/adr/0012-upload-and-result-view.md
/// </summary>
public sealed class ReportStore
{
    /// <summary>The most reports kept at once.</summary>
    public const int Capacity = 20;

    private readonly Lock gate = new();
    private readonly Dictionary<Guid, CheckReport> reports = [];
    private readonly Queue<Guid> order = new();

    /// <summary>Stores <paramref name="report"/> and returns its new random id.</summary>
    public Guid Add(CheckReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        lock (gate)
        {
            var id = Guid.NewGuid();
            while (reports.ContainsKey(id))
            {
                id = Guid.NewGuid();
            }

            reports[id] = report;
            order.Enqueue(id);
            while (order.Count > Capacity)
            {
                reports.Remove(order.Dequeue());
            }

            return id;
        }
    }

    /// <summary>The report stored under <paramref name="id"/>, or <c>null</c> when it is unknown or was dropped.</summary>
    public CheckReport? Get(Guid id)
    {
        lock (gate)
        {
            return reports.GetValueOrDefault(id);
        }
    }
}
