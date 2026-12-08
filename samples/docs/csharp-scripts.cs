#:project ../../src/Darp.CodeEditor.CSharpScript.Runner/Darp.CodeEditor.CSharpScript.Runner.csproj
#:project ../../src/Darp.CodeEditor.CSharpScript.Runner.Abstractions/Darp.CodeEditor.CSharpScript.Runner.Abstractions.csproj

using System.Diagnostics;
using Darp.CodeEditor;
using Darp.CodeEditor.CSharpScript;
using Darp.CodeEditor.CSharpScript.Runner;
using PolyType;

// The parts of a script API in one file, so that CI compiles them. A real app keeps them in the projects that the guide
// names and marks those with CSharpScriptReference; only then can its scripts run.
Console.WriteLine("Compile-only: the C# script samples of samples/Darp.CodeEditor.Sample run scripts.");

// --8<-- [start:bridge]
[ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
public partial interface IAppSide
{
    Task<string> AskAsync(string question, CancellationToken cancellationToken);
}

[ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
public partial interface ISessionSide
{
    Task<string> GetStatusAsync(CancellationToken cancellationToken);
}

[GenerateShape]
public sealed partial record RunInput(string Name);

// --8<-- [end:bridge]

// --8<-- [start:runner-side]
public sealed class Session
    : ISessionSide,
        IScriptSessionObject<Session, IAppSide>,
        IScriptGlobalsFactory<Globals, RunInput>
{
    private readonly IAppSide _app;

    private Session(IAppSide app) => _app = app;

    static Session IScriptSessionObject<Session, IAppSide>.Create(IAppSide app) => new(app);

    Globals IScriptGlobalsFactory<Globals, RunInput>.CreateGlobals(RunInput input, CancellationToken stop) =>
        new(_app, input, stop);

    // Optional: the end of each run, once its globals are disposed. What it throws joins the run's Completion.
    ValueTask IScriptGlobalsFactory<Globals, RunInput>.EndRunAsync(
        RunInput input,
        Globals? globals,
        ScriptRunOutcome outcome
    )
    {
        Console.WriteLine($"{input.Name}: {outcome.Failures.Count} failures, stop requested: {outcome.StopRequested}");
        return ValueTask.CompletedTask;
    }

    public Task<string> GetStatusAsync(CancellationToken cancellationToken) => Task.FromResult("ready");
}

/// <summary>What scripts see: its public members can be used without qualification.</summary>
public sealed class Globals
{
    private readonly IAppSide _app;

    internal Globals(IAppSide app, RunInput input, CancellationToken stop)
    {
        _app = app;
        Input = input;
        Stop = stop;
    }

    /// <summary>What the app gave this run.</summary>
    public RunInput Input { get; }

    /// <summary>Cancelled when the app stops the run. Pass it to everything that waits.</summary>
    public CancellationToken Stop { get; }

    /// <summary>Asks the app, and waits for its answer.</summary>
    public Task<string> AskAsync(string question) => _app.AskAsync(question, Stop);
}

// --8<-- [end:runner-side]

// --8<-- [start:app-side]
public sealed class AppSide : IAppSide
{
    public Task<string> AskAsync(string question, CancellationToken cancellationToken) => Task.FromResult("yes");
}

// --8<-- [end:app-side]

public static class Examples
{
    public static (CSharpScriptServer, CSharpScriptEnvironment<Globals>) Define()
    {
        // --8<-- [start:environment]
        // One server for the whole app. Its process starts with the first document or compilation.
        var server = new CSharpScriptServer(
            new CSharpScriptServerOptions { StandardError = line => Trace.WriteLine(line, "C# scripts") }
        );

        // What scripts of this kind see: the members of Globals, and System.Text.Json without a using directive.
        var environment = new CSharpScriptEnvironment<Globals> { Imports = ["System.Text.Json"] };
        // --8<-- [end:environment]
        return (server, environment);
    }

    public static CSharpScriptEnvironment<Globals> Analyze()
    {
        // --8<-- [start:analyzers]
        // The marked BannedApiAnalyzers reads BannedSymbols.txt next to the app, and a banned call is an error.
        var environment = new CSharpScriptEnvironment<Globals>
        {
            CompilerArguments = ["-additionalfile:BannedSymbols.txt", "-warnaserror+:RS0030"],
        };
        // --8<-- [end:analyzers]
        return environment;
    }

    public static CSharpScriptDocument<Globals> Edit(
        CodeEditor editor,
        CSharpScriptServer server,
        CSharpScriptEnvironment<Globals> environment
    )
    {
        // --8<-- [start:edit]
        CSharpScriptDocument<Globals> document = server.CreateDocument(environment, """await AskAsync("Continue?");""");
        editor.Document = document;
        // --8<-- [end:edit]
        return document;
    }

    public static async Task RunAsync(
        CSharpScriptDocument<Globals> document,
        CancellationToken cancellationToken,
        CancellationToken stop
    )
    {
        // --8<-- [start:run]
        // The text as it is now: edits after this call don't change what runs.
        CSharpScriptCompilation<Globals> compilation = await document.CompileAsync(cancellationToken);
        if (compilation.Script is not { } script)
            throw new InvalidOperationException("The script has errors: see compilation.Diagnostics.");

        await using CSharpScriptSession<ISessionSide, Session> session = await CSharpScriptSession.StartAsync<
            IAppSide,
            ISessionSide,
            Session
        >(new AppSide(), new CSharpScriptSessionOptions { Output = Console.WriteLine }, cancellationToken);
        // Remote is the session side: the app calls the session object through it.
        Console.WriteLine(await session.Remote.GetStatusAsync(cancellationToken));

        CSharpScriptRun run = await session.StartScriptAsync(script, new RunInput("first"), cancellationToken);
        await run.RunToEndAsync(stop, killSessionAfter: TimeSpan.FromSeconds(2));
        // --8<-- [end:run]
    }

    public static async Task ReportAsync(
        CodeEditor editor,
        CSharpScriptDocument<Globals> document,
        CSharpScriptSession<ISessionSide, Session> session,
        CancellationToken stop
    )
    {
        // --8<-- [start:failures]
        CSharpScriptCompilation<Globals>? compilation = null;
        try
        {
            compilation = await document.CompileAsync(stop);
            if (compilation.Script is not { } script)
            {
                Diagnostic error = compilation.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error);
                Select(editor, document, error.Snapshot, error.Range);
                return;
            }
            CSharpScriptRun run = await session.StartScriptAsync(script, new RunInput("first"), stop);
            await run.RunToEndAsync(stop, killSessionAfter: TimeSpan.FromSeconds(2));
        }
        catch (OperationCanceledException)
        {
            // By the stop token, StopAsync or the session's disposal.
            Console.WriteLine("Stopped.");
        }
        catch (CSharpScriptException failure)
        {
            Console.WriteLine($"{failure.ScriptExceptionType}: {failure.Message}");
            // A callback that another script left can fail in this run, with that script's text.
            if (failure is { ScriptSnapshot: { } text, ScriptPosition: { } position } && text == compilation?.Snapshot)
                Select(editor, document, text, new TextRange(text.GetOffset(position), 0));
        }
        catch (CSharpScriptConnectionLostException)
        {
            CSharpScriptSessionExit exit = await session.Exited;
            Console.WriteLine($"The session ended ({exit.Reason}):\n{exit.StandardError}");
        }
        // --8<-- [end:failures]
    }

    // --8<-- [start:select]
    static void Select(CodeEditor editor, CodeDocument document, TextSnapshot compiled, TextRange range)
    {
        // The user may have switched to another document, or typed since the compilation.
        if (editor.Document != document)
            return;
        TextRange current = document.MapToCurrent(compiled, range);
        editor.Selection = new TextSelection(current.Start, current.End);
        editor.ScrollTo(current);
    }
    // --8<-- [end:select]
}
