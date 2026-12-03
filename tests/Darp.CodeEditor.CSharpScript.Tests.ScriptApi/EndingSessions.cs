using Darp.CodeEditor.CSharpScript.Runner;
using UseCases.ScriptApi;

namespace ScriptTests.Api;

/// <summary>
/// A session object that ends each run by telling the app what it learned, as a notification of the run, and adds the
/// failures that the run's globals collected. A run on the device "broken" fails to create its globals; one on
/// "rethrow" ends by throwing its first failure again, and one on "empty" by throwing an empty AggregateException.
/// </summary>
public sealed class EndingSession
    : NoSessionSide,
        IScriptSessionObject<EndingSession, IAppSide>,
        IScriptGlobalsFactory<EndingGlobals, RunInput>,
        IScriptGlobalsFactory<ScriptTestGlobals>
{
    private readonly IAppSide _app;

    private EndingSession(IAppSide app) => _app = app;

    static EndingSession IScriptSessionObject<EndingSession, IAppSide>.Create(IAppSide app) => new(app);

    EndingGlobals IScriptGlobalsFactory<EndingGlobals, RunInput>.CreateGlobals(
        RunInput input,
        CancellationToken stop
    ) => input.Device == "broken" ? throw new InvalidOperationException("no device") : new(stop);

    async ValueTask IScriptGlobalsFactory<EndingGlobals, RunInput>.EndRunAsync(
        RunInput input,
        EndingGlobals? globals,
        ScriptRunOutcome outcome
    )
    {
        string state =
            globals is null ? "none"
            : globals.IsDisposed ? "disposed"
            : "live";
        string failures = string.Join(", ", outcome.Failures.Select(f => f.Message));
        await _app.NotifyAsync(
            input.RunId,
            $"failures: [{failures}], stop requested: {outcome.StopRequested}, globals: {state}",
            CancellationToken.None
        );
        if (input.Device == "rethrow")
            throw outcome.Failures[0];
        if (input.Device == "empty")
            throw new AggregateException();
        if (globals?.Failed is [_, ..] failed)
            throw new AggregateException(failed.Select(message => new InvalidOperationException(message)));
    }

    ScriptTestGlobals IScriptGlobalsFactory<ScriptTestGlobals>.CreateGlobals(CancellationToken stop) => new();

    ValueTask IScriptGlobalsFactory<ScriptTestGlobals>.EndRunAsync(
        ScriptTestGlobals? globals,
        ScriptRunOutcome outcome
    ) => new(_app.NotifyAsync("without input", $"failures: {outcome.Failures.Count}", CancellationToken.None));
}

/// <summary>The globals of <see cref="EndingSession"/>: they collect failures, and may fail to end.</summary>
public sealed class EndingGlobals : IDisposable
{
    private readonly List<string> _failed = [];

    internal EndingGlobals(CancellationToken stop) => Stop = stop;

    /// <summary>Cancelled when the app stops the run.</summary>
    public CancellationToken Stop { get; }

    /// <summary>Whether disposing these globals throws.</summary>
    public bool ThrowOnDispose { get; set; }

    internal IReadOnlyList<string> Failed => _failed;

    internal bool IsDisposed { get; private set; }

    /// <summary>Records a failure, which the session object adds to the run's when the run ends.</summary>
    public void Fail(string message) => _failed.Add(message);

    void IDisposable.Dispose()
    {
        IsDisposed = true;
        if (ThrowOnDispose)
            throw new InvalidOperationException("dispose failed");
    }
}
