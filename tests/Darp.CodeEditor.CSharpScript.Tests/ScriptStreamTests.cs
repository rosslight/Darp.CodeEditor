using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Darp.CodeEditor.CSharpScript.Runner;
using ScriptTests.Api;

namespace Darp.CodeEditor.CSharpScript.Tests;

/// <summary>Streams between the app and a real runner process, in both directions.</summary>
[Collection(ScriptServerFixture.Collection)]
public sealed class ScriptStreamTests
{
    private readonly CSharpScriptServer _server;

    public ScriptStreamTests(ScriptServerFixture fixture)
    {
        Assert.SkipUnless(ScriptServerFixture.HasServer, "This app has no C# helpers next to it.");
        _server = fixture.Server;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Task<CSharpScriptSession<IStreamSession, StreamSession>> Start(
        App app,
        Action<string>? output = null
    ) =>
        CSharpScriptSession.StartAsync<IStreamApp, IStreamSession, StreamSession>(
            app,
            new() { Output = output },
            Token
        );

    private async Task<CSharpScriptRun> Run(CSharpScriptSession<IStreamSession, StreamSession> session, string code)
    {
        CSharpScriptCompilation<StreamGlobals> compilation = await _server.CompileAsync(
            new CSharpScriptEnvironment<StreamGlobals>(),
            code,
            Token
        );
        return await session.StartScriptAsync(
            compilation.Script.ShouldNotBeNull(string.Join("; ", compilation.Diagnostics.Select(d => d.Message))),
            Token
        );
    }

    [Fact]
    public async Task A_script_reads_every_item_of_the_app_in_order()
    {
        var app = new App(count: 1000);
        await using var session = await Start(app);

        CSharpScriptRun run = await Run(
            session,
            """
            int next = 0;
            await foreach (string item in ReadAsync(7))
            {
                if (item != $"7: {next++}")
                    throw new InvalidOperationException($"{item} arrived as item {next - 1}.");
            }
            if (next != 1000)
                throw new InvalidOperationException($"{next} items arrived.");
            """
        );

        await Wait.ForAsync(run.Completion);
    }

    [Fact]
    public async Task A_script_that_leaves_a_stream_ends_its_source_in_the_app()
    {
        var app = new App(count: 1, waits: true);
        await using var session = await Start(app);

        CSharpScriptRun run = await Run(session, "await foreach (string item in ReadAsync(7)) break;");

        await Wait.ForAsync(run.Completion);
        app.Ended.Task.IsCompleted.ShouldBeTrue();
    }

    [Fact]
    public async Task A_stopped_run_ends_its_stream()
    {
        var app = new App(count: 1, waits: true);
        await using var session = await Start(app);
        CSharpScriptRun run = await Run(session, "await foreach (string item in ReadAsync(7)) { }");
        await Wait.ForAsync(app.Waiting.Task);

        await Wait.ForAsync(run.StopAsync());

        run.Completion.IsCanceled.ShouldBeTrue();
        app.Ended.Task.IsCompleted.ShouldBeTrue();
    }

    [Fact]
    public async Task A_failure_of_the_app_reaches_the_script_after_the_items_before_it()
    {
        var app = new App(count: 3, failure: new FormatException("The port failed."));
        await using var session = await Start(app);

        CSharpScriptRun run = await Run(
            session,
            """
            int items = 0;
            try
            {
                await foreach (string item in ReadAsync(7))
                    items++;
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"{e.GetType().Name} after {items}: {e.Message}");
            }
            """
        );

        var failure = await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(run.Completion));
        failure.Message.ShouldBe("ScriptBridgeException after 3: The port failed.");
    }

    [Fact]
    public async Task The_app_reads_a_stream_of_the_session_object_and_leaves_it()
    {
        var lines = new ConcurrentQueue<string>();
        await using var session = await Start(new App(), lines.Enqueue);
        var numbers = new List<int>();

        await foreach (int number in session.Remote.CountAsync(1, Token))
        {
            numbers.Add(number);
            if (number == 5)
                break;
        }

        numbers.ShouldBe([1, 2, 3, 4, 5]);
        await Wait.UntilAsync(() => lines.Contains("The count has ended."));
    }

    [Fact]
    public async Task Disposal_ends_a_stream_that_the_app_reads_as_lost()
    {
        CSharpScriptSession<IStreamSession, StreamSession> session = await Start(new App());
        await using IAsyncEnumerator<int> numbers = session.Remote.CountAsync(1, Token).GetAsyncEnumerator(Token);
        (await Wait.ForAsync(numbers.MoveNextAsync().AsTask())).ShouldBeTrue();

        await Wait.ForAsync(session.DisposeAsync().AsTask());

        (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
        await Should.ThrowAsync<CSharpScriptConnectionLostException>(async () =>
        {
            while (await Wait.ForAsync(numbers.MoveNextAsync().AsTask())) { }
        });
    }

    [Fact]
    public async Task Disposal_ends_the_runs_before_the_streams()
    {
        CSharpScriptSession<IStreamSession, StreamSession> session = await Start(new App());
        CSharpScriptRun run = await Run(session, "await EndOnceMoreAreCountedAsync();");
        await Wait.ForAsync(run.Startup);
        Task reading = ReadAsync();

        await Wait.ForAsync(session.DisposeAsync().AsTask());

        // The run ends only once the stream has gone on after the stop: a stream that ended first would hold it forever.
        (await session.Exited).Reason.ShouldBe(CSharpScriptSessionExitReason.Disposed);
        await Wait.ForAsync(run.Completion);
        await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => Wait.ForAsync(reading));

        async Task ReadAsync()
        {
            await foreach (int _ in session.Remote.CountAsync(1, Token)) { }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_end_of_the_session_ends_a_source_in_the_app(bool kill)
    {
        var app = new App(count: 1, waits: true);
        CSharpScriptSession<IStreamSession, StreamSession> session = await Start(app);
        Task reading = session.Remote.ReadToEndAsync(7, Token);
        await Wait.ForAsync(app.Waiting.Task);

        await Wait.ForAsync(kill ? session.KillAsync() : session.DisposeAsync().AsTask());

        await Wait.ForAsync(app.Ended.Task);
        (await session.Exited).Reason.ShouldBe(
            kill ? CSharpScriptSessionExitReason.Killed : CSharpScriptSessionExitReason.Disposed
        );
        // A disposed session still answers the call, whose stream was refused; a killed one can't.
        if (kill)
            await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => Wait.ForAsync(reading));
        else
            (await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(reading))).ScriptExceptionType.ShouldBe(
                typeof(CSharpScriptConnectionLostException).FullName
            );
    }

    /// <summary>An app whose ports have items ready, and then end, fail or wait for their token.</summary>
    private sealed class App : IStreamApp
    {
        private readonly int _count;
        private readonly bool _waits;
        private readonly Exception? _failure;

        public App(int count = 0, bool waits = false, Exception? failure = null)
        {
            _count = count;
            _waits = waits;
            _failure = failure;
        }

        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async IAsyncEnumerable<string> ReadAsync(
            int port,
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            try
            {
                for (int i = 0; i < _count; i++)
                    yield return $"{port}: {i}";
                if (_failure is not null)
                    throw _failure;
                if (_waits)
                {
                    Waiting.TrySetResult();
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
            }
            finally
            {
                Ended.TrySetResult();
            }
        }
    }
}
