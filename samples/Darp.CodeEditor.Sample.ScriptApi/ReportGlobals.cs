namespace Sample.ScriptApi;

/// <summary>A booked amount.</summary>
/// <param name="Category">What it was for.</param>
/// <param name="Amount">How much, in whole euros.</param>
public sealed record Entry(string Category, int Amount);

/// <summary>What a report script sees: its members can be used without qualification.</summary>
public sealed class ReportGlobals
{
    private readonly IReportApp _app;

    internal ReportGlobals(IReportApp app, CancellationToken stop)
    {
        _app = app;
        Stop = stop;
    }

    /// <summary>Cancelled when the user presses Stop. Pass it to everything that waits.</summary>
    public CancellationToken Stop { get; }

    /// <summary>Yesterday's entries.</summary>
    public IReadOnlyList<Entry> Entries { get; } = [new("Rent", 900), new("Food", 42), new("Food", 18)];

    /// <summary>Adds a line to the report.</summary>
    /// <param name="category">The line's name.</param>
    /// <param name="amount">The line's amount, in whole euros.</param>
    public void Report(string category, int amount) => Console.WriteLine($"{category, -12} {amount, 8}");

    /// <summary>Asks the user, and waits for the answer.</summary>
    /// <param name="question">What to ask.</param>
    /// <returns>The answer; null when the user declines.</returns>
    public Task<string?> AskAsync(string question) => _app.AskAsync(question, Stop);

    /// <summary>
    /// Tells the app some news, such as progress, which the app shows. It has no answer: the task completes once the app
    /// has the news.
    /// </summary>
    /// <param name="message">The news.</param>
    public Task NotifyAsync(string message) => _app.NotifyAsync(message, Stop);

    /// <summary>The entries that the app books from now on, as it books them. Leaving the loop ends them.</summary>
    public IAsyncEnumerable<Entry> ReadBookingsAsync() => _app.ReadBookingsAsync(Stop);
}
