using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using Darp.CodeEditor.CSharpScript.Runner;
using Darp.CodeEditor.Lsp;
using Darp.CodeEditor.Tests;
using Microsoft.Extensions.Logging;
using PolyType;
using PolyType.Abstractions;
using ScriptTests.Api;
using UseCases.Communication;
using UseCases.Failures;
using UseCases.Headless;
using UseCases.ScriptApi;
using UseCases.Startup;

namespace Darp.CodeEditor.CSharpScript.Tests;

/// <summary>Real sessions in real runner processes. Races are forced with gates in the transport or the app side.</summary>
[Collection(ScriptServerFixture.Collection)]
public sealed class ScriptSessionTests
{
    private readonly CSharpScriptServer _server;

    public ScriptSessionTests(ScriptServerFixture fixture)
    {
        Assert.SkipUnless(ScriptServerFixture.HasServer, "This app has no C# helpers next to it.");
        _server = fixture.Server;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Task<CSharpScriptAssembly<ScriptGlobals>> Compile(string code) =>
        CompileAs(ScriptEnvironments.Default, code);

    private async Task<CSharpScriptAssembly<TGlobals>> CompileAs<TGlobals>(
        CSharpScriptEnvironment<TGlobals> environment,
        string code
    )
        where TGlobals : class
    {
        CSharpScriptCompilation<TGlobals> compilation = await _server.CompileAsync(environment, code, Token);
        return compilation.Script.ShouldNotBeNull(string.Join("; ", compilation.Diagnostics.Select(d => d.Message)));
    }

    private static Task<CSharpScriptSession<ISessionSide, Session>> Start(
        TestApp? app = null,
        CSharpScriptSessionOptions? options = null
    ) => CSharpScriptSession.StartAsync<IAppSide, ISessionSide, Session>(app ?? new TestApp(), options ?? new(), Token);

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task Dynamic_code_compiles_in_the_editor_and_runs_by_default()
    {
        const string code = """
            dynamic value = "script";
            if (value.ToUpperInvariant() != "SCRIPT")
                throw new InvalidOperationException("Dynamic dispatch returned the wrong value.");
            """;
        using var document = await Script<ScriptGlobals>.OpenAsync(
            _server,
            ScriptEnvironments.Default,
            code + "\n" + Script<ScriptGlobals>.EndMarker
        );
        (await document.DiagnosticsAsync()).ShouldBeEmpty();

        await using var session = await Start();
        CSharpScriptRun run = await session.StartScriptAsync(
            await Compile(code),
            new RunInput("dynamic", "device"),
            Token
        );
        await Wait.ForAsync(run.Completion);
    }

    [Fact]
    public async Task Unsafe_code_is_an_error_without_its_argument()
    {
        using var document = await Script<ScriptGlobals>.OpenAsync(
            _server,
            ScriptEnvironments.Default,
            "unsafe { int value = 42; int* pointer = &value; _ = *pointer; }\n" + Script<ScriptGlobals>.EndMarker
        );
        Diagnostic error = (await document.DiagnosticsAsync()).ShouldHaveSingleItem();
        error.Code.ShouldBe("CS0227");
        error.Severity.ShouldBe(DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task Code_that_arguments_allow_compiles_in_the_editor_and_runs()
    {
        var environment = ScriptEnvironments.Default with { CompilerArguments = ["-unsafe", "-define:USE_POINTER"] };
        const string code = """
            #if USE_POINTER
            unsafe
            {
                int value = 42;
                int* pointer = &value;
                dynamic text = (*pointer).ToString();
                if (text.PadLeft(3, '0') != "042")
                    throw new InvalidOperationException("The pointer read the wrong value.");
            }
            #else
            #error USE_POINTER is not defined
            #endif
            """;
        using var document = await Script<ScriptGlobals>.OpenAsync(
            _server,
            environment,
            code + "\n" + Script<ScriptGlobals>.EndMarker
        );
        (await document.DiagnosticsAsync()).ShouldBeEmpty();

        await using var session = await Start();
        CSharpScriptRun run = await session.StartScriptAsync(
            await CompileAs(environment, code),
            new RunInput("unsafe", "device"),
            Token
        );
        await Wait.ForAsync(run.Completion);
    }

    [Fact]
    public async Task Checked_arithmetic_throws_in_the_runner()
    {
        var environment = ScriptEnvironments.Default with { CompilerArguments = ["-checked"] };
        CSharpScriptAssembly<ScriptGlobals> script = await CompileAs(
            environment,
            "int number = int.MaxValue;\n_ = number + 1;"
        );
        await using var session = await Start();
        CSharpScriptRun run = await session.StartScriptAsync(script, new RunInput("checked", "device"), Token);

        var failure = await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(run.Completion));
        failure.ScriptExceptionType.ShouldBe("System.OverflowException");
        failure.ScriptPosition.ShouldBe(new TextPosition(2, 1));
        failure.ScriptStackTrace.ShouldNotBeNull().ShouldContain(" in Script.csx:line 2");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_optimized_script_is_marked_so_and_still_names_where_it_threw(bool optimize)
    {
        var environment = ScriptEnvironments.Default with { CompilerArguments = optimize ? ["-optimize+"] : [] };
        CSharpScriptAssembly<ScriptGlobals> script = await CompileAs(
            environment,
            """
            int ReadIndex(int[] values, int index) => values[index];
            var data = new[] { 1 };
            _ = ReadIndex(data, 4);
            """
        );
        using (var pe = new PEReader(new MemoryStream(script.Image.Assembly)))
        {
            ScriptCompilerArgumentTests
                .DebuggingModes(pe)
                .HasFlag(DebuggableAttribute.DebuggingModes.DisableOptimizations)
                .ShouldBe(!optimize);
        }

        await using var session = await Start();
        CSharpScriptRun run = await session.StartScriptAsync(script, new RunInput("optimized", "device"), Token);
        var failure = await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(run.Completion));
        failure.ScriptExceptionType.ShouldBe("System.IndexOutOfRangeException");
        failure.ScriptPosition.ShouldBe(new TextPosition(1, 43));
    }

    [Fact]
    public async Task Overlapping_runs_have_their_own_kind_of_globals_and_their_own_input()
    {
        var written = Gate();
        var received = new TaskCompletionSource<(string, double[])>(TaskCreationOptions.RunContinuationsAsynchronously);
        var app = new TestApp(
            ask: (question, _) =>
            {
                written.TrySetResult();
                return Task.FromResult(question);
            },
            receive: (runId, values) =>
            {
                received.TrySetResult((runId, values));
                return Task.CompletedTask;
            }
        );
        await using var session = await Start(app);
        CSharpScriptRun writer = await session.StartScriptAsync(
            await Compile(
                """await Messages.Writer.WriteAsync(Input.RunId + Input.Device, Stop); await AskAsync("written");"""
            ),
            new RunInput("seven", "chars"),
            Token
        );
        await Wait.ForAsync(written.Task);
        CSharpScriptRun reader = await session.StartScriptAsync(
            await CompileAs(ScriptEnvironments.Reader, "await SendAsync((await Messages.ReadAsync(Stop)).Length);"),
            Token
        );
        await Wait.ForAsync(Task.WhenAll(writer.Completion, reader.Completion));
        (string runId, double[] values) = await Wait.ForAsync(received.Task);
        runId.ShouldBe("reader");
        values.ShouldBe([10.0]);
    }

    [Fact]
    public async Task Calls_go_both_ways_while_the_other_side_waits()
    {
        CSharpScriptSession<ISessionSide, Session>? session = null;
        string? notified = null;
        var app = new TestApp(
            ask: async (_, token) => await session!.Remote.GetStatusAsync(token),
            notify: message => notified = message
        );
        session = await Start(app);
        await using (session)
        {
            await session.Remote.InitializeAsync("bench", Token);
            CSharpScriptRun run = await session.StartScriptAsync(
                await Compile("""await NotifyAsync(await AskAsync("status?"));"""),
                new RunInput("one", "device"),
                Token
            );
            await Wait.ForAsync(run.Completion);
        }
        notified.ShouldBe("bench: no calculation");
    }

    [Fact]
    public async Task A_callback_that_outlives_its_run_reports_its_original_line()
    {
        CSharpScriptAssembly<ScriptGlobals> script = await Compile(
            """
            // The second line throws, long after this run has ended.
            SetCalculation(x => throw new FormatException("from the callback"));
            """
        );
        await using var session = await Start();
        CSharpScriptRun run = await session.StartScriptAsync(script, new RunInput("one", "device"), Token);
        await Wait.ForAsync(run.Completion);

        var failure = await Should.ThrowAsync<CSharpScriptException>(() => session.Remote.CalculateAsync(1, Token));

        failure.ScriptExceptionType.ShouldBe("System.FormatException");
        failure.Message.ShouldBe("from the callback");
        failure.ScriptSnapshot.ShouldBeSameAs(script.Snapshot);
        failure.ScriptPosition.ShouldNotBeNull().Line.ShouldBe(2);
    }

    [Fact]
    public async Task A_session_method_that_cancels_itself_arrives_as_cancelled()
    {
        CSharpScriptAssembly<ScriptGlobals> script = await Compile(
            "SetCalculation(x => throw new OperationCanceledException());"
        );
        await using var session = await Start();
        CSharpScriptRun run = await session.StartScriptAsync(script, new RunInput("one", "device"), Token);
        await Wait.ForAsync(run.Completion);

        await Should.ThrowAsync<OperationCanceledException>(() => session.Remote.CalculateAsync(1, Token));
    }

    [Fact]
    public async Task A_Create_that_throws_is_a_script_exception_and_ends_the_process()
    {
        var failure = await Should.ThrowAsync<CSharpScriptException>(() =>
            CSharpScriptSession.StartAsync<IAppSide, ISessionSide, ThrowingSession>(new TestApp(), Token)
        );
        failure.ScriptExceptionType.ShouldBe("System.FormatException");
        failure.Message.ShouldBe("The session object failed.");
    }

    [Fact]
    public async Task A_Create_that_throws_its_own_cancellation_stays_a_script_exception()
    {
        var failure = await Should.ThrowAsync<CSharpScriptException>(() =>
            CSharpScriptSession.StartAsync<IAppSide, ISessionSide, CancellingSession>(new TestApp(), Token)
        );
        failure.ScriptExceptionType.ShouldBe("System.OperationCanceledException");
    }

    [Fact]
    public async Task A_bridge_whose_shape_cant_be_read_fails_before_a_process_starts()
    {
        bool started = false;
        await Should.ThrowAsync<TypeInitializationException>(() =>
            SessionConnection.OpenAsync<IUnreadableApp, ISessionSide, Session>(
                new UnreadableApp(),
                new(),
                Token,
                (output, input) =>
                {
                    started = true;
                    return new FramedTransport(output, input);
                }
            )
        );
        started.ShouldBeFalse();
    }

    private sealed class UnreadableApp : IUnreadableApp;

    [Fact]
    public async Task A_session_that_ended_has_closed_its_pipes()
    {
        Stream? input = null;
        Stream? output = null;
        await using var session = await SessionConnection.OpenAsync<IAppSide, ISessionSide, Session>(
            new TestApp(),
            new(),
            Token,
            (toRunner, fromRunner) =>
            {
                (output, input) = (toRunner, fromRunner);
                return new FramedTransport(toRunner, fromRunner);
            }
        );

        await Wait.ForAsync(session.KillAsync());

        Should.Throw<ObjectDisposedException>(() => input.ShouldNotBeNull().ReadByte());
        Should.Throw<ObjectDisposedException>(() => output.ShouldNotBeNull().WriteByte(0));
    }

    [Fact]
    public async Task A_cancelled_start_is_cancelled()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() =>
            CSharpScriptSession.StartAsync<IAppSide, ISessionSide, Session>(new TestApp(), cancelled.Token)
        );
    }

