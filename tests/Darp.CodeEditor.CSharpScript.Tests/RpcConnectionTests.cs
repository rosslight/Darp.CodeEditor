using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Darp.CodeEditor.CSharpScript.Runner;
using Nerdbank.MessagePack;
using PolyType;

namespace Darp.CodeEditor.CSharpScript.Tests;

/// <summary>
/// Both ends of a session's connection in this process, over in-memory pipes. Races are forced with gates in the
/// transport or in the method that answers.
/// </summary>
public sealed class RpcConnectionTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task Calls_start_in_the_order_they_arrive()
    {
        var link = new Link(new Probe());

        foreach (int value in Enumerable.Range(0, 100))
            link.Remote.Record(value);

        (await Wait.ForAsync(link.Remote.RecordedAsync())).ShouldBe([.. Enumerable.Range(0, 100)]);
    }

    [Fact]
    public async Task A_cancellation_callback_that_blocks_holds_up_no_other_call()
    {
        var release = Gate();
        var probe = new Probe { OnCancel = () => release.Task.Wait() };
        var link = new Link(probe);
        using var cancel = new CancellationTokenSource();
        Task waiting = link.Remote.WaitAsync(cancel.Token);
        await Wait.ForAsync(probe.Entered.Task);

        cancel.Cancel();
        await Wait.ForAsync(probe.Cancelled.Task);
        try
        {
            (await Wait.ForAsync(link.Remote.EchoAsync("next", Token))).ShouldBe("next");
        }
        finally
        {
            release.TrySetResult();
        }
        await Should.ThrowAsync<OperationCanceledException>(() => Wait.ForAsync(waiting));
    }

    [Fact]
    public async Task The_end_of_the_connection_waits_for_no_cancellation_callback()
    {
        var release = Gate();
        var probe = new Probe { OnCancel = () => release.Task.Wait() };
        var gate = new CallGate();
        var link = new Link(probe, gate: gate);
        _ = link.Remote.WaitAsync(Token);
        await Wait.ForAsync(probe.Entered.Task);

        link.ToAnswerer.Writer.Complete();
        try
        {
            await Wait.ForAsync(link.Answerer.Ended);
            await Wait.ForAsync(probe.Cancelled.Task);
        }
        finally
        {
            release.TrySetResult();
        }
        // The method returns after the end, and its call still leaves the gate.
        await Wait.ForAsync(gate.CloseAsync());
    }

    [Fact]
    public async Task The_calls_it_answers_see_their_token_cancelled_by_the_time_the_end_completes()
    {
        var probe = new Probe();
        bool cancelledAtTheEnd = false;
        // The transport's disposal, the end's last step, looks at the tokens on the ending thread.
        var link = new Link(
            probe,
            answerer: transport => new GatedTransport(
                transport,
                dispose: () => cancelledAtTheEnd = probe.Waiting.All(token => token.IsCancellationRequested)
            )
        );
        for (int i = 0; i < 100; i++)
            _ = link.Remote.WaitAsync(Token);
        // Each call starts once the one before it has yielded: with this one answered, all of them are in progress.
        await Wait.ForAsync(link.Remote.EchoAsync("after them", Token));

        link.ToAnswerer.Writer.Complete();
        await Wait.ForAsync(link.Answerer.Ended);

        cancelledAtTheEnd.ShouldBeTrue();
    }

    [Fact]
    public async Task A_cancellation_callback_may_wait_until_its_call_is_answered()
    {
        var answered = Gate();
        var probe = new Probe { OnCancel = () => answered.Task.Wait() };
        var link = new Link(probe);
        using var cancel = new CancellationTokenSource();
        Task returning = link.Remote.ReturnInCallbackAsync(cancel.Token);
        await Wait.ForAsync(probe.Entered.Task);

        // The callback returns the call, then waits for its caller to have the answer.
        cancel.Cancel();
        try
        {
            await Wait.ForAsync(returning);
        }
        finally
        {
            answered.TrySetResult();
        }
    }

    [Fact]
    public async Task A_call_that_arrives_after_the_end_sees_its_token_cancelled()
    {
        var held = Gate();
        var dispatch = Gate();
        var probe = new Probe();
        var gate = new CallGate();
        var link = new Link(
            probe,
            gate: gate,
            answerer: transport => new GatedTransport(
                transport,
                read: async message =>
                {
                    if (message is { Method: nameof(IProbe.WaitAsync) })
                    {
                        held.TrySetResult();
                        await dispatch.Task;
                    }
                },
                write: (message, _) =>
                    message.Kind == RpcKind.Call ? throw new IOException("The pipe broke.") : Task.CompletedTask
            )
        );
        _ = link.Remote.WaitAsync(Token);
        await Wait.ForAsync(held.Task);

        // A call of its own that fails to write ends the answerer's connection, with that call still on its way in.
        Task breaking = link.Answerer.Proxy<IProbe>().EchoAsync("breaks", Token);
        await Wait.ForAsync(link.Answerer.Ended);
        dispatch.TrySetResult();

        await Wait.ForAsync(probe.Cancelled.Task);
        await Wait.ForAsync(gate.CloseAsync());
        await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => breaking);
    }

    [Fact]
    public async Task An_end_whose_owner_fails_still_fails_the_calls_and_ends()
    {
        var probe = new Probe();
        var link = new Link(probe, lost: () => throw new InvalidOperationException("The owner failed."));
        Task pending = link.Remote.WaitAsync(Token);
        await Wait.ForAsync(probe.Entered.Task);

        link.ToCaller.Writer.Complete();

        await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => Wait.ForAsync(pending));
        await Wait.ForAsync(link.Caller.Ended);
        await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => link.Remote.EchoAsync("late", Token));
        probe.Release.TrySetResult();
    }

    [Fact]
    public async Task A_call_cancelled_while_it_waits_to_be_written_is_never_sent()
    {
        var probe = new Probe();
        // The answerer reads nothing yet, so the first call's write holds the pipe and the second waits for its turn.
        var link = new Link(
            probe,
            toAnswerer: new PipeOptions(pauseWriterThreshold: 1, resumeWriterThreshold: 1),
            startAnswerer: false
        );
        Task<string> first = link.Remote.EchoAsync("first", Token);
        using var cancel = new CancellationTokenSource();
        Task<string> second = link.Remote.EchoAsync("second", cancel.Token);

        cancel.Cancel();
        await Should.ThrowAsync<OperationCanceledException>(() => Wait.ForAsync(second));
        link.Answerer.Start();

        (await Wait.ForAsync(first)).ShouldBe("first");
        (await Wait.ForAsync(link.Remote.EchoAsync("third", Token))).ShouldBe("third");
        probe.Echoed.ShouldBe(["first", "third"]);
    }

    [Fact]
    public async Task A_cancelled_call_reads_none_of_its_arguments()
    {
        var link = new Link(new Probe());
        var value = new Unwritable();
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Task sending = link.Remote.SendAsync(value, cancel.Token);

        await Should.ThrowAsync<OperationCanceledException>(() => sending);
        value.Reads.ShouldBe(0);
    }

    [Fact]
    public async Task A_call_whose_arguments_cant_be_written_fails_its_task()
    {
        var link = new Link(new Probe());

        Task sending = link.Remote.SendAsync(new Unwritable(), Token);

        await Should.ThrowAsync<MessagePackSerializationException>(() => sending);
    }

    [Fact]
    public async Task A_cancelled_call_that_the_end_cuts_short_is_cancelled()
    {
        var probe = new Probe { HonorsToken = false };
        var link = new Link(probe);
        using var cancel = new CancellationTokenSource();
        Task waiting = link.Remote.WaitAsync(cancel.Token);
        await Wait.ForAsync(probe.Entered.Task);
        cancel.Cancel();
        await Wait.ForAsync(probe.Cancelled.Task);

        link.ToCaller.Writer.Complete();

        await Should.ThrowAsync<OperationCanceledException>(() => Wait.ForAsync(waiting));
        probe.Release.TrySetResult();
    }

    [Fact]
    public async Task A_failure_that_cant_be_described_still_answers_the_call()
    {
        var gate = new CallGate();
        var link = new Link(new Probe(), gate: gate);

        var failure = await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(link.Remote.FailAsync()));

        failure.ScriptExceptionType.ShouldBe(typeof(UndescribableException).FullName);
        await Wait.ForAsync(gate.CloseAsync());
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(1L << 40)]
    public async Task A_call_is_answered_whatever_its_id(long id)
    {
        var link = new Link(new Probe(), peer: true);

        await link.Peer.WriteAsync(
            new RpcMessage(RpcKind.Call, id, nameof(IProbe.EchoAsync), Arguments("echo")),
            Token
        );

        RpcMessage reply = (await Wait.ForAsync(link.Peer.ReadAsync(Token).AsTask())).ShouldNotBeNull();
        reply.Kind.ShouldBe(RpcKind.Result);
        reply.Id.ShouldBe(id);
    }

    [Fact]
    public async Task A_call_that_no_method_takes_is_not_found()
    {
        var probe = new Probe();
        var link = new Link(probe, peer: true);

        await link.Peer.WriteAsync(
            new RpcMessage(RpcKind.Call, 1, nameof(IProbe.EchoAsync), Arguments("one", "two")),
            Token
        );
        await link.Peer.WriteAsync(new RpcMessage(RpcKind.Call, 2, "AbsentAsync", Arguments()), Token);

        foreach (long id in (long[])[1, 2])
        {
            RpcMessage reply = (await Wait.ForAsync(link.Peer.ReadAsync(Token).AsTask())).ShouldNotBeNull();
            reply.Id.ShouldBe(id);
            reply.Kind.ShouldBe(RpcKind.Failed);
            SessionWire
                .Serializer.Deserialize<RunFailure>(reply.Payload, Token)
                .ShouldNotBeNull()
                .Type.ShouldBe(typeof(MissingMethodException).FullName);
        }
        probe.Echoed.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_notification_after_the_end_throws()
    {
        var link = new Link(new Probe());

        link.ToCaller.Writer.Complete();
        await Wait.ForAsync(link.Caller.Ended);

        Should.Throw<CSharpScriptConnectionLostException>(() => link.Remote.Record(1));
    }

    [Fact]
    public async Task A_call_after_the_end_fails_as_lost_without_writing_its_arguments()
    {
        var link = new Link(new Probe());
        link.ToCaller.Writer.Complete();
        await Wait.ForAsync(link.Caller.Ended);
        var value = new Unwritable();

        await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => link.Remote.SendAsync(value, Token));
        Should.Throw<CSharpScriptConnectionLostException>(() => link.Remote.Post(value));
        value.Reads.ShouldBe(0);
    }

    [Fact]
    public void A_notification_while_the_session_closes_throws()
    {
        var link = new Link(new Probe());
        IProbe closing = link.Caller.Proxy<IProbe>(refusal: () => "The session is closing.");

        Should.Throw<CSharpScriptConnectionLostException>(() => closing.Record(1));
    }

    [Fact]
    public async Task A_method_may_keep_its_token_after_it_returns()
    {
        var probe = new Probe();
        var link = new Link(probe);

        await Wait.ForAsync(link.Remote.KeepTokenAsync(Token));

        probe.KeptToken.WaitHandle.WaitOne(0).ShouldBeFalse();
    }

    [Fact]
    public async Task A_notification_gets_a_token_that_nothing_cancels()
    {
        var probe = new Probe();
        var link = new Link(probe);

        link.Remote.Note(Token);

        (await Wait.ForAsync(probe.Noted.Task)).CanBeCanceled.ShouldBeFalse();
    }

    [Fact]
    public async Task A_stream_that_fails_to_close_still_ends_the_connection()
    {
        var input = new MemoryStream();
        RpcConnection connection = Link.Connect(new FramedTransport(new UnclosableStream(), input));

        connection.Start();

        await Wait.ForAsync(connection.Ended);
        input.CanRead.ShouldBeFalse();
    }

    [Fact]
    public async Task A_message_of_more_than_64_MiB_round_trips()
    {
        var link = new Link(new Probe());
        byte[] value = new byte[64 * 1024 * 1024];

        (await Wait.ForAsync(link.Remote.MeasureAsync(value))).ShouldBe(value.Length);
        (await Wait.ForAsync(link.Remote.EchoAsync("next", Token))).ShouldBe("next");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public async Task A_negative_frame_length_breaks_the_connection(int length)
    {
        var pipe = new Pipe();
        var transport = new FramedTransport(Stream.Null, pipe.Reader.AsStream());
        byte[] prefix = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(prefix, length);
        await pipe.Writer.WriteAsync(prefix, Token);
        await pipe.Writer.CompleteAsync();

        await Should.ThrowAsync<InvalidDataException>(() => transport.ReadAsync(Token).AsTask());
    }

    [Fact]
    public async Task Items_that_are_ready_travel_together_and_arrive_in_order()
    {
        var messages = new ConcurrentQueue<RpcKind>();
        var link = new Link(
            new Probe { Source = token => Numbers(200).ReadAllAsync(token) },
            answerer: transport => Watch(transport, messages)
        );

        List<int> items = await Wait.ForAsync(ReadToEndAsync(link.Remote.StreamAsync(Token)));

        items.ShouldBe([.. Enumerable.Range(0, 200)]);
        messages.Count(kind => kind == RpcKind.Items).ShouldBe(4);
    }

    [Fact]
    public async Task An_item_arrives_while_the_source_waits_for_the_next()
    {
        var source = Channel.CreateUnbounded<int>();
        var link = new Link(new Probe { Source = token => source.Reader.ReadAllAsync(token) });
        await using IAsyncEnumerator<int> items = link.Remote.StreamAsync(Token).GetAsyncEnumerator(Token);

        foreach (int value in (int[])[1, 2, 3])
        {
            source.Writer.TryWrite(value);
            (await Wait.ForAsync(items.MoveNextAsync().AsTask())).ShouldBeTrue();
            items.Current.ShouldBe(value);
        }
        source.Writer.Complete();
        (await Wait.ForAsync(items.MoveNextAsync().AsTask())).ShouldBeFalse();
    }

    [Fact]
    public async Task A_consumer_that_stops_reading_holds_up_its_source_alone()
    {
        ChannelReader<int> source = Numbers(2000);
        var link = new Link(new Probe { Source = token => source.ReadAllAsync(token) });
        await using IAsyncEnumerator<int> items = link.Remote.StreamAsync(Token).GetAsyncEnumerator(Token);
        (await Wait.ForAsync(items.MoveNextAsync().AsTask())).ShouldBeTrue();

        await Wait.UntilAsync(() => source.Count == 2000 - RpcItemWriter.Window);
        for (int i = 0; i < 100; i++)
            (await Wait.ForAsync(link.Remote.EchoAsync("other", Token))).ShouldBe("other");
        source.Count.ShouldBe(2000 - RpcItemWriter.Window);

        int read = 1;
        while (await Wait.ForAsync(items.MoveNextAsync().AsTask()))
            items.Current.ShouldBe(read++);
        read.ShouldBe(2000);
    }

    [Fact]
    public async Task Leaving_a_stream_whose_source_waits_for_room_ends_it()
    {
        ChannelReader<int> source = Numbers(2000);
        var gate = new CallGate();
        var link = new Link(new Probe { Source = token => source.ReadAllAsync(token) }, gate: gate);
        IAsyncEnumerator<int> items = link.Remote.StreamAsync(Token).GetAsyncEnumerator(Token);
        (await Wait.ForAsync(items.MoveNextAsync().AsTask())).ShouldBeTrue();
        await Wait.UntilAsync(() => source.Count == 2000 - RpcItemWriter.Window);

        await Wait.ForAsync(items.DisposeAsync().AsTask());

        await Wait.ForAsync(gate.CloseAsync());
        source.Count.ShouldBe(2000 - RpcItemWriter.Window);
    }

    [Fact]
    public async Task Leaving_a_stream_early_ends_its_source_before_the_loop_is_left()
    {
        bool ended = false;
        var link = new Link(new Probe { Source = Source });

        await Wait.ForAsync(ReadOneAsync());
        ended.ShouldBeTrue();
        (await Wait.ForAsync(link.Remote.EchoAsync("next", Token))).ShouldBe("next");

        async Task ReadOneAsync()
        {
            await foreach (int item in link.Remote.StreamAsync(Token))
            {
                item.ShouldBe(1);
                break;
            }
        }

        async IAsyncEnumerable<int> Source([EnumeratorCancellation] CancellationToken token)
        {
            try
            {
                yield return 1;
                await Task.Delay(Timeout.Infinite, token);
            }
            finally
            {
                await Task.Yield();
                ended = true;
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancelling_a_stream_cancels_its_source(bool throughTheEnumeration)
    {
        CancellationToken seen = default;
        ChannelReader<int> source = Numbers(1, complete: false);
        var link = new Link(new Probe { Source = token => source.ReadAllAsync(seen = token) });
        using var cancel = new CancellationTokenSource();
        await using IAsyncEnumerator<int> items = throughTheEnumeration
            ? link.Remote.StreamAsync(CancellationToken.None).GetAsyncEnumerator(cancel.Token)
            : link.Remote.StreamAsync(cancel.Token).GetAsyncEnumerator(CancellationToken.None);
        (await Wait.ForAsync(items.MoveNextAsync().AsTask())).ShouldBeTrue();
        Task<bool> next = items.MoveNextAsync().AsTask();

        cancel.Cancel();

        var cancelled = await Should.ThrowAsync<OperationCanceledException>(() => Wait.ForAsync(next));
        cancelled.CancellationToken.ShouldBe(cancel.Token);
        seen.IsCancellationRequested.ShouldBeTrue();
    }

    [Fact]
    public async Task A_source_that_fails_does_so_after_its_items()
    {
        var link = new Link(
            new Probe { Source = _ => Numbers(3, new FormatException("The source failed.")).ReadAllAsync() }
        );
        var items = new List<int>();

        var failure = await Should.ThrowAsync<CSharpScriptException>(() =>
            Wait.ForAsync(ReadToEndAsync(link.Remote.StreamAsync(Token), items))
        );

        failure.ScriptExceptionType.ShouldBe(typeof(FormatException).FullName);
        items.ShouldBe([0, 1, 2]);
    }

    [Fact]
    public async Task An_item_that_cant_be_written_fails_the_stream_after_the_items_before_it()
    {
        var link = new Link(new Probe());
        int whole = 0;

        await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(ReadAsync()));
        whole.ShouldBe(2);

        async Task ReadAsync()
        {
            await foreach (PartlyWritable item in link.Remote.StreamPartlyAsync(2))
                item.First.ShouldBe(PartlyWritable.Text(whole++));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Closing_the_streams_ends_them_as_lost_and_lets_other_calls_finish(bool endsQuietly)
    {
        var probe = new Probe { Source = Source };
        var link = new Link(probe);
        Task waiting = link.Remote.WaitAsync(Token);
        await using IAsyncEnumerator<int> items = link.Remote.StreamAsync(Token).GetAsyncEnumerator(Token);
        (await Wait.ForAsync(items.MoveNextAsync().AsTask())).ShouldBeTrue();
        await Wait.ForAsync(probe.Entered.Task);

        link.Answerer.CloseStreams();

        await Should.ThrowAsync<CSharpScriptConnectionLostException>(() =>
            Wait.ForAsync(items.MoveNextAsync().AsTask())
        );
        probe.Waiting.ShouldHaveSingleItem().IsCancellationRequested.ShouldBeFalse();
        probe.Release.SetResult();
        await Wait.ForAsync(waiting);

        async IAsyncEnumerable<int> Source([EnumeratorCancellation] CancellationToken token)
        {
            yield return 1;
            Task ended = Task.Delay(Timeout.Infinite, token);
            if (endsQuietly)
                await ended.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            else
                await ended;
        }
    }

    [Fact]
    public async Task A_task_of_a_type_that_streams_fails_its_call()
    {
        var link = new Link(new Probe());

        await Should.ThrowAsync<CSharpScriptException>(() => Wait.ForAsync(link.Remote.ReadNumbersAsync()));
    }

    [Fact]
    public async Task A_method_that_returns_no_stream_fails_with_its_name()
    {
        var link = new Link(new Probe { Source = _ => null! });

        var failure = await Should.ThrowAsync<CSharpScriptException>(() =>
            Wait.ForAsync(ReadToEndAsync(link.Remote.StreamAsync(Token)))
        );

        failure.Message.ShouldBe("StreamAsync returned null instead of a stream.");
    }

    [Fact]
    public async Task The_end_of_the_connection_fails_a_stream_and_cancels_its_source()
    {
        CancellationToken seen = default;
        ChannelReader<int> source = Numbers(3, complete: false);
        var link = new Link(new Probe { Source = token => source.ReadAllAsync(seen = token) });
        var items = new List<int>();
        Task reading = ReadToEndAsync(link.Remote.StreamAsync(Token), items);
        await Wait.UntilAsync(() => items.Count == 3);

        link.ToCaller.Writer.Complete();
        link.ToAnswerer.Writer.Complete();

        await Should.ThrowAsync<CSharpScriptConnectionLostException>(() => Wait.ForAsync(reading));
        await Wait.ForAsync(link.Answerer.Ended);
        seen.IsCancellationRequested.ShouldBeTrue();
    }

    [Fact]
    public async Task Each_enumeration_is_a_call_of_its_own()
    {
        var link = new Link(new Probe { Source = token => Numbers(3).ReadAllAsync(token) });
        IAsyncEnumerable<int> stream = link.Remote.StreamAsync(Token);

        List<int>[] items = await Wait.ForAsync(Task.WhenAll(ReadToEndAsync(stream), ReadToEndAsync(stream)));

        items[0].ShouldBe([0, 1, 2]);
        items[1].ShouldBe([0, 1, 2]);
    }

    /// <summary>A source that has its items ready, and then ends, fails or waits.</summary>
    private static ChannelReader<int> Numbers(int count, Exception? failure = null, bool complete = true)
    {
        var source = Channel.CreateUnbounded<int>();
        for (int i = 0; i < count; i++)
            source.Writer.TryWrite(i);
        if (complete)
            source.Writer.Complete(failure);
        return source.Reader;
    }

    private static async Task<List<int>> ReadToEndAsync(IAsyncEnumerable<int> stream, List<int>? items = null)
    {
        items ??= [];
        await foreach (int item in stream)
            items.Add(item);
        return items;
    }

    private static GatedTransport Watch(IRpcTransport transport, ConcurrentQueue<RpcKind> written) =>
        new(
            transport,
            write: (message, _) =>
            {
                written.Enqueue(message.Kind);
                return Task.CompletedTask;
            }
        );

    /// <summary>Arguments as a call carries them.</summary>
    private static ReadOnlyMemory<byte> Arguments(params string[] values)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new MessagePackWriter(buffer);
        writer.WriteArrayHeader(values.Length);
        foreach (string value in values)
            writer.Write(value);
        writer.Flush();
        return buffer.WrittenMemory;
    }

    /// <summary>
    /// A connection: an end that calls, or with <c>peer</c> the test itself through <see cref="Peer"/>, and an end that
    /// answers with a <see cref="Probe"/>. Both fail calls as the app does.
    /// </summary>
    private sealed class Link
    {
        public Link(
            Probe probe,
            Func<IRpcTransport, IRpcTransport>? answerer = null,
            Func<Task>? lost = null,
            CallGate? gate = null,
            PipeOptions? toAnswerer = null,
            bool startAnswerer = true,
            bool peer = false
        )
        {
            ToAnswerer = new Pipe(toAnswerer ?? PipeOptions.Default);
            Peer = new FramedTransport(ToAnswerer.Writer.AsStream(), ToCaller.Reader.AsStream());
            Caller = Connect(Peer, lost);
            Remote = Caller.Proxy<IProbe>();
            if (!peer)
                Caller.Start();
            var transport = new FramedTransport(ToCaller.Writer.AsStream(), ToAnswerer.Reader.AsStream());
            Answerer = Connect(answerer?.Invoke(transport) ?? transport);
            Answerer.AddTarget<IProbe>(probe, gate: gate);
            if (startAnswerer)
                Answerer.Start();
        }

        public Pipe ToAnswerer { get; }

        public Pipe ToCaller { get; } = new();

        /// <summary>The calling end's transport, for a test that writes and reads the messages itself.</summary>
        public FramedTransport Peer { get; }

        public RpcConnection Caller { get; }

        public IProbe Remote { get; }

        public RpcConnection Answerer { get; }

        public static RpcConnection Connect(IRpcTransport transport, Func<Task>? lost = null) =>
            new(
                transport,
                failure => new CSharpScriptException(failure, null),
                RunFailure.Of,
                ownCancellationFails: false,
                lost ?? (() => Task.CompletedTask)
            );
    }

    private sealed class UnclosableStream : MemoryStream
    {
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            throw new IOException("The pipe broke.");
        }
    }

    private sealed class UndescribableException : Exception
    {
        public override string Message => throw new InvalidOperationException("The message can't be read.");
    }

    private sealed class Probe : IProbe
    {
        private readonly List<int> _recorded = [];

        public TaskCompletionSource Entered { get; } = Gate();

        public TaskCompletionSource Cancelled { get; } = Gate();

        public TaskCompletionSource Release { get; } = Gate();

        /// <summary>The tokens of the calls of <see cref="WaitAsync"/>.</summary>
        public ConcurrentQueue<CancellationToken> Waiting { get; } = [];

        /// <summary>
        /// Runs when the token is cancelled: before <see cref="WaitAsync"/> ends, after <see cref="ReturnInCallbackAsync"/>
        /// returned. It may block.
        /// </summary>
        public Action? OnCancel { get; init; }

        /// <summary>Whether <see cref="WaitAsync"/> ends with its token, or only with <see cref="Release"/>.</summary>
        public bool HonorsToken { get; init; } = true;

        /// <summary>What <see cref="StreamAsync"/> streams.</summary>
        public Func<CancellationToken, IAsyncEnumerable<int>>? Source { get; init; }

        public List<string> Echoed { get; } = [];

        public CancellationToken KeptToken { get; private set; }

        public TaskCompletionSource<CancellationToken> Noted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Record(int value)
        {
            lock (_recorded)
                _recorded.Add(value);
        }

        public Task<int[]> RecordedAsync()
        {
            lock (_recorded)
                return Task.FromResult(_recorded.ToArray());
        }

        public Task<string> EchoAsync(string value, CancellationToken cancellationToken)
        {
            lock (Echoed)
                Echoed.Add(value);
            return Task.FromResult(value);
        }

        public async Task WaitAsync(CancellationToken cancellationToken)
        {
            Waiting.Enqueue(cancellationToken);
            Task released = HonorsToken ? Release.Task.WaitAsync(cancellationToken) : Release.Task;
            // Registered last, so that it runs first: the method ends only after it.
            using CancellationTokenRegistration registration = cancellationToken.Register(() =>
            {
                Cancelled.TrySetResult();
                OnCancel?.Invoke();
            });
            // Entered once registered: a cancellation from then on runs the callback where it cancels, not here.
            Entered.TrySetResult();
            await released;
        }

        /// <summary>Returns inside its token's callback, which goes on with <see cref="OnCancel"/> after that.</summary>
        public Task ReturnInCallbackAsync(CancellationToken cancellationToken)
        {
            // Without asynchronous continuations: what awaits the method runs before the callback goes on.
            var returned = new TaskCompletionSource();
            cancellationToken.Register(() =>
            {
                returned.SetResult();
                OnCancel?.Invoke();
            });
            Entered.TrySetResult();
            return returned.Task;
        }

        public Task FailAsync() => Task.FromException(new UndescribableException());

        public IAsyncEnumerable<int> StreamAsync(CancellationToken cancellationToken) =>
            (Source ?? throw new InvalidOperationException("The test has no source."))(cancellationToken);

        public IAsyncEnumerable<PartlyWritable> StreamPartlyAsync(int writable) =>
            Enumerable
                .Range(0, writable + 1)
                .Select(i => new PartlyWritable(PartlyWritable.Text(i), i < writable))
                .ToAsyncEnumerable();

        public Task<NumberStream> ReadNumbersAsync() => Task.FromResult(new NumberStream());

        public Task<int> MeasureAsync(byte[] value) => Task.FromResult(value.Length);

        public Task SendAsync(Unwritable value, CancellationToken cancellationToken) => Task.CompletedTask;

        public void Post(Unwritable value) { }

        public void Note(CancellationToken cancellationToken) => Noted.TrySetResult(cancellationToken);

        public Task KeepTokenAsync(CancellationToken cancellationToken)
        {
            KeptToken = cancellationToken;
            return Task.CompletedTask;
        }
    }
}

/// <summary>What the connection's tests call.</summary>
[ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
internal partial interface IProbe
{
    void Record(int value);

    void Note(CancellationToken cancellationToken);

    Task<int[]> RecordedAsync();

    Task<string> EchoAsync(string value, CancellationToken cancellationToken);

    Task WaitAsync(CancellationToken cancellationToken);

    Task ReturnInCallbackAsync(CancellationToken cancellationToken);

    Task FailAsync();

    Task<int> MeasureAsync(byte[] value);

    IAsyncEnumerable<int> StreamAsync(CancellationToken cancellationToken);

    IAsyncEnumerable<PartlyWritable> StreamPartlyAsync(int writable);

    Task<NumberStream> ReadNumbersAsync();

    Task KeepTokenAsync(CancellationToken cancellationToken);

    Task SendAsync(Unwritable value, CancellationToken cancellationToken);

    void Post(Unwritable value);
}

/// <summary>An argument whose value can't be read, so that it can't be written.</summary>
[GenerateShape]
internal sealed partial class Unwritable
{
    public int Reads { get; private set; }

    public int Value
    {
        get
        {
            Reads++;
            throw new InvalidOperationException("The value can't be read.");
        }
        set { }
    }
}

/// <summary>A type of a bridge's own that streams.</summary>
internal sealed class NumberStream : IAsyncEnumerable<int>
{
    public IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        AsyncEnumerable.Range(0, 1000).GetAsyncEnumerator(cancellationToken);
}

/// <summary>An item whose second value may fail once its first is written.</summary>
[GenerateShape]
internal sealed partial class PartlyWritable
{
    private readonly bool _isWritable;

    public PartlyWritable()
        : this("", true) { }

    public PartlyWritable(string first, bool isWritable)
    {
        First = first;
        _isWritable = isWritable;
    }

    /// <summary>
    /// The first value of item <paramref name="index"/>. Each is longer than the room that the items before it leave in
    /// the buffer, so that a part of an item that fails gets there.
    /// </summary>
    public static string Text(int index) => $"{index}".PadLeft(100 * (int)Math.Pow(10, index));

    [PropertyShape(Order = 0)]
    public string First { get; set; }

    [PropertyShape(Order = 1)]
    public int Second
    {
        get => _isWritable ? 1 : throw new InvalidOperationException("The value can't be read.");
        set { }
    }
}
