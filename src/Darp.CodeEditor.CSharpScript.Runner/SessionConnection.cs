using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Darp.CodeEditor.Lsp;

namespace Darp.CodeEditor.CSharpScript.Runner;

/// <summary>
/// The app's end of a session: its process and its connection, under one lock, which decides what the session admits.
/// It admits new runs and calls until the app disposes it or its process ends. New calls on the session side then fail
/// as closing, or as ended once the process has ended.
/// </summary>
internal sealed class SessionConnection
{
    /// <summary>How many lines wait for a slow <see cref="CSharpScriptSessionOptions.Output"/>; older ones are dropped.</summary>
    private const int MaxQueuedOutput = 10_000;

    /// <summary>How long a new process may take to answer.</summary>
    private static readonly TimeSpan s_startLimit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long the end of standard error is awaited once the process has exited: a child it left behind may hold the
    /// pipe open for as long as it runs. Real time, whatever the options' clock: nothing advances a test's clock here.
    /// </summary>
    private static readonly TimeSpan s_standardErrorLimit = TimeSpan.FromMilliseconds(200);

    private readonly ServerProcess _process;
    private readonly RpcConnection _rpc;
    private readonly IRunnerControl _control;
    private readonly CSharpScriptSessionOptions _options;

    /// <summary>Each run's compiled text, for failures in it, also long after the run ended.</summary>
    private readonly ConcurrentDictionary<int, TextSnapshot> _snapshots = new();
    private readonly TaskCompletionSource<CSharpScriptSessionExit> _exit = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    private readonly Lock _lock = new();

    /// <summary>The runs that have not ended, by their starts: what closing waits for.</summary>
    private readonly Dictionary<int, Task<CSharpScriptRun>> _runs = [];
    private CSharpScriptSessionExitReason? _cause;
    private CSharpScriptException? _disposeFailure;

    /// <summary>Set once the app disposes the session.</summary>
    private Task? _disposal;
    private int _lastRun;

    private SessionConnection(ServerProcess process, IRpcTransport transport, CSharpScriptSessionOptions options)
    {
        _process = process;
        _options = options;
        _rpc = new RpcConnection(transport, ExceptionFor, RunFailure.Of, ownCancellationFails: true, OnConnectionLost);
        _control = _rpc.Proxy<IRunnerControl>(SessionWire.ControlPrefix);
    }

    /// <summary>Completes once the process has ended, before the session's runs and calls fail because of it.</summary>
    internal Task<CSharpScriptSessionExit> Exited => _exit.Task;

    /// <summary>Starts the process and creates the session object in it. Tests put gates in the transport.</summary>
    internal static async Task<CSharpScriptSession<TSide, TSession>> OpenAsync<TApp, TSide, TSession>(
        TApp app,
        CSharpScriptSessionOptions options,
        CancellationToken cancellationToken,
        Func<Stream, Stream, IRpcTransport>? createTransport = null
    )
        where TApp : class, IScriptBridge<TApp>
        where TSide : class, IScriptBridge<TSide>
        where TSession : class, TSide
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Before the process starts, so that a bridge whose shape can't be read leaves no process behind.
        _ = (RpcMethods<TApp>.ByName, RpcMethods<TSide>.ByName);
        Channel<string>? output = null;
        if (options.Output is { } receive)
        {
            output = Channel.CreateBounded<string>(
                new BoundedChannelOptions(MaxQueuedOutput)
                {
                    FullMode = BoundedChannelFullMode.DropOldest,
                    SingleReader = true,
                    SingleWriter = true,
                }
            );
            _ = DeliverOutputAsync(output.Reader, receive);
        }
        ServerProcess process;
        try
        {
            process = ServerProcess.Start(
                StartInfo<TApp, TSide, TSession>(options),
                output is null ? null : line => output.Writer.TryWrite(line)
            );
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            output?.Writer.TryComplete();
            throw new InvalidOperationException($"The script session's process did not start: {e.Message}", e);
        }

