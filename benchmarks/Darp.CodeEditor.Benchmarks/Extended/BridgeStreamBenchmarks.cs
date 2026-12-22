#if !BENCHMARK_BASELINE
using System.Threading.Channels;
using BenchmarkDotNet.Attributes;
using Darp.CodeEditor.Benchmarks.ScriptApi;
using Darp.CodeEditor.CSharpScript.Runner;

namespace Darp.CodeEditor.Benchmarks;

/// <summary>
/// Messages of 128 bytes from the app to a reader in a real runner process, read as a stream, in batches by calls and
/// one by one. Every way reads the same bounded queue. A case lasts until the reader has told the app that the last
/// message arrived, which costs each way the same.
/// </summary>
[NotInBaseline]
public class BridgeStreamBenchmarks
{
    private const int SustainedMessages = 10_000;
    private static readonly string s_message = new('.', 128);
    private static readonly string s_last = s_message[1..].Insert(0, MessageSession.LastMark.ToString());

    private readonly App _app = new();
    private readonly CancellationTokenSource _stop = new();
    private CSharpScriptSession<IMessageSession, MessageSession>? _session;
    private Task _reading = Task.CompletedTask;

    [ParamsAllValues]
    public ReadMode Mode { get; set; }

    [GlobalSetup]
    public async Task SetUp()
    {
        _session = await CSharpScriptSession.StartAsync<IMessageApp, IMessageSession, MessageSession>(_app);
        _reading = _session.Remote.ReadAsync(Mode, _stop.Token);
    }

    [Benchmark]
    public Task LoneMessage() => SendAsync(1);

    [Benchmark]
    public Task BurstOf16() => SendAsync(16);

    [Benchmark]
    public Task BurstOf64() => SendAsync(64);

    /// <summary>More messages than the queue and the stream hold: the time is each message's share.</summary>
    [Benchmark(OperationsPerInvoke = SustainedMessages)]
    public Task Sustained() => SendAsync(SustainedMessages);

    [GlobalCleanup]
    public async Task Close()
    {
        _stop.Cancel();
        await _reading.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (_session is not null)
            await _session.DisposeAsync();
    }

    private async Task SendAsync(int count)
    {
        Task arrived = SendToEndAsync();
        // A reader that failed would leave the benchmark waiting forever.
        if (await Task.WhenAny(arrived, _reading) != arrived)
            await _reading;

        async Task SendToEndAsync()
        {
            for (int i = 1; i < count; i++)
                await _app.Messages.Writer.WriteAsync(s_message);
            await _app.Messages.Writer.WriteAsync(s_last);
            await _app.Arrived.WaitAsync();
        }
    }

    private sealed class App : IMessageApp
    {
        public Channel<string> Messages { get; } = Channel.CreateBounded<string>(256);

        public SemaphoreSlim Arrived { get; } = new(0);

        public async Task<string> ReadMessageAsync(CancellationToken cancellationToken) =>
            await Messages.Reader.ReadAsync(cancellationToken);

        public async Task<string[]> ReadBatchAsync(int max, CancellationToken cancellationToken)
        {
            var batch = new List<string> { await Messages.Reader.ReadAsync(cancellationToken) };
            while (batch.Count < max && Messages.Reader.TryRead(out string? message))
                batch.Add(message);
            return [.. batch];
        }

        public IAsyncEnumerable<string> ReadStreamAsync(CancellationToken cancellationToken) =>
            Messages.Reader.ReadAllAsync(cancellationToken);

        public void LastArrived() => Arrived.Release();
    }
}
#endif
