using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Threading;
using Darp.CodeEditor;
using Darp.CodeEditor.CSharpScript;
using Darp.CodeEditor.CSharpScript.Runner;
using FluentAvalonia.UI.Controls;
using Sample.ScriptApi;
using Sample.Shell;
using ReportScriptSession = Darp.CodeEditor.CSharpScript.Runner.CSharpScriptSession<
    Sample.ScriptApi.IReportSession,
    Sample.ScriptApi.ReportSession
>;

namespace Sample.Samples;

/// <summary>
/// The C# script samples: scripts of the app's script API, which the editor checks against it, run in a session of the
/// sample's own. Typed globals, Talk to the app and Failures are this class with other scripts and panels, because
/// every script can print, call the app, throw and ignore Stop.
/// </summary>
public sealed class ScriptSample : SampleBase
{
    /// <summary>
    /// What the app's scripts see: the members of <see cref="ReportGlobals"/> without qualification, and the script
    /// API's namespace without a <c>using</c>. Completion, hover, signature help and diagnostics know them. The app
    /// marks BannedApiAnalyzers with <c>CSharpScriptAnalyzer="true"</c>: the arguments give it the APIs that the app bans
    /// for scripts, and make a call to one an error.
    /// </summary>
    private static readonly CSharpScriptEnvironment<ReportGlobals> s_environment = new()
    {
        Imports = ["Sample.ScriptApi"],
        CompilerArguments = ["-additionalfile:BannedSymbols.txt", "-warnaserror+:RS0030"],
    };

    private readonly AppSide _app;

    /// <summary>Stops the run of each script that runs.</summary>
    private readonly Dictionary<SampleDocument, CancellationTokenSource> _stops = [];

    /// <summary>
    /// The session that the sample's scripts run in, from their first run on; null before. Sessions don't restart by
    /// themselves: a run after a kill or a crash starts a new one.
    /// </summary>
    private Task<ReportScriptSession>? _session;

    /// <param name="title">The sample's name in the pane.</param>
    /// <param name="description">What the sample shows, for the pane's tooltip.</param>
    /// <param name="summary">
    /// The file in <c>Samples/Summaries</c> that the last tab shows: how this sample's part of the class uses the API.
    /// </param>
    /// <param name="panels">The panel's tabs besides Output, which every script sample has.</param>
    /// <param name="servers">The C# script server, which creates and compiles the scripts.</param>
    /// <param name="scripts">The file names of the sample's scripts, in <c>Samples/Texts</c>.</param>
    public ScriptSample(
        string title,
        string description,
        string summary,
        SamplePanels panels,
        LanguageServers servers,
        params string[] scripts
    )
        : base(title, description, "ScriptSample.cs", summary, SamplePanels.Output | panels)
    {
        _app = new AppSide(this);
        foreach (string name in scripts)
        {
            CSharpScriptDocument<ReportGlobals> script = servers.Scripts.CreateDocument(s_environment, ReadText(name));
            Add(new SampleDocument(name, "C# script", script) { Server = servers.CSharp });
        }
    }

    /// <summary>What the sample's scripts printed, and what the app says about their runs. The UI thread owns it.</summary>
    public ObservableCollection<OutputLine> Output { get; } = [];

    /// <summary>Every call from the sample's scripts to the app. The UI thread owns it.</summary>
    public ObservableCollection<BridgeCall> Bridge { get; } = [];