        createTransport ??= static (output, input) => new FramedTransport(output, input);
        var connection = new SessionConnection(process, createTransport(process.Input, process.Output), options);
        TSide remote = connection._rpc.Proxy<TSide>(refusal: connection.Refusal);
        connection._rpc.AddTarget(app);
        _ = connection.PublishExitAsync(output?.Writer);
        connection._rpc.Start();
        Task<RunFailure?> initialized = connection._control.InitializeAsync();
        try
        {
            RunFailure? failure = await initialized
                .WaitAsync(s_startLimit, options.TimeProvider, cancellationToken)
                .ConfigureAwait(false);
            if (failure is null)
                return new CSharpScriptSession<TSide, TSession>(connection, remote);
            throw connection.ExceptionFor(failure);
        }
        catch (Exception e)
        {
            await connection.KillAsync().ConfigureAwait(false);
            // The kill ends the call that the wait gave up on.
            await ((Task)initialized).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (e is OperationCanceledException or CSharpScriptException)
                throw;
            CSharpScriptSessionExit exit = await connection.Exited.ConfigureAwait(false);
            throw new InvalidOperationException(
                $"The script session's process did not answer: {e.Message}\n{exit.StandardError}",
                e
            );
        }
    }

    internal static ProcessStartInfo StartInfo<TApp, TSide, TSession>(CSharpScriptSessionOptions options)
    {
        (string fileName, string[] arguments) = ScriptAppFiles.RunnerCommand();
        var info = new ProcessStartInfo(
            fileName,
            [
                .. arguments,
                ScriptAppFiles.ScriptApiRoot(),
                TypeName<TSession>(),
                TypeName<TApp>(),
                TypeName<TSide>(),
                .. ScriptAppFiles.FrameworkFolders(),
            ]
        );
        info.Environment["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"] = "1";
        foreach ((string name, string? value) in options.EnvironmentVariables)
        {
            if (value is null)
                info.Environment.Remove(name);
            else
                info.Environment[name] = value;
        }
        return info;
    }

    private static string TypeName<T>() => typeof(T).AssemblyQualifiedName ?? typeof(T).Name;

    /// <summary>Hands lines to the app's callback in order, on a task of its own: it may be as slow as it likes.</summary>
    private static async Task DeliverOutputAsync(ChannelReader<string> lines, Action<string> receive)
    {
        await foreach (string line in lines.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                receive(line);
            }
            // The app's own callback: one line that it can't take must not lose the lines after it.
            catch (Exception) { }
        }
    }

    /// <summary>Starts a run, and returns it once the runner has accepted it.</summary>
    internal Task<CSharpScriptRun> StartRunAsync<TGlobals>(
        CSharpScriptAssembly<TGlobals> script,
        string inputType,
        byte[] input,
        CancellationToken cancellationToken
    )
        where TGlobals : class
    {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled<CSharpScriptRun>(cancellationToken);
        lock (_lock)
        {
            if (_disposal is not null)
            {
                return Task.FromException<CSharpScriptRun>(
                    new ObjectDisposedException(nameof(CSharpScriptSession), "The session is being disposed.")
                );
            }
            if (_exit.Task.IsCompleted)
            {
                return Task.FromException<CSharpScriptRun>(
                    new CSharpScriptConnectionLostException("The process has ended.")
                );
            }
            int id = ++_lastRun;
            _snapshots[id] = script.Snapshot;
            var request = new RunRequest(
                id,
                typeof(TGlobals).AssemblyQualifiedName ?? typeof(TGlobals).Name,
                inputType,
                input,
                script.Image.Assembly,
                script.Image.EntryType,
                script.Image.EntryMethod
            );
            var start = new TaskCompletionSource<CSharpScriptRun>(TaskCreationOptions.RunContinuationsAsynchronously);
            _runs[id] = start.Task;
            // Registered here, so that disposing waits for it; written outside the lock, as the pipe may be full.
            _ = Task.Run(() => FollowRunAsync(request, start));
            return start.Task;
        }
    }

    /// <summary>Starts a run in the runner and follows it to its end.</summary>
    private async Task FollowRunAsync(RunRequest request, TaskCompletionSource<CSharpScriptRun> start)
    {
        var startup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Awaiting Startup is optional, and its failure is Completion's too.
        _ = startup.Task.ContinueWith(
            static task => _ = task.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
        try
        {
            await _control.BeginAsync(request).ConfigureAwait(false);
            start.SetResult(
                new CSharpScriptRun(
                    startup.Task,
                    completion.Task,
                    limit => StopRunAsync(request.Id, completion.Task, limit)
                )
            );
            // Asked beside the end, so that the report of the start never holds the end back.
            _ = ReportStartAsync(request.Id, startup);
            RunOutcome outcome = await _control.JoinAsync(request.Id).ConfigureAwait(false);
            Exception[] failures = [.. outcome.Failures.Select(ExceptionFor)];
            // Under the lock, so that a stop's deadline sees the run either ended or still to kill.
            lock (_lock)
            {
                if (outcome.Started)
                    startup.TrySetResult();
                End(startup, failures, outcome.Stopped);
                End(completion, failures, outcome.Stopped);
            }
        }
        catch (Exception e)
        {
            if (!start.TrySetException(e))
            {
                lock (_lock)
                {
                    startup.TrySetException(e);
                    completion.SetException(e);
                }
            }
        }
        lock (_lock)
            _runs.Remove(request.Id);

        static void End(TaskCompletionSource task, Exception[] failures, bool stopped)
        {
            if (failures.Length > 0)
                task.TrySetException(failures);
            else if (stopped)
                task.TrySetCanceled();
            else
                task.TrySetResult();
        }
    }

    private async Task ReportStartAsync(int id, TaskCompletionSource startup)
    {
        try
        {
            if (await _control.StartupAsync(id).ConfigureAwait(false))
                startup.TrySetResult();
        }
        // The run ends with the session then, and its end settles Startup.
        catch (CSharpScriptConnectionLostException) { }
    }

    private async Task StopRunAsync(int id, Task completion, TimeSpan? killSessionAfter)
    {
        if (completion.IsCompleted)
            return;
        _ = RequestStopAsync(id);
        // The deadline is for the run's end, however it ends. The stop's acknowledgement has no part in it.
        Task ended = completion.ContinueWith(static _ => { }, TaskScheduler.Default);
        if (killSessionAfter is { } limit)
        {
            try
            {
                await ended.WaitAsync(limit, _options.TimeProvider).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                Kill(CSharpScriptSessionExitReason.StopTimedOut, unlessEnded: completion);
            }
        }
        await ended.ConfigureAwait(false);
    }

    private async Task RequestStopAsync(int id)
    {
        try
        {
            await _control.StopAsync(id).ConfigureAwait(false);
        }
        // The run ends with the session then, and its completion says so.
        catch (CSharpScriptConnectionLostException) { }
    }

    /// <summary>Ends the session in the documented order. Safe to call again.</summary>
    internal Task DisposeAsync()
    {
        // On each call, so that an app side's method that awaits this is one of the calls it refuses.
        _rpc.RefuseCalls();
        lock (_lock)
            return _disposal ??= Task.Run(CloseAsync);
    }

    /// <summary>Why a new call on the session side fails at once, or null while the session takes calls.</summary>
    private string? Refusal()
    {
        lock (_lock)
        {
            if (_exit.Task.IsCompleted)
                return "The process has ended.";
            return _disposal is null ? null : "The session is closing.";
        }
    }

    private async Task CloseAsync()
    {
        Task shutdown = ShutdownAsync();
        try
        {
            await shutdown.WaitAsync(_options.DisposeTimeout, _options.TimeProvider).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Kill(CSharpScriptSessionExitReason.DisposeTimedOut);
            // The kill ends it with the connection: Exited says how.
            await shutdown.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        // The process ended first: Exited says how.
        catch (CSharpScriptConnectionLostException) { }
        await _rpc.Ended.ConfigureAwait(false);
    }

    private async Task ShutdownAsync()
    {
        Task<CSharpScriptRun>[] starts;
        lock (_lock)
            starts = [.. _runs.Values];
        // The runner may dispatch the close ahead of a begin written before it.
        await ((Task)Task.WhenAll(starts)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        RunFailure? failure = await _control.CloseAsync().ConfigureAwait(false);
        await Task.WhenAll(starts.Where(s => s.IsCompletedSuccessfully).Select(s => s.Result.Completion))
            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        lock (_lock)
        {
            _disposeFailure = failure is null ? null : ExceptionFor(failure);
            if (!_exit.Task.IsCompleted && _cause is null && !_process.HasExited)
            {
                _cause = CSharpScriptSessionExitReason.Disposed;
                // The runner exits when its connection ends.
                _process.Input.Close();
            }
        }
        await _exit.Task.ConfigureAwait(false);
    }

    /// <summary>Ends the process now, and completes once the connection has ended, without the app side's calls.</summary>
    internal Task KillAsync()
    {
        Kill(CSharpScriptSessionExitReason.Killed);
        return _rpc.Ended;
    }

    /// <summary>
    /// Kills the process unless it, or the run that <paramref name="unlessEnded"/> stands for, has ended. An orderly end
    /// still under way gives way to this cause.
    /// </summary>
    private void Kill(CSharpScriptSessionExitReason reason, Task? unlessEnded = null)
    {
        lock (_lock)
        {
            if (_exit.Task.IsCompleted || _process.HasExited || unlessEnded is { IsCompleted: true })
                return;
            if (_cause is null or CSharpScriptSessionExitReason.Disposed)
                _cause = reason;
        }
        _process.Kill();
    }

    private CSharpScriptException ExceptionFor(RunFailure failure) =>
        new(failure, _snapshots.GetValueOrDefault(failure.Run));

    /// <summary>
    /// The connection broke: holds the failures back until <see cref="Exited"/> is known, and ends a process that broke
    /// its connection but goes on running.
    /// </summary>
    private Task OnConnectionLost()
    {
        bool orderly;
        lock (_lock)
            orderly = _cause == CSharpScriptSessionExitReason.Disposed;
        if (!orderly)
            Kill(CSharpScriptSessionExitReason.Crashed);
        return _exit.Task;
    }

    private async Task PublishExitAsync(ChannelWriter<string>? output)
    {
        await _process.Exited.ConfigureAwait(false);
        await Task.WhenAny(_process.StandardErrorEnded, Task.Delay(s_standardErrorLimit, _options.StandardErrorClock))
            .ConfigureAwait(false);
        output?.TryComplete();
        int exitCode = _process.ExitCode;
        lock (_lock)
        {
            // An orderly end that fails on its way out was a crash after all.
            CSharpScriptSessionExitReason reason =
                _cause is { } cause && (cause != CSharpScriptSessionExitReason.Disposed || exitCode == 0)
                    ? cause
                    : CSharpScriptSessionExitReason.Crashed;
            _exit.SetResult(new CSharpScriptSessionExit(reason, exitCode, _process.StandardErrorTail, _disposeFailure));
        }
        await _rpc.Ended.ConfigureAwait(false);
        _process.Dispose();
    }
}
