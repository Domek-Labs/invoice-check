using InvoiceCheck.Extraction;

namespace InvoiceCheck.Tests.Fakes;

/// <summary>
/// <see cref="IModelClient"/> for tests: returns recorded answers in order and remembers every
/// call. An enqueued exception is thrown instead of an answer. No network is involved.
/// </summary>
public sealed class FakeModelClient : IModelClient
{
    private readonly Queue<Func<string>> answers = new();

    /// <summary>The calls made so far, in order.</summary>
    public List<(string SystemPrompt, string UserPrompt, string JsonSchema)> Calls { get; } = [];

    /// <summary>Creates a fake that returns the given answers in order.</summary>
    public FakeModelClient(params string[] recordedAnswers)
    {
        foreach (var answer in recordedAnswers)
        {
            Enqueue(answer);
        }
    }

    /// <summary>Adds an answer to return on a later call.</summary>
    public FakeModelClient Enqueue(string answer)
    {
        answers.Enqueue(() => answer);
        return this;
    }

    /// <summary>Adds an exception to throw on a later call.</summary>
    public FakeModelClient EnqueueFailure(Exception exception)
    {
        answers.Enqueue(() => throw exception);
        return this;
    }

    /// <inheritdoc />
    public Task<string> CompleteJsonAsync(string systemPrompt, string userPrompt, string jsonSchema, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Calls.Add((systemPrompt, userPrompt, jsonSchema));
        if (answers.Count == 0)
        {
            throw new InvalidOperationException("FakeModelClient has no recorded answer left.");
        }

        return Task.FromResult(answers.Dequeue()());
    }
}