    /// <summary>
    /// Compiles the text that the editor shows and runs it in the sample's session, until it ends or the user stops it.
    /// The sample's scripts may run at the same time, each once.
    /// </summary>
    public async Task RunAsync(SampleDocument tab)
    {
        if (tab.IsRunning || tab.Document is not CSharpScriptDocument<ReportGlobals> script)
            return;
        using var stop = new CancellationTokenSource();
        _stops[tab] = stop;
        SetRunState(tab, RunState.Running);
        PanelTab = SamplePanels.Output;
        Write(tab, "started", OutputKind.Info);
        long started = Stopwatch.GetTimestamp();
        ReportScriptSession? session = null;
        try
        {
            // The compilation has its own diagnostics, for exactly the text it compiled.
            CSharpScriptCompilation<ReportGlobals> compilation = await script.CompileAsync(stop.Token);
            if (compilation.Script is not { } compiled)
            {
                foreach (Diagnostic error in compilation.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
                    Write(tab, error.Message, OutputKind.Error, LinkTo(tab, error.Snapshot, error.Range));
                Write(tab, "not run: the script has errors", OutputKind.Error);
                return;
            }
            session = await SessionAsync().WaitAsync(stop.Token);
            CSharpScriptRun run = await session.StartScriptAsync(compiled, stop.Token);
            // Stop cancels the script's token, and the run ends once the script returns. The app kills no script that
            // ignores its token: a force stop is the user's choice.
            await run.RunToEndAsync(stop.Token);
            Write(tab, $"completed in {Seconds(started):0.0} s", OutputKind.Info);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            Write(tab, $"stopped after {Seconds(started):0.0} s", OutputKind.Info);
        }
        catch (CSharpScriptException failure)
        {
            // Where the script threw: its innermost frame in the script's own code, in the text it was compiled from.
            SourceLink? link = failure is { ScriptSnapshot: { } text, ScriptPosition: { } position }
                ? LinkTo(tab, text, LineAt(text, position.Line))
                : null;
            Write(tab, $"{failure.ScriptExceptionType}: {failure.Message}", OutputKind.Error, link);
            Write(tab, $"failed after {Seconds(started):0.0} s", OutputKind.Error);
        }
        catch (CSharpScriptConnectionLostException) when (session is not null)
        {
            // The session's process ended, and every run in it; Exited says why.
            CSharpScriptSessionExit exit = await session.Exited;
            Write(
                tab,
                exit.Reason == CSharpScriptSessionExitReason.Killed
                    ? "killed with its session"
                    : $"ended with its session, which exited with code {exit.ExitCode}",
                OutputKind.Error
            );
        }
        catch (InvalidOperationException failure)
        {
            // The C# script server or the session's process did not start.
            Write(tab, failure.Message, OutputKind.Error);
        }
        finally
        {
            _stops.Remove(tab);
            SetRunState(tab, RunState.Idle);
        }
    }

    /// <summary>Cancels the stop token of <paramref name="tab"/>'s run. The script decides when it stops.</summary>
    public void Stop(SampleDocument tab)
    {
        if (tab.RunState != RunState.Running)
            return;
        SetRunState(tab, RunState.Stopping);
        Write(tab, "Stop: the script's stop token is cancelled.", OutputKind.Info);
        _stops[tab].Cancel();
    }

    /// <summary>
    /// Kills the sample's session, and with it every run in it: the only way to end a script that ignores its stop
    /// token. The runs end with <see cref="CSharpScriptConnectionLostException"/>.
    /// </summary>
    public async Task ForceStopAsync()
    {
        if (_session is not { IsCompletedSuccessfully: true } started)
            return;
        Write(
            null,
            "Forced stop: the session is killed, with every run in it. The next run starts a new one.",
            OutputKind.Error
        );
        await started.Result.KillAsync();
    }

    /// <summary>
    /// Stops the runs. The sessions' processes end with the app, also when it is killed, so the app does not wait for
    /// them when it exits.
    /// </summary>
    public override void Dispose()
    {
        foreach (CancellationTokenSource stop in _stops.Values)
            stop.Cancel();
        base.Dispose();
    }

    /// <summary>The sample's session: the one that runs, or a new one when it has ended or did not start.</summary>
    private async Task<ReportScriptSession> SessionAsync()
    {
        if (_session is { IsCompletedSuccessfully: true } started && started.Result.Exited.IsCompleted)
        {
            _session = null;
            await started.Result.DisposeAsync();
        }
        else if (_session is { IsFaulted: true })
            _session = null;
        // Not stopped by a run's token: the session outlives the run that started it.
        _session ??= StartSessionAsync();
        return await _session;
    }

    private async Task<ReportScriptSession> StartSessionAsync()
    {
        long started = Stopwatch.GetTimestamp();
        ReportScriptSession session = await CSharpScriptSession.StartAsync<IReportApp, IReportSession, ReportSession>(
            _app,
            new CSharpScriptSessionOptions
            {
                // What the session's scripts print, from any thread, and from every run at once: a session has one
                // output. Waiting for the UI thread lets a flood of lines drop its oldest in the session, not in the UI.
                Output = line =>
                    Dispatcher.UIThread.Invoke(
                        () => Write(null, line, OutputKind.Printed),
                        DispatcherPriority.Background
                    ),
            }
        );
        Write(null, $"Session started in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms.", OutputKind.Info);
        return session;
    }

    private void Write(SampleDocument? tab, string text, OutputKind kind, SourceLink? link = null)
    {
        const int maxLines = 1000;
        if (Output.Count == maxLines)
            Output.RemoveAt(0);
        Output.Add(new OutputLine(tab?.Name, text, kind) { Link = link });
    }

    private BridgeCall Log(string form, string call)
    {
        var entry = new BridgeCall(DateTime.Now, form, call);
        Bridge.Add(entry);
        return entry;
    }

    private void SetRunState(SampleDocument tab, RunState state)
    {
        tab.RunState = state;
        OnPropertyChanged(nameof(IsRunning));
    }

    private static SourceLink LinkTo(SampleDocument tab, TextSnapshot text, TextRange range) =>
        new($"{tab.Name}, line {text.GetPosition(range.Start).Line}", tab, text, range);

    /// <summary>The whole of line <paramref name="line"/> in <paramref name="text"/>.</summary>
    private static TextRange LineAt(TextSnapshot text, int line) =>
        TextRange.FromBounds(
            text.GetOffset(new TextPosition(line, 1)),
            text.GetOffset(new TextPosition(line, int.MaxValue))
        );

    private static double Seconds(long started) => Stopwatch.GetElapsedTime(started).TotalSeconds;

    /// <summary>
    /// The app's half of the bridge: what the sample's scripts call. Calls come on any thread while a script waits;
    /// the sample's Output and Bridge belong to the UI thread.
    /// </summary>
    private sealed class AppSide : IReportApp
    {
        private readonly ScriptSample _sample;

        public AppSide(ScriptSample sample) => _sample = sample;

        /// <summary>
        /// A call: asks the user in a dialog, and answers what the user typed, or null for Cancel. Stopping the run
        /// cancels <paramref name="cancellationToken"/>, which closes the dialog.
        /// </summary>
        public Task<string?> AskAsync(string question, CancellationToken cancellationToken) =>
            Dispatcher.UIThread.InvokeAsync(async () =>
            {
                BridgeCall call = _sample.Log("call", $"AskAsync(\"{question}\")");
                call.Answer = "waiting for the user";
                try
                {
                    string? answer = await AskUserAsync(question, cancellationToken);
                    call.Answer = answer is null ? "null" : $"\"{answer}\"";
                    return answer;
                }
                catch (OperationCanceledException)
                {
                    call.Answer = "cancelled: the run stopped";
                    throw;
                }
            });

        /// <summary>A notification: shows the message in Output.</summary>
        public Task NotifyAsync(string message, CancellationToken cancellationToken) =>
            Dispatcher
                .UIThread.InvokeAsync(() =>
                {
                    _sample.Log("notification", $"NotifyAsync(\"{message}\")");
                    _sample.Write(null, $"Notification: {message}", OutputKind.Info);
                })
                .GetTask();

        /// <summary>
        /// A stream: books an entry every half a second, for as long as the script reads. A script that leaves its loop,
        /// or whose run stops, cancels <paramref name="cancellationToken"/>.
        /// </summary>
        public async IAsyncEnumerable<Entry> ReadBookingsAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            Entry[] bookings = [new("Food", 12), new("Coffee", 3), new("Travel", 48), new("Books", 25)];
            BridgeCall call = await Dispatcher.UIThread.InvokeAsync(() => _sample.Log("stream", "ReadBookingsAsync()"));
            int booked = 0;
            try
            {
                while (true)
                {
                    await Task.Delay(500, cancellationToken);
                    yield return bookings[booked++ % bookings.Length];
                    int count = booked;
                    Dispatcher.UIThread.Post(() => call.Answer = $"{count} entries so far");
                }
            }
            finally
            {
                Dispatcher.UIThread.Post(() => call.Answer = $"ended after {booked} entries");
            }
        }

        /// <summary>A small dialog with the question and a text box: OK answers the text, Cancel null.</summary>
        private static async Task<string?> AskUserAsync(string question, CancellationToken cancellationToken)
        {
            var answer = new TextBox { PlaceholderText = "Your answer" };
            var dialog = new FAContentDialog
            {
                Title = question,
                Content = answer,
                PrimaryButtonText = "OK",
                CloseButtonText = "Cancel",
                DefaultButton = FAContentDialogButton.Primary,
            };
            dialog.Opened += (_, _) => answer.Focus();
            // The token is cancelled on another thread.
            using (cancellationToken.Register(() => Dispatcher.UIThread.Post(dialog.Hide)))
            {
                FAContentDialogResult result = await dialog.ShowAsync();
                cancellationToken.ThrowIfCancellationRequested();
                return result == FAContentDialogResult.Primary ? answer.Text ?? "" : null;
            }
        }
    }
}