    [Fact]
    public async Task A_failing_script_ends_only_its_run()
    {
        await using var session = await Start();
        CSharpScriptAssembly<ScriptGlobals> failing = await Compile(
            """
            var x = 1;
            throw new InvalidOperationException("line two");
            """
        );
        CSharpScriptRun run = await session.StartScriptAsync(failing, new RunInput("one", "device"), Token);

        var failure = await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(run.Completion));

        failure.ScriptPosition.ShouldNotBeNull().Line.ShouldBe(2);
        failure.ScriptSnapshot.ShouldBeSameAs(failing.Snapshot);
        (await session.Remote.GetStatusAsync(Token)).ShouldContain("no calculation");
    }

    [Fact]
    public async Task A_script_exception_whose_message_throws_fails_its_run_and_the_session_still_ends()
    {
        await using var session = await Start();
        CSharpScriptAssembly<ScriptGlobals> failing = await Compile(
            """
            throw new UnreadableException();

            class UnreadableException : Exception
            {
                public override string Message => throw new InvalidOperationException("The message can't be read.");
            }
            """
        );
        CSharpScriptRun run = await session.StartScriptAsync(failing, new RunInput("one", "device"), Token);

        var failure = await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(run.Completion));
        await Wait.ForAsync(session.DisposeAsync().AsTask());

        (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
        failure.ScriptExceptionType.ShouldEndWith("UnreadableException");
    }

    [Fact]
    public async Task A_cancellation_before_the_stop_token_is_a_failure()
    {
        await using var session = await Start();
        CSharpScriptRun run = await session.StartScriptAsync(
            await Compile("throw new OperationCanceledException();"),
            new RunInput("one", "device"),
            Token
        );
        var failure = await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(run.Completion));
        failure.ScriptExceptionType.ShouldBe("System.OperationCanceledException");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stop_tells_a_run_that_stopped_from_one_that_needed_a_kill(bool cooperative)
    {
        var ready = Gate();
        string code = "Console.WriteLine(\"ready\"); await Task.Delay(-1" + (cooperative ? ", Stop);" : ");");
        CSharpScriptAssembly<ReaderGlobals> script = await CompileAs(ScriptEnvironments.Reader, code);
        await using var session = await Start(
            options: new()
            {
                Output = line =>
                {
                    if (line == "ready")
                        ready.TrySetResult();
                },
            }
        );
        CSharpScriptRun run = await session.StartScriptAsync(script, Token);
        await Wait.ForAsync(ready.Task);

        await Wait.ForAsync(run.StopAsync(cooperative ? null : TimeSpan.Zero));

        if (cooperative)
        {
            run.Completion.IsCanceled.ShouldBeTrue();
            await session.DisposeAsync();
            (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
        }
        else
        {
            await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => run.Completion);
            session.Exited.IsCompletedSuccessfully.ShouldBeTrue();
            (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.StopTimedOut);
        }
    }

    [Fact]
    public async Task A_stop_deadline_leaves_a_session_alone_once_its_run_has_ended()
    {
        string folder = Directory.CreateTempSubdirectory("script-stop").FullName;
        string endFile = Path.Combine(folder, "end");
        var stopWriting = Gate();
        var releaseStop = Gate();
        var clock = new ManualTime();
        // The file is the gate: this script ends without anything crossing the pipe that the test holds.
        CSharpScriptAssembly<ReaderGlobals> script = await CompileAs(
            ScriptEnvironments.Reader,
            $$"""while (!File.Exists(@"{{endFile}}")) await Task.Delay(5);"""
        );
        await using var session = await SessionConnection.OpenAsync<IAppSide, ISessionSide, Session>(
            new TestApp(),
            new CSharpScriptSessionOptions { TimeProvider = clock },
            Token,
            (output, input) =>
                new GatedTransport(
                    new FramedTransport(output, input),
                    write: async (message, _) =>
                    {
                        if (
                            message is
                            { Kind: RpcKind.Call, Method: SessionWire.ControlPrefix + nameof(IRunnerControl.StopAsync) }
                        )
                        {
                            stopWriting.TrySetResult();
                            await releaseStop.Task;
                        }
                    }
                )
        );
        try
        {
            CSharpScriptRun run = await session.StartScriptAsync(script, Token);
            Task stopping = run.StopAsync(TimeSpan.FromSeconds(2));
            await Wait.ForAsync(stopWriting.Task);
            await File.WriteAllTextAsync(endFile, "", Token);
            await Wait.ForAsync(run.Completion);

            clock.Advance(TimeSpan.FromSeconds(3));

            await Wait.ForAsync(stopping);
            releaseStop.SetResult();
            (await Wait.ForAsync(session.Remote.GetStatusAsync(Token))).ShouldContain("no calculation");
            await Wait.ForAsync(session.DisposeAsync().AsTask());
            (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
        }
        finally
        {
            releaseStop.TrySetResult();
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_globals_factory_that_throws_when_stopped_is_a_failure()
    {
        var waiting = Gate();
        await using var session = await StartStoppedFactorySession(waiting);
        CSharpScriptRun run = await session.StartScriptAsync(await CompileStoppedFactoryScript(), Token);
        await Wait.ForAsync(waiting.Task);

        await Wait.ForAsync(run.StopAsync());

        var failure = await Should.ThrowAsync<CSharpScriptException>(() => run.Completion);
        failure.ScriptExceptionType.ShouldBe("System.OperationCanceledException");
        (await Should.ThrowAsync<CSharpScriptException>(() => run.Startup)).ShouldBeSameAs(failure);
    }

    private async Task<CSharpScriptAssembly<ScriptTestGlobals>> CompileStoppedFactoryScript() =>
        (
            await _server.CompileAsync(new CSharpScriptEnvironment<ScriptTestGlobals>(), "", Token)
        ).Script.ShouldNotBeNull();

    /// <summary>A session whose globals factory says "factory waiting", then waits for the run's stop token.</summary>
    private static Task<CSharpScriptSession<ISessionSide, StoppedFactorySession>> StartStoppedFactorySession(
        TaskCompletionSource waiting
    ) =>
        CSharpScriptSession.StartAsync<IAppSide, ISessionSide, StoppedFactorySession>(
            new TestApp(),
            new CSharpScriptSessionOptions
            {
                Output = line =>
                {
                    if (line == "factory waiting")
                        waiting.TrySetResult();
                },
            },
            Token
        );

    [Fact]
    public async Task Startup_completes_while_the_script_runs_and_stays_so_after_a_kill()
    {
        CSharpScriptAssembly<ReaderGlobals> script = await CompileAs(
            ScriptEnvironments.Reader,
            "await Task.Delay(-1, Stop);"
        );
        await using var session = await Start();
        CSharpScriptRun run = await session.StartScriptAsync(script, Token);

        await Wait.ForAsync(run.Startup);
        run.Completion.IsCompleted.ShouldBeFalse();

        await Wait.ForAsync(session.KillAsync());
        await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => Wait.ForAsync(run.Completion));
        run.Startup.IsCompletedSuccessfully.ShouldBeTrue();
    }

    [Fact]
    public async Task The_end_of_a_run_settles_Startup_without_its_report()
    {
        await using var session = await StartWithoutStartReports();
        CSharpScriptRun run = await session.StartScriptAsync(
            await CompileAs(ScriptEnvironments.Reader, "throw new InvalidOperationException();"),
            Token
        );

        await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(run.Completion));

        run.Startup.IsCompletedSuccessfully.ShouldBeTrue();
    }

    [Fact]
    public async Task A_kill_before_the_app_learns_of_the_start_fails_Startup()
    {
        var ready = Gate();
        await using var session = await StartWithoutStartReports(line =>
        {
            if (line == "ready")
                ready.TrySetResult();
        });
        CSharpScriptRun run = await session.StartScriptAsync(
            await CompileAs(ScriptEnvironments.Reader, "Console.WriteLine(\"ready\"); await Task.Delay(-1, Stop);"),
            Token
        );
        await Wait.ForAsync(ready.Task);

        await Wait.ForAsync(session.KillAsync());

        await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => Wait.ForAsync(run.Startup));
        await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => run.Completion);
    }

    [Fact]
    public async Task A_kill_while_the_globals_factory_runs_fails_Startup()
    {
        var waiting = Gate();
        await using var session = await StartStoppedFactorySession(waiting);
        CSharpScriptRun run = await session.StartScriptAsync(await CompileStoppedFactoryScript(), Token);
        await Wait.ForAsync(waiting.Task);

        await Wait.ForAsync(session.KillAsync());

        var lost = await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => Wait.ForAsync(run.Startup));
        (await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => run.Completion)).ShouldBeSameAs(lost);
    }

    [Fact]
    public async Task The_session_object_ends_a_run_with_its_failures_and_adds_those_it_collected()
    {
        var ends = new List<string>();
        await using var session = await StartEndingSession(ends);
        CSharpScriptRun run = await session.StartScriptAsync(
            await CompileAs(
                new CSharpScriptEnvironment<EndingGlobals>(),
                """
                Fail("first check");
                ThrowOnDispose = true;
                throw new InvalidOperationException("script failed");
                """
            ),
            new RunInput("one", "device"),
            Token
        );

        await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(run.Completion));

        ends.ShouldBe(["failures: [script failed, dispose failed], stop requested: False, globals: disposed"]);
        run.Completion.Exception.ShouldNotBeNull()
            .InnerExceptions.Select(e => e.Message)
            .ShouldBe(["script failed", "dispose failed", "first check"]);
    }

    [Fact]
    public async Task A_failure_that_the_runs_end_throws_again_keeps_its_place_in_the_script()
    {
        await using var session = await StartEndingSession([]);
        CSharpScriptRun run = await session.StartScriptAsync(
            await CompileAs(
                new CSharpScriptEnvironment<EndingGlobals>(),
                """
                var x = 1;
                throw new InvalidOperationException("line two");
                """
            ),
            new RunInput("one", "rethrow"),
            Token
        );

        await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(run.Completion));

        IReadOnlyList<Exception> failures = run.Completion.Exception.ShouldNotBeNull().InnerExceptions;
        failures.Count.ShouldBe(2);
        ((CSharpScriptException)failures[0]).ScriptPosition.ShouldNotBeNull().Line.ShouldBe(2);
    }

    [Fact]
    public async Task An_empty_AggregateException_from_the_runs_end_fails_the_run()
    {
        await using var session = await StartEndingSession([]);
        CSharpScriptRun run = await session.StartScriptAsync(
            await CompileAs(new CSharpScriptEnvironment<EndingGlobals>(), ""),
            new RunInput("one", "empty"),
            Token
        );

        var failure = await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(run.Completion));

        failure.ScriptExceptionType.ShouldBe("System.AggregateException");
    }

    [Fact]
    public async Task A_run_whose_globals_factory_threw_still_ends_in_the_session_object()
    {
        var ends = new List<string>();
        await using var session = await StartEndingSession(ends);
        CSharpScriptRun run = await session.StartScriptAsync(
            await CompileAs(new CSharpScriptEnvironment<EndingGlobals>(), ""),
            new RunInput("one", "broken"),
            Token
        );

        var failure = await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(run.Completion));

        failure.Message.ShouldBe("no device");
        ends.ShouldBe(["failures: [no device], stop requested: False, globals: none"]);
    }

    [Fact]
    public async Task A_script_that_catches_its_stop_ends_normally_and_its_end_knows_of_the_stop()
    {
        var ends = new List<string>();
        var ready = Gate();
        await using var session = await StartEndingSession(
            ends,
            line =>
            {
                if (line == "ready")
                    ready.TrySetResult();
            }
        );
        CSharpScriptRun run = await session.StartScriptAsync(
            await CompileAs(
                new CSharpScriptEnvironment<EndingGlobals>(),
                """
                Console.WriteLine("ready");
                try { await Task.Delay(-1, Stop); } catch (OperationCanceledException) { }
                """
            ),
            new RunInput("one", "device"),
            Token
        );
        await Wait.ForAsync(ready.Task);

        await Wait.ForAsync(run.StopAsync());

        run.Completion.IsCompletedSuccessfully.ShouldBeTrue();
        ends.ShouldBe(["failures: [], stop requested: True, globals: disposed"]);
    }

    [Fact]
    public async Task A_run_without_input_ends_in_its_kinds_EndRunAsync_without_input()
    {
        var ends = new List<string>();
        await using var session = await StartEndingSession(ends);
        CSharpScriptRun run = await session.StartScriptAsync(
            await CompileAs(new CSharpScriptEnvironment<ScriptTestGlobals>(), ""),
            Token
        );

        await Wait.ForAsync(run.Completion);

        ends.ShouldBe(["failures: 0"]);
    }

    /// <summary>A session whose object tells the app how each run ended, into <paramref name="ends"/>.</summary>
    private static Task<CSharpScriptSession<ISessionSide, EndingSession>> StartEndingSession(
        List<string> ends,
        Action<string>? output = null
    ) =>
        CSharpScriptSession.StartAsync<IAppSide, ISessionSide, EndingSession>(
            new TestApp(notify: message =>
            {
                lock (ends)
                    ends.Add(message);
            }),
            new CSharpScriptSessionOptions { Output = output },
            Token
        );

    /// <summary>A session whose app never asks the runner whether a run started: only the run's end tells.</summary>
    private static Task<CSharpScriptSession<ISessionSide, Session>> StartWithoutStartReports(
        Action<string>? receive = null
    ) =>
        SessionConnection.OpenAsync<IAppSide, ISessionSide, Session>(
            new TestApp(),
            new CSharpScriptSessionOptions { Output = receive },
            Token,
            (output, input) =>
                new GatedTransport(
                    new FramedTransport(output, input),
                    drop: message =>
                        message
                            is {
                                Kind: RpcKind.Call,
                                Method: SessionWire.ControlPrefix + nameof(IRunnerControl.StartupAsync),
                            }
                )
        );

    [Fact]
    public async Task Disposing_reports_the_session_objects_failure_in_Exited_without_throwing()
    {
        await using var session = await Start();
        await session.DisposeAsync();
        CSharpScriptSessionExit exit = await session.Exited;
        exit.Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
        exit.ExitCode.ShouldBe(0);
        exit.DisposeException.ShouldBeNull();
        await Should.ThrowAsync<ObjectDisposedException>(async () =>
            await session.StartScriptAsync(await Compile(""), new RunInput("late", "device"), Token)
        );
        await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => session.Remote.GetStatusAsync(Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_session_whose_process_has_ended_says_so_to_new_calls_also_once_disposed(bool killFirst)
    {
        await using var session = await Start();
        if (killFirst)
            await Wait.ForAsync(session.KillAsync());

        await Wait.ForAsync(session.DisposeAsync().AsTask());

        var lost = await Should.ThrowAsync<CSharpScriptConnectionLostException>(() =>
            session.Remote.GetStatusAsync(Token)
        );
        lost.Message.ShouldBe("The process has ended.");
    }

    [Fact]
    public async Task Disposal_stops_runs_whose_start_has_not_returned()
    {
        CSharpScriptAssembly<ReaderGlobals> script = await CompileAs(
            ScriptEnvironments.Reader,
            "await Task.Delay(-1, Stop);"
        );
        await using var session = await Start();
        Task<CSharpScriptRun>[] starts =
        [
            .. Enumerable.Range(0, 4).Select(_ => session.StartScriptAsync(script, Token)),
        ];

        await Wait.ForAsync(session.DisposeAsync().AsTask());

        foreach (Task<CSharpScriptRun> start in starts)
            (await start).Completion.IsCanceled.ShouldBeTrue();
        (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
    }

    [Fact]
    public async Task A_disposal_that_times_out_leaves_no_failure_unobserved()
    {
        var last = new InvalidOperationException("The last failure that nothing observed.");
        var unobserved = new ConcurrentQueue<Exception>();
        EventHandler<UnobservedTaskExceptionEventArgs> report = (_, e) =>
        {
            foreach (Exception failure in e.Exception.InnerExceptions)
                unobserved.Enqueue(failure);
        };
        TaskScheduler.UnobservedTaskException += report;
        try
        {
            await using var session = await Start(options: new() { DisposeTimeout = TimeSpan.Zero });
            // It ignores its stop token, so the runner never answers the disposal.
            CSharpScriptRun run = await session.StartScriptAsync(
                await Compile("await Task.Delay(-1);"),
                new RunInput("one", "device"),
                Token
            );
            await Wait.ForAsync(session.DisposeAsync().AsTask());
            (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.DisposeTimedOut);
            await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => run.Completion);

            // Finalizers report the faults that nothing observed: once this one is reported, so is the session's.
            Abandon(last);
            await Wait.UntilAsync(() =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                return unobserved.Contains(last);
            });
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= report;
        }
        unobserved.ShouldNotContain(failure =>
            failure.StackTrace != null && failure.StackTrace.Contains("ShutdownAsync")
        );
    }

    [Fact]
    public async Task A_start_cancelled_while_the_runner_initializes_leaves_no_failure_unobserved()
    {
        var last = new InvalidOperationException("The last failure that nothing observed.");
        // The reason that the connection ends with, which the calls that fail for it carry.
        var endOfOutput = new IOException("The runner's output ended.");
        var unobserved = new ConcurrentQueue<Exception>();
        EventHandler<UnobservedTaskExceptionEventArgs> report = (_, e) =>
        {
            foreach (Exception failure in e.Exception.InnerExceptions)
                unobserved.Enqueue(failure);
        };
        TaskScheduler.UnobservedTaskException += report;
        try
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
            // The start's task isn't kept: through its cancellation, it would keep what it abandoned from being collected.
            await Should.ThrowAsync<OperationCanceledException>(() =>
                Wait.ForAsync(
                    SessionConnection.OpenAsync<IAppSide, ISessionSide, Session>(
                        new TestApp(),
                        new(),
                        cancel.Token,
                        (output, input) =>
                            new GatedTransport(
                                new FramedTransport(output, input),
                                read: message => message is null ? Task.FromException(endOfOutput) : Task.CompletedTask,
                                write: async (message, token) =>
                                {
                                    if (
                                        message.Method
                                        == SessionWire.ControlPrefix + nameof(IRunnerControl.InitializeAsync)
                                    )
                                    {
                                        await cancel.CancelAsync();
                                        await Task.Delay(Timeout.Infinite, token);
                                    }
                                }
                            )
                    )
                )
            );

            // Finalizers report the faults that nothing observed: once this one is reported, so is the start's.
            Abandon(last);
            await Wait.UntilAsync(() =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                return unobserved.Contains(last);
            });
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= report;
        }
        unobserved.ShouldNotContain(failure => failure.InnerException == endOfOutput);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Abandon(Exception failure) => _ = Task.FromException(failure);

    [Fact]
    public async Task Disposal_refuses_the_app_calls_in_progress_at_once_and_new_calls_on_Remote()
    {
        var entered = Gate();
        var cancelled = Gate();
        var release = Gate();
        var closed = Gate();
        var finishClose = Gate();
        long closeId = 0;
        var app = new TestApp(
            ask: async (_, token) =>
            {
                entered.TrySetResult();
                using CancellationTokenRegistration registration = token.Register(() => cancelled.TrySetResult());
                await release.Task;
                return "late";
            }
        );
        await using var session = await SessionConnection.OpenAsync<IAppSide, ISessionSide, Session>(
            app,
            new(),
            Token,
            (output, input) =>
                new GatedTransport(
                    new FramedTransport(output, input),
                    // The runner's answer to closing waits, and with it the disposal.
                    read: async message =>
                    {
                        if (message is { Kind: RpcKind.Result, Id: var id } && id == Interlocked.Read(ref closeId))
                        {
                            closed.TrySetResult();
                            await finishClose.Task;
                        }
                    },
                    write: (message, _) =>
                    {
                        if (
                            message is
                            {
                                Kind: RpcKind.Call,
                                Method: SessionWire.ControlPrefix + nameof(IRunnerControl.CloseAsync)
                            }
                        )
                            Interlocked.Exchange(ref closeId, message.Id);
                        return Task.CompletedTask;
                    }
                )
        );
        ISessionSide remote = session.Remote;
        CSharpScriptRun run = await session.StartScriptAsync(
            await Compile("""await AskAsync("waiting");"""),
            new RunInput("one", "device"),
            Token
        );
        await Wait.ForAsync(entered.Task);

        Task disposal = session.DisposeAsync().AsTask();
        try
        {
            await Wait.ForAsync(cancelled.Task);
            await Wait.ForAsync(closed.Task);
            await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => remote.GetStatusAsync(Token));
            session.Exited.IsCompleted.ShouldBeFalse();
            disposal.IsCompleted.ShouldBeFalse();

            finishClose.SetResult();
            await Wait.ForAsync(disposal);
            var failure = await Should.ThrowAsync<CSharpScriptException>(() => run.Completion);
            failure.ScriptExceptionType.ShouldBe(typeof(CSharpScriptConnectionLostException).FullName);
            failure.Message.ShouldBe("The session is closing.");
            (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
        }
        finally
        {
            finishClose.TrySetResult();
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task Disposal_waits_for_no_app_call_that_arrives_during_it_and_ignores_its_token()
    {
        var held = Gate();
        var dispatch = Gate();
        var entered = Gate();
        var cancelled = Gate();
        var release = Gate();
        var app = new TestApp(
            ask: async (_, token) =>
            {
                entered.TrySetResult();
                using CancellationTokenRegistration registration = token.Register(() => cancelled.TrySetResult());
                await release.Task;
                return "";
            }
        );
        CSharpScriptAssembly<ScriptGlobals> script = await Compile(
            """_ = AskAsync("late"); await Task.Delay(-1, Stop);"""
        );
        await using var session = await SessionConnection.OpenAsync<IAppSide, ISessionSide, Session>(
            app,
            new(),
            Token,
            (output, input) =>
                new GatedTransport(
                    new FramedTransport(output, input),
                    // The call reaches the app side only once disposal has begun.
                    read: async message =>
                    {
                        if (message is { Kind: RpcKind.Call, Method: nameof(IAppSide.AskAsync) })
                        {
                            held.TrySetResult();
                            await dispatch.Task;
                        }
                    }
                )
        );
        _ = session.StartScriptAsync(script, new RunInput("one", "device"), Token);
        await Wait.ForAsync(held.Task);

        Task disposal = session.DisposeAsync().AsTask();
        dispatch.SetResult();
        try
        {
            await Wait.ForAsync(entered.Task);
            await Wait.ForAsync(disposal);
            await Wait.ForAsync(cancelled.Task);
            (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task A_call_that_reaches_the_runner_after_admission_closed_is_refused()
    {
        var receiving = Gate();
        var release = Gate();
        var closing = Gate();
        CSharpScriptAssembly<ReaderGlobals> script = await CompileAs(
            ScriptEnvironments.Reader,
            """Stop.Register(() => Console.WriteLine("closing")); await SendAsync(1); await Task.Delay(-1, Stop);"""
        );
        using ServerProcess process = ServerProcess.Start(
            SessionConnection.StartInfo<IAppSide, ISessionSide, Session>(new()),
            line =>
            {
                if (line == "closing")
                    closing.TrySetResult();
            }
        );
        // The app's own gate would refuse the call first: this connection has none, like a call already on the wire.
        var rpc = new RpcConnection(
            new FramedTransport(process.Input, process.Output),
            failure => new CSharpScriptException(failure, null),
            RunFailure.Of,
            ownCancellationFails: true,
            () => Task.CompletedTask
        );
        IRunnerControl control = rpc.Proxy<IRunnerControl>(SessionWire.ControlPrefix);
        ISessionSide remote = rpc.Proxy<ISessionSide>();
        var app = new TestApp(
            receive: (_, _) =>
            {
                receiving.TrySetResult();
                return release.Task;
            }
        );
        rpc.AddTarget<IAppSide>(app);
        rpc.Start();
        (await Wait.ForAsync(control.InitializeAsync())).ShouldBeNull();
        await control.BeginAsync(
            new RunRequest(
                1,
                typeof(ReaderGlobals).AssemblyQualifiedName!,
                typeof(ValueTuple).AssemblyQualifiedName!,
                [],
                script.Image.Assembly,
                script.Image.EntryType,
                script.Image.EntryMethod
            )
        );
        await Wait.ForAsync(receiving.Task);

        Task<RunFailure?> close = control.CloseAsync();
        try
        {
            await Wait.ForAsync(closing.Task);
            await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => remote.GetStatusAsync(Token));
            close.IsCompleted.ShouldBeFalse();
        }
        finally
        {
            release.TrySetResult();
        }
        (await Wait.ForAsync(close)).ShouldBeNull();
    }

    [Fact]
    public async Task An_admitted_call_gets_its_whole_reply_while_the_session_is_disposed()
    {
        var replyWaiting = Gate();
        var readReply = Gate();
        CSharpScriptAssembly<ScriptGlobals> script = await Compile("SetCalculation(x => x + 1);");
        // More than a pipe holds, so that the runner can only finish writing the reply while the app reads it.
        double[] inputs = [.. Enumerable.Repeat(1.0, 200_000)];
        await using var session = await SessionConnection.OpenAsync<IAppSide, ISessionSide, Session>(
            new TestApp(),
            new(),
            Token,
            (output, input) =>
                new GatedTransport(
                    new FramedTransport(output, input),
                    read: async message =>
                    {
                        if (message is { Kind: RpcKind.Result, Id: var id } && id == s_gatedReply)
                        {
                            replyWaiting.TrySetResult();
                            await readReply.Task;
                        }
                    },
                    write: (message, _) =>
                    {
                        if (message is { Kind: RpcKind.Call, Method: nameof(ISessionSide.CalculateManyAsync) })
                            s_gatedReply = message.Id;
                        return Task.CompletedTask;
                    }
                )
        );
        CSharpScriptRun run = await session.StartScriptAsync(script, new RunInput("one", "device"), Token);
        await Wait.ForAsync(run.Completion);
        Task<double[]> call = session.Remote.CalculateManyAsync(inputs, Token);
        await Wait.ForAsync(replyWaiting.Task);

        Task disposal = session.DisposeAsync().AsTask();
        disposal.IsCompleted.ShouldBeFalse();
        readReply.SetResult();

        (await Wait.ForAsync(call)).Length.ShouldBe(inputs.Length);
        await Wait.ForAsync(disposal);
        (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
    }

    private static long s_gatedReply;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_kill_during_a_write_reports_connection_loss_after_Exited(bool endOfStreamFirst)
    {
        var writing = Gate();
        var endOfStream = Gate();
        var finishRead = Gate();
        await using var session = await SessionConnection.OpenAsync<IAppSide, ISessionSide, Session>(
            new TestApp(),
            new(),
            Token,
            (output, input) =>
                new GatedTransport(
                    new FramedTransport(output, input),
                    read: async message =>
                    {
                        if (message is null)
                        {
                            endOfStream.TrySetResult();
                            if (!endOfStreamFirst)
                                await finishRead.Task;
                        }
                    },
                    write: async (message, token) =>
                    {
                        if (message is { Kind: RpcKind.Call, Method: nameof(ISessionSide.GetStatusAsync) })
                        {
                            writing.TrySetResult();
                            await endOfStream.Task;
                            if (endOfStreamFirst)
                            {
                                var cancelled = Gate();
                                using CancellationTokenRegistration registration = token.Register(() =>
                                    cancelled.TrySetResult()
                                );
                                await cancelled.Task;
                            }
                            throw new IOException("The runner's pipe closed during the write.");
                        }
                    }
                )
        );
        Task call = session.Remote.GetStatusAsync(Token);
        await Wait.ForAsync(writing.Task);

        Task kill = session.KillAsync();
        try
        {
            var error = await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => Wait.ForAsync(call));
            if (!endOfStreamFirst)
                error.InnerException.ShouldBeOfType<IOException>();
            session.Exited.IsCompletedSuccessfully.ShouldBeTrue();
        }
        finally
        {
            finishRead.TrySetResult();
        }
        await Wait.ForAsync(kill);
        (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Killed);
    }

    [Fact]
    public async Task A_call_after_Exited_fails_as_lost_without_writing_its_arguments()
    {
        var endOfStream = Gate();
        var finishRead = Gate();
        int written = 0;
        await using var session = await SessionConnection.OpenAsync<IAppSide, ISessionSide, Session>(
            new TestApp(),
            new(),
            Token,
            (output, input) =>
                new GatedTransport(
                    new FramedTransport(output, input),
                    // The connection learns of the end only after the test's call.
                    read: async message =>
                    {
                        if (message is null)
                        {
                            endOfStream.TrySetResult();
                            await finishRead.Task;
                        }
                    },
                    write: (message, _) =>
                    {
                        if (message is { Kind: RpcKind.Call, Method: nameof(ISessionSide.CalculateManyAsync) })
                            Interlocked.Increment(ref written);
                        return Task.CompletedTask;
                    }
                )
        );
        Task kill = session.KillAsync();
        try
        {
            await Wait.ForAsync(session.Exited);
            await Wait.ForAsync(endOfStream.Task);

            await Should.ThrowAsync<CSharpScriptConnectionLostException>(() =>
                Wait.ForAsync(session.Remote.CalculateManyAsync([1.0], Token))
            );
            Volatile.Read(ref written).ShouldBe(0);
        }
        finally
        {
            finishRead.TrySetResult();
        }
        await Wait.ForAsync(kill);
    }

    [Fact]
    public async Task A_kill_cancels_an_app_call_that_was_already_on_the_pipe_without_waiting_for_it()
    {
        var buffered = Gate();
        var dispatch = Gate();
        var cancelled = Gate();
        var release = Gate();
        var app = new TestApp(
            ask: async (_, token) =>
            {
                using CancellationTokenRegistration registration = token.Register(() => cancelled.TrySetResult());
                await release.Task;
                return "";
            }
        );
        CSharpScriptAssembly<ScriptGlobals> script = await Compile("""await AskAsync("waiting");""");
        await using var session = await SessionConnection.OpenAsync<IAppSide, ISessionSide, Session>(
            app,
            new(),
            Token,
            (output, input) =>
                new GatedTransport(
                    new FramedTransport(output, input),
                    read: async message =>
                    {
                        if (message is { Kind: RpcKind.Call, Method: nameof(IAppSide.AskAsync) })
                        {
                            buffered.TrySetResult();
                            await dispatch.Task;
                        }
                    }
                )
        );
        Task<CSharpScriptRun> start = session.StartScriptAsync(script, new RunInput("one", "device"), Token);
        await Wait.ForAsync(buffered.Task);

        Task kill = session.KillAsync();
        try
        {
            await Wait.ForAsync(session.Exited);
            dispatch.TrySetResult();
            await Wait.ForAsync(cancelled.Task);
            await Wait.ForAsync(kill);
        }
        finally
        {
            dispatch.TrySetResult();
            release.TrySetResult();
        }
        await Should.ThrowAsync<CSharpScriptConnectionLostException>(async () => await (await start).Completion);
    }

    [Fact]
    public async Task A_kill_during_disposal_is_the_reason_and_cuts_it_short()
    {
        var entered = Gate();
        var cancelled = Gate();
        var app = new TestApp(
            ask: async (_, token) =>
            {
                entered.TrySetResult();
                using CancellationTokenRegistration registration = token.Register(() => cancelled.TrySetResult());
                await cancelled.Task;
                return "";
            }
        );
        // It ignores the refusal of its call and its stop token, so disposing can't get past this run.
        CSharpScriptAssembly<ScriptGlobals> script = await Compile(
            """try { await AskAsync("waiting"); } catch (Exception) { } await Task.Delay(-1);"""
        );
        await using var session = await Start(app);
        CSharpScriptRun run = await session.StartScriptAsync(script, new RunInput("one", "device"), Token);
        await Wait.ForAsync(entered.Task);
        Task disposal = session.DisposeAsync().AsTask();
        disposal.IsCompleted.ShouldBeFalse();

        await Wait.ForAsync(session.KillAsync());

        await Wait.ForAsync(disposal);
        (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Killed);
        await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => Wait.ForAsync(run.Completion));
    }

    [Fact]
    public async Task A_kill_finishes_even_if_an_app_calls_cancellation_callback_throws()
    {
        var ready = Gate();
        var app = new TestApp(
            ask: async (_, token) =>
            {
                var cancelled = Gate();
                using CancellationTokenRegistration registration = token.Register(() =>
                {
                    cancelled.SetResult();
                    throw new FormatException();
                });
                ready.SetResult();
                await cancelled.Task;
                return "";
            }
        );
        CSharpScriptAssembly<ScriptGlobals> script = await Compile("""await AskAsync("waiting");""");
        await using var session = await Start(app);
        ISessionSide remote = session.Remote;
        CSharpScriptRun run = await session.StartScriptAsync(script, new RunInput("one", "device"), Token);
        await Wait.ForAsync(ready.Task);

        await Wait.ForAsync(session.KillAsync());

        await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => Wait.ForAsync(run.Completion));
        await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => remote.GetStatusAsync(Token));
        (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Killed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_app_calls_cancellation_callback_may_wait_for_the_end_of_the_session(bool dispose)
    {
        var asked = Gate();
        var waiting = Gate();
        var release = Gate();
        var started = new TaskCompletionSource<CSharpScriptSession<ISessionSide, Session>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var app = new TestApp(
            ask: (_, token) =>
            {
                var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                token.Register(() =>
                {
                    answer.SetResult("cancelled");
                    // The call has returned; its callback goes on to wait for the end that cancelled it.
                    Task end = End(started.Task.Result);
                    waiting.TrySetResult();
                    Task.WaitAny(end, release.Task);
                });
                asked.TrySetResult();
                return answer.Task;
            }
        );
        await using var session = await Start(app);
        started.SetResult(session);
        await session.StartScriptAsync(
            await Compile("""await AskAsync("waiting");"""),
            new RunInput("one", "device"),
            Token
        );
        await Wait.ForAsync(asked.Task);

        try
        {
            Task end = End(session);
            await Wait.ForAsync(waiting.Task);
            await Wait.ForAsync(end);
        }
        finally
        {
            release.TrySetResult();
        }
        (await session.Exited).Reason.ShouldBe(
            dispose ? CSharpScriptSessionExitReason.Disposed : CSharpScriptSessionExitReason.Killed
        );

        Task End(CSharpScriptSession<ISessionSide, Session> ending) =>
            dispose ? ending.DisposeAsync().AsTask() : ending.KillAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_app_side_method_may_await_the_end_of_its_own_session(bool dispose)
    {
        var returned = Gate();
        var started = new TaskCompletionSource<CSharpScriptSession<ISessionSide, Session>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var app = new TestApp(
            ask: async (_, _) =>
            {
                CSharpScriptSession<ISessionSide, Session> own = await started.Task;
                await (dispose ? own.DisposeAsync().AsTask() : own.KillAsync());
                returned.SetResult();
                return "";
            }
        );
        // Not disposed here: the app side ends it, and a session that can't end would hang the test.
        var session = await Start(app);
        started.SetResult(session);
        await session.StartScriptAsync(
            await Compile("""await AskAsync("end the session");"""),
            new RunInput("one", "device"),
            Token
        );

        await Wait.ForAsync(returned.Task);

        (await session.Exited).Reason.ShouldBe(
            dispose ? CSharpScriptSessionExitReason.Disposed : CSharpScriptSessionExitReason.Killed
        );
    }

    [Fact]
    public async Task An_app_side_method_may_start_the_disposal_of_its_session_and_keep_working()
    {
        var disposing = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = Gate();
        var returned = Gate();
        var started = new TaskCompletionSource<CSharpScriptSession<ISessionSide, Session>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var app = new TestApp(
            ask: async (_, _) =>
            {
                CSharpScriptSession<ISessionSide, Session> own = await started.Task;
                disposing.SetResult(Task.Run(() => own.DisposeAsync().AsTask()));
                await release.Task;
                returned.SetResult();
                return "saved";
            }
        );
        await using var session = await Start(app);
        started.SetResult(session);
        CSharpScriptRun run = await session.StartScriptAsync(
            await Compile("""await AskAsync("save");"""),
            new RunInput("one", "device"),
            Token
        );

        try
        {
            await Wait.ForAsync(await Wait.ForAsync(disposing.Task));
            (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
            var failure = await Should.ThrowAsync<CSharpScriptException>(() => run.Completion);
            failure.ScriptExceptionType.ShouldBe(typeof(CSharpScriptConnectionLostException).FullName);
        }
        finally
        {
            release.TrySetResult();
        }
        await Wait.ForAsync(returned.Task);
    }

    [Fact]
    public async Task Disposal_from_another_sessions_callback_ends_without_waiting_for_that_callback()
    {
        var sessionA = new TaskCompletionSource<CSharpScriptSession<ISessionSide, Session>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var disposingA = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseB = Gate();
        CSharpScriptAssembly<ScriptGlobals> ask = await Compile("""await AskAsync("question");""");
        await using var b = await Start(
            new TestApp(
                ask: async (_, _) =>
                {
                    disposingA.SetResult((await sessionA.Task).DisposeAsync().AsTask());
                    await releaseB.Task;
                    return "B";
                }
            )
        );
        await using var a = await Start(
            new TestApp(
                ask: async (_, _) =>
                {
                    CSharpScriptRun inB = await b.StartScriptAsync(ask, new RunInput("B", "device"));
                    await inB.Completion;
                    return "A";
                }
            )
        );
        sessionA.SetResult(a);
        CSharpScriptRun runA = await a.StartScriptAsync(ask, new RunInput("A", "device"), Token);

        try
        {
            Task disposal = await Wait.ForAsync(disposingA.Task);
            (await Wait.ForAsync(a.Exited)).Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
            await Wait.ForAsync(disposal);
            var failure = await Should.ThrowAsync<CSharpScriptException>(() => runA.Completion);
            failure.ScriptExceptionType.ShouldBe(typeof(CSharpScriptConnectionLostException).FullName);
        }
        finally
        {
            releaseB.TrySetResult();
        }
    }

    [Fact]
    public async Task Disposal_lets_a_caller_cancel_a_call_that_is_still_outstanding()
    {
        var request = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gotReply = Gate();
        var release = Gate();
        var cancelled = Gate();
        await using var session = await SessionConnection.OpenAsync<IAppSide, ISessionSide, Session>(
            new TestApp(),
            new(),
            Token,
            (output, input) =>
                new GatedTransport(
                    new FramedTransport(output, input),
                    read: async message =>
                    {
                        if (
                            message is { Kind: RpcKind.Result }
                            && request.Task.IsCompletedSuccessfully
                            && message.Id == await request.Task
                        )
                        {
                            gotReply.TrySetResult();
                            await release.Task;
                        }
                    },
                    write: (message, _) =>
                    {
                        if (message is { Kind: RpcKind.Call, Method: nameof(ISessionSide.GetStatusAsync) })
                            request.TrySetResult(message.Id);
                        if (message is { Kind: RpcKind.Cancel })
                            cancelled.TrySetResult();
                        return Task.CompletedTask;
                    }
                )
        );
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<string> call = session.Remote.GetStatusAsync(caller.Token);
        await Wait.ForAsync(gotReply.Task);

        Task disposal = session.DisposeAsync().AsTask();
        try
        {
            await caller.CancelAsync();
            await Wait.ForAsync(cancelled.Task);
        }
        finally
        {
            release.TrySetResult();
        }
        try
        {
            await call;
        }
        catch (OperationCanceledException) when (caller.IsCancellationRequested) { }

        await Wait.ForAsync(disposal);
        (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
    }

    [Fact]
    public async Task An_app_side_that_cancels_by_itself_reaches_the_script_as_a_failure()
    {
        var app = new TestApp(ask: (_, _) => Task.FromCanceled<string>(new CancellationToken(canceled: true)));
        await using var session = await Start(app);
        CSharpScriptRun run = await session.StartScriptAsync(
            await Compile("""await AskAsync("wait");"""),
            new RunInput("one", "device"),
            Token
        );
        var failure = await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(run.Completion));
        failure.ScriptExceptionType.ShouldBe(typeof(ScriptBridgeException).FullName);
    }

    [Fact]
    public async Task A_blocked_output_callback_does_not_hold_up_Exited()
    {
        var entered = Gate();
        var release = Gate();
        var delivered = Gate();
        CSharpScriptAssembly<ReaderGlobals> script = await CompileAs(
            ScriptEnvironments.Reader,
            """Console.WriteLine("first"); Console.WriteLine("last");"""
        );
        await using var session = await Start(
            options: new()
            {
                Output = line =>
                {
                    if (line == "first")
                    {
                        entered.TrySetResult();
                        release.Task.GetAwaiter().GetResult();
                    }
                    if (line == "last")
                        delivered.TrySetResult();
                },
            }
        );
        try
        {
            CSharpScriptRun run = await session.StartScriptAsync(script, Token);
            await Wait.ForAsync(entered.Task);
            await Wait.ForAsync(run.Completion);
            await Wait.ForAsync(session.DisposeAsync().AsTask());
            CSharpScriptSessionExit exit = await session.Exited;
            exit.Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
            exit.StandardError.ShouldContain("last");
            delivered.Task.IsCompleted.ShouldBeFalse();
        }
        finally
        {
            release.TrySetResult();
        }
        await Wait.ForAsync(delivered.Task);
    }

    [Fact]
    public async Task A_child_without_redirects_prints_into_Output_and_reads_an_empty_input()
    {
        var lines = new LineLog();
        string shell = OperatingSystem.IsWindows()
            ? """Process.Start("cmd.exe", "/c findstr x & echo child-out & echo child-err 1>&2")"""
            : """Process.Start("sh", ["-c", "cat; echo child-out; echo child-err >&2"])""";
        CSharpScriptAssembly<ReaderGlobals> script = await CompileAs(
            ScriptEnvironments.Reader,
            $"""
            var child = System.Diagnostics.{shell}!;
            await child.WaitForExitAsync(Stop);
            Console.WriteLine($"exit {'{'}child.ExitCode{'}'}");
            """
        );
        await using var session = await Start(options: new() { Output = lines.Add });
        CSharpScriptRun run = await session.StartScriptAsync(script, Token);

        await Wait.ForAsync(run.Completion);

        await lines.WaitForAsync("exit 0");
        await lines.WaitForAsync("child-out");
        await lines.WaitForAsync("child-err");
    }

    [Fact]
    public async Task Native_code_writing_to_descriptor_1_reaches_Output_and_leaves_the_connection_alone()
    {
        var lines = new LineLog();
        CSharpScriptAssembly<ReaderGlobals> script = await CompileAs(
            ScriptEnvironments.Reader,
            """
            byte[] text = System.Text.Encoding.ASCII.GetBytes("from-native-code\n");
            if (OperatingSystem.IsWindows())
                Native._write(1, text, (uint)text.Length);
            else
                Native.write(1, text, (nuint)text.Length);

            static class Native
            {
                [System.Runtime.InteropServices.DllImport("ucrtbase")]
                public static extern int _write(int descriptor, byte[] buffer, uint count);

                [System.Runtime.InteropServices.DllImport("libc")]
                public static extern nint write(int descriptor, byte[] buffer, nuint count);
            }
            """
        );
        await using var session = await Start(options: new() { Output = lines.Add });
        CSharpScriptRun run = await session.StartScriptAsync(script, Token);

        await Wait.ForAsync(run.Completion);

        await lines.WaitForAsync("from-native-code");
        (await Wait.ForAsync(session.Remote.GetStatusAsync(Token))).ShouldContain("no calculation");
    }

    [Fact]
    public async Task A_child_inherits_no_descriptor_of_the_connection()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Reads the descriptors from /proc.");
        var lines = new LineLog();
        CSharpScriptAssembly<ReaderGlobals> script = await CompileAs(
            ScriptEnvironments.Reader,
            """
            var child = System.Diagnostics.Process.Start("ls", ["-C", "-w", "200", "/proc/self/fd"])!;
            await child.WaitForExitAsync(Stop);
            """
        );
        await using var session = await Start(options: new() { Output = lines.Add });
        CSharpScriptRun run = await session.StartScriptAsync(script, Token);

        await Wait.ForAsync(run.Completion);

        string descriptors = await lines.WaitForMatchAsync(line => line.StartsWith('0'));
        // What any child of this process gets: the standard streams, the folder ls reads, and what the test run left open.
        using var baseline = Process.Start(
            new ProcessStartInfo("ls", ["-C", "-w", "200", "/proc/self/fd"]) { RedirectStandardOutput = true }
        )!;
        string inherited = await baseline.StandardOutput.ReadToEndAsync(Token);
        descriptors
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .ShouldBeSubsetOf(inherited.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task A_surviving_child_with_one_redirected_stream_does_not_delay_Exited()
    {
        var pid = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        // It redirects standard output only, so it holds the log pipe through standard error for all its life. It
        // writes nothing, as a write to its standard output would fail once the runner is gone, and end it.
        string command = OperatingSystem.IsWindows()
            ? """new("cmd", "/c ping -n 600 127.0.0.1 >nul")"""
            : """new("sleep", "600")""";
        CSharpScriptAssembly<ReaderGlobals> script = await CompileAs(
            ScriptEnvironments.Reader,
            $$"""
            System.Diagnostics.ProcessStartInfo info = {{command}};
            info.RedirectStandardOutput = true;
            Console.WriteLine("pid " + System.Diagnostics.Process.Start(info)!.Id);
            """
        );
        var clock = new ManualTime();
        await using var session = await Start(
            options: new()
            {
                StandardErrorClock = clock,
                Output = line =>
                {
                    if (line.StartsWith("pid ", StringComparison.Ordinal))
                        pid.TrySetResult(int.Parse(line[4..], System.Globalization.CultureInfo.InvariantCulture));
                },
            }
        );
        CSharpScriptRun run = await session.StartScriptAsync(script, Token);
        using Process child = Process.GetProcessById(await Wait.ForAsync(pid.Task));
        try
        {
            await Wait.ForAsync(run.Completion);
            Task disposing = session.DisposeAsync().AsTask();
            // The runner has exited, and the end of the log pipe that the child holds is awaited for 200 ms.
            await Wait.UntilAsync(() => clock.UntilNextTimer == TimeSpan.FromMilliseconds(200));
            session.Exited.IsCompleted.ShouldBeFalse();

            clock.Advance(TimeSpan.FromMilliseconds(200));

            await Wait.ForAsync(disposing);
            (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
            child.HasExited.ShouldBeFalse();
        }
        finally
        {
            child.Kill(entireProcessTree: true);
        }
    }

    [Fact]
    public async Task A_failure_before_the_runner_is_initialized_reports_its_standard_error()
    {
        // The runtime can't set up its heap, so it fails before any code of the runner runs.
        var failure = await Should.ThrowAsync<InvalidOperationException>(() =>
            Start(
                options: new()
                {
                    EnvironmentVariables = new Dictionary<string, string?> { ["DOTNET_GCHeapHardLimit"] = "1" },
                }
            )
        );
        failure.Message.ShouldContain("did not answer");
        failure.Message.ShouldContain("CoreCLR", Case.Insensitive);
    }

    [Fact]
    public async Task A_runtime_crash_report_reaches_the_tail_of_Exited_with_its_message()
    {
        // The report starts with the message, above the exception's trace with one line per frame: a stack this deep
        // needs a long tail. The runtime folds repeated frames of its own trace, but not of an exception's.
        CSharpScriptAssembly<ReaderGlobals> script = await CompileAs(
            ScriptEnvironments.Reader,
            """
            int Deep(int depth) => depth == 0 ? throw new InvalidOperationException("deep") : 1 + Deep(depth - 1);
            try { Deep(40); } catch (Exception e) { Environment.FailFast("the-crash-message", e); }
            """
        );
        await using var session = await Start();

        // The crash can come before the runner confirms the start, which then fails as any call does.
        await Should.ThrowAsync<CSharpScriptConnectionLostException>(async () =>
        {
            CSharpScriptRun run = await session.StartScriptAsync(script, Token);
            await Wait.ForAsync(run.Completion);
        });

        session.Exited.IsCompletedSuccessfully.ShouldBeTrue();
        CSharpScriptSessionExit exit = await session.Exited;
        exit.Reason.ShouldBe(CSharpScriptSessionExitReason.Crashed);
        exit.StandardError.ShouldContain("the-crash-message");
        exit.StandardError.Split('\n').Length.ShouldBeGreaterThan(40);
    }

    [Fact]
    public async Task Use_case_06_runs_a_saved_script_and_reports_each_failure()
    {
        string folder = Directory.CreateTempSubdirectory("script-session").FullName;
        try
        {
            var log = new ListLogger();
            var saved = new SavedScripts(_server, log);
            string good = Path.Combine(folder, "good.csx");
            await File.WriteAllTextAsync(good, """await SendAsync(1); await SendAsync(2);""", Token);
            string broken = Path.Combine(folder, "broken.csx");
            await File.WriteAllTextAsync(broken, "Missing();", Token);
            string failing = Path.Combine(folder, "failing.csx");
            await File.WriteAllTextAsync(failing, """throw new FormatException("no");""", Token);

            (await saved.RunAsync(good, Token)).ShouldBeTrue();
            (await saved.RunAsync(broken, Token)).ShouldBeFalse();
            (await saved.RunAsync(failing, Token)).ShouldBeFalse();

            log.Lines.ShouldContain(line => line.Contains("good: ", StringComparison.Ordinal));
            log.Lines.ShouldContain(line =>
                line.Contains("CS0103", StringComparison.Ordinal) || line.Contains("Missing", StringComparison.Ordinal)
            );
            log.Lines.ShouldContain(line => line.Contains("System.FormatException: no", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Use_case_07_app_to_script()
    {
        var log = new LineLog();
        await new AppToScript(_server).RunAsync(log.Add, Token);
        await log.WaitForAsync("3 -> 9");
        await log.WaitForAsync("1024 results, the last 1046529");
        await log.WaitForAsync("demo: calculation set");
    }

    [Fact]
    public async Task Use_case_07_script_to_app()
    {
        var messages = new LineLog();
        long values = 0;
        var clock = new ManualTime();
        Task running = new ScriptToApp(_server, clock).RunAsync(
            (_, _) => Task.FromResult("yes"),
            (runId, message) => messages.Add($"{runId}: {message}"),
            (runId, batch) =>
            {
                if (runId == "streaming")
                    Interlocked.Add(ref values, batch.Length);
            },
            Token
        );
        await messages.WaitForAsync("asking: The answer was yes.");
        await messages.WaitForAsync("ticking: tick 0");

        // The app's three seconds, which start once the ticking run has started, pass: it stops the run.
        await Wait.UntilAsync(() => clock.UntilNextTimer == TimeSpan.FromSeconds(3));
        clock.Advance(TimeSpan.FromSeconds(3));

        await Wait.ForAsync(running);
        values.ShouldBe(1_000_000);
    }

    [Fact]
    public async Task Use_case_07_script_to_script()
    {
        var received = Gate();
        var clock = new ManualTime();
        Task running = new ScriptToScript(_server, clock).RunAsync(
            (runId, values) =>
            {
                if (runId == "reader" && values.Length > 0)
                    received.TrySetResult();
            },
            TimeSpan.FromSeconds(1),
            Token
        );
        await Wait.ForAsync(received.Task);

        // The duration, which starts once both runs have started, passes: the app stops both.
        await Wait.UntilAsync(() => clock.UntilNextTimer == TimeSpan.FromSeconds(1));
        clock.Advance(TimeSpan.FromSeconds(1));

        await Wait.ForAsync(running);
    }

    [Fact]
    public async Task Use_case_08_reports_a_failure_and_a_kill_and_a_crash()
    {
        var reports = new LineLog();
        await using CSharpScriptSession<ISessionSide, Session> session = await Scripting.StartSessionAsync(
            new AppSide((_, _) => Task.FromResult("")),
            Token
        );
        var guarded = new GuardedRuns(session, reports.Add);

        await guarded.RunAsync(
            await Compile("""throw new FormatException("from the script");"""),
            new RunInput("failing", "none"),
            Token
        );
        await reports.WaitForMatchAsync(line =>
            line.StartsWith("The script failed: System.FormatException", StringComparison.Ordinal)
        );

        using var stop = new CancellationTokenSource();
        Task ignoring = guarded.RunAsync(
            await Compile("""await AskAsync("ready"); await Task.Delay(-1);"""),
            new RunInput("ignoring", "none"),
            stop.Token
        );
        await stop.CancelAsync();
        await Wait.ForAsync(ignoring);
        await reports.WaitForMatchAsync(line =>
            line.Contains("StopTimedOut", StringComparison.Ordinal) || line == "Stopped."
        );

        // A session that has ended reports that, also for a run started afterwards.
        await guarded.RunAsync(await Compile("Environment.Exit(3);"), new RunInput("crash", "none"), Token);
        await reports.WaitForMatchAsync(line => line.StartsWith("The session ended", StringComparison.Ordinal));
    }

    /// <summary>The lines of a session's output, which arrive on another thread.</summary>
    private sealed class LineLog
    {
        private readonly List<string> _lines = [];

        public void Add(string line)
        {
            lock (_lines)
                _lines.Add(line);
        }

        public Task WaitForAsync(string text) => WaitForMatchAsync(line => line.Trim() == text);

        public async Task<string> WaitForMatchAsync(Func<string, bool> match)
        {
            string? found = null;
            await Wait.UntilAsync(() =>
            {
                lock (_lines)
                    found = _lines.Find(l => match(l));
                return found is not null;
            });
            return found!;
        }
    }

    private sealed class ListLogger : ILogger
    {
        private readonly List<string> _lines = [];

        public IReadOnlyList<string> Lines
        {
            get
            {
                lock (_lines)
                    return [.. _lines];
            }
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            lock (_lines)
                _lines.Add(formatter(state, exception));
        }
    }

    private sealed class TestApp(
        Func<string, CancellationToken, Task<string>>? ask = null,
        Action<string>? notify = null,
        Func<string, double[], Task>? receive = null
    ) : IAppSide
    {
        private readonly Func<string, CancellationToken, Task<string>>? _ask = ask;
        private readonly Action<string>? _notify = notify;
        private readonly Func<string, double[], Task>? _receive = receive;

        public Task<string> AskAsync(string question, CancellationToken cancellationToken) =>
            _ask?.Invoke(question, cancellationToken) ?? Task.FromResult(question);

        public Task NotifyAsync(string runId, string message, CancellationToken cancellationToken)
        {
            _notify?.Invoke(message);
            return Task.CompletedTask;
        }

        public Task ReceiveAsync(string runId, double[] values, CancellationToken cancellationToken) =>
            _receive?.Invoke(runId, values) ?? Task.CompletedTask;
    }
}

/// <summary>An app side whose shape the connection can't read: no generator wrote one.</summary>
internal interface IUnreadableApp : IScriptBridge<IUnreadableApp>
{
    static ITypeShape<IUnreadableApp> IShapeable<IUnreadableApp>.GetTypeShape() =>
        throw new NotSupportedException("The bridge has no shape.");

    static IUnreadableApp IScriptBridge<IUnreadableApp>.CreateProxy(IScriptBridgeChannel channel) =>
        throw new NotSupportedException("The bridge has no proxy.");
}
