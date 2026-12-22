using Darp.CodeEditor.CSharpScript.Runner;
using PolyType;

namespace Sample.ScriptApi;

/// <summary>
/// The app's half of the bridge: what report scripts may ask of the app. The app implements it; scripts call it
/// through <see cref="ReportGlobals"/>, which pass the run's stop token.
/// </summary>
[ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
public partial interface IReportApp
{
    /// <summary>Script to app, a call: asks the user, and waits for the answer, as long as the user needs.</summary>
    /// <returns>The answer; null when the user declines, which is an answer too, not a failure.</returns>
    Task<string?> AskAsync(string question, CancellationToken cancellationToken);

    /// <summary>Script to app, a notification: news for the app to show, such as progress. It has no answer.</summary>
    Task NotifyAsync(string message, CancellationToken cancellationToken);

    /// <summary>App to script, a stream: the entries that the app books from now on, until the script leaves.</summary>
    IAsyncEnumerable<Entry> ReadBookingsAsync(CancellationToken cancellationToken);
}

/// <summary>What the app may ask of a report session: nothing yet, as it only runs scripts.</summary>
[ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
public partial interface IReportSession;

/// <summary>The session object of report scripts: it creates each run's globals, in the runner.</summary>
public sealed class ReportSession
    : IReportSession,
        IScriptSessionObject<ReportSession, IReportApp>,
        IScriptGlobalsFactory<ReportGlobals>
{
    private readonly IReportApp _app;

    private ReportSession(IReportApp app) => _app = app;

    /// <inheritdoc />
    static ReportSession IScriptSessionObject<ReportSession, IReportApp>.Create(IReportApp app) => new(app);

    /// <inheritdoc />
    ReportGlobals IScriptGlobalsFactory<ReportGlobals>.CreateGlobals(CancellationToken stop) => new(_app, stop);
}
