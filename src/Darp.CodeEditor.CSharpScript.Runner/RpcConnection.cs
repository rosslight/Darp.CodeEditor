using System.Runtime.CompilerServices;
using System.Threading.Channels;
using PolyType;

namespace Darp.CodeEditor.CSharpScript.Runner;

/// <summary>
/// One end of a session's connection, with calls in both directions: it answers the calls into its targets, and its
/// proxies call the other end's.
/// </summary>
/// <remarks>
/// <para>
/// A read loop reads the messages in order. It completes the calls this end made, and hands the rest off: each call it
/// answers starts once the one before it has returned or yielded, and a cancellation runs the callbacks of the call's
/// token on the thread pool. A call is answered once its method has returned; nothing waits for those callbacks, which
/// may wait for the answer, and a method may keep its token. The owner may refuse the calls in progress, which answers
/// them at once. A caller's token drops a call that waits to be written, or else sends a cancellation, and the call ends
/// with the other end's answer to it. Messages are written one at a time.
/// </para>
/// <para>
/// A stream is a call whose items arrive before its answer. The other end sends as many as this end has room for, so
/// the read loop queues them without waiting for the consumer. A consumer that leaves early cancels the call.
/// </para>
/// <para>
/// When the connection breaks, because the input ended or a read or write failed, it awaits the owner's
/// <c>lost</c> callback first, so that the owner can learn why. Then the calls that wait for an answer fail with
/// <see cref="CSharpScriptConnectionLostException"/>, or end cancelled if their caller cancelled them, the calls it
/// answers see their token cancelled, and the transport is disposed.
/// </para>
/// </remarks>
internal sealed class RpcConnection
{
    private readonly IRpcTransport _transport;
    private readonly Func<RunFailure, Exception> _raise;
    private readonly Func<Exception, RunFailure> _describe;
    private readonly bool _ownCancellationFails;
    private readonly Func<Task> _lost;

    /// <summary>Cancelled when the connection breaks: stops the read and the writes.</summary>
    private readonly CancellationTokenSource _broken = new();

    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _lock = new();

    /// <summary>Guarded by <see cref="_lock"/>: what this end answers, by the name of the call.</summary>
    private readonly Dictionary<string, Target> _targets = [];

    /// <summary>Guarded by <see cref="_lock"/>: the calls this end made, waiting for their answer.</summary>
    private readonly Dictionary<long, PendingCall> _calls = [];

    /// <summary>Guarded by <see cref="_lock"/>: the calls this end answers, until their answer is on its way.</summary>
    private readonly Dictionary<long, Answering> _answering = [];

    private long _lastId;

    /// <summary>The read loop's: the start of the last call it answers, which the next call's start follows.</summary>
    private Task _starting = Task.CompletedTask;

    private Task? _ending;
    private bool _isEnded;

    /// <param name="transport">Carries the messages.</param>
    /// <param name="raise">Turns the other end's failure of a call into the exception that the caller gets.</param>
    /// <param name="describe">Describes what a target's method threw, for the other end. Never throws.</param>
    /// <param name="ownCancellationFails">Whether a target's method that ends with a cancellation that the caller did
    /// not ask for fails the call; otherwise the call ends cancelled.</param>
    /// <param name="lost">Called when the connection breaks; failing the calls waits for it.</param>
    public RpcConnection(
        IRpcTransport transport,
        Func<RunFailure, Exception> raise,
        Func<Exception, RunFailure> describe,
        bool ownCancellationFails,
        Func<Task> lost
    )
    {
        _transport = transport;
        _raise = raise;
        _describe = describe;
        _ownCancellationFails = ownCancellationFails;
        _lost = lost;
    }

    /// <summary>
    /// Completes once the connection has broken and the calls waiting for an answer have failed. A method that answers a
    /// call may still be running.
    /// </summary>
    public Task Ended => _ended.Task;

    /// <summary>Answers the calls to <typeparamref name="T"/>'s methods with <paramref name="target"/>.</summary>
    /// <param name="target">What answers.</param>
    /// <param name="prefix">Comes before the methods' names, so that they can't collide with another target's.</param>
    /// <param name="gate">Admits the calls; refused calls fail on the caller's side as the session closing.</param>
    public void AddTarget<T>(T target, string prefix = "", CallGate? gate = null)
        where T : class, IShapeable<T>
    {
        lock (_lock)
        {
            foreach (RpcMethod method in RpcMethods<T>.ByName.Values)
                _targets.Add(prefix + method.Name, new Target(target, method, gate));
        }
    }

    /// <summary>A proxy of the other end's <typeparamref name="T"/>.</summary>
    /// <param name="prefix">Comes before the methods' names, as the other end's target has it.</param>
    /// <param name="refusal">Why new calls fail at once as lost, or null while they go through.</param>
    public T Proxy<T>(string prefix = "", Func<string?>? refusal = null)
        where T : class, IScriptBridge<T> => T.CreateProxy(new Channel(this, RpcMethods<T>.ByName, prefix, refusal));

    /// <summary>Starts reading.</summary>
    public void Start() => _ = Task.Run(ReadAsync);

    private long NextId() => Interlocked.Increment(ref _lastId);

    /// <param name="id">The call's, from <see cref="NextId"/>.</param>
    /// <param name="method">The method's name, with its prefix.</param>
    /// <param name="arguments">The arguments, written.</param>
    /// <param name="items">Gets the payloads of a stream's items.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    private async Task<RpcMessage> CallAsync(
        long id,
        string method,
        ReadOnlyMemory<byte> arguments,
        ChannelWriter<ReadOnlyMemory<byte>>? items,
        CancellationToken cancellationToken
    )
    {
        var answer = new TaskCompletionSource<RpcMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            // Again with the registration: a call that the end missed would wait forever.
            ThrowIfEnded();
            _calls.Add(id, new PendingCall(answer, items));
        }
        Task written = WriteAsync(new RpcMessage(RpcKind.Call, id, method, arguments), cancellationToken);
        RpcMessage reply;
        try
        {
            using (cancellationToken.UnsafeRegister(_ => _ = CancelAsync(id, written), null))
                reply = await answer.Task.ConfigureAwait(false);
        }
        // The caller cancelled it before: the end only cut the answer to that short.
        catch (CSharpScriptConnectionLostException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        return reply.Kind switch
        {
            RpcKind.Result => reply,
            RpcKind.Failed => throw _raise(SessionWire.Serializer.Deserialize<RunFailure>(reply.Payload)!),
            RpcKind.Cancelled => throw new OperationCanceledException(cancellationToken),
            _ => throw new CSharpScriptConnectionLostException("The session is closing."),
        };
    }

    private async Task CancelAsync(long id, Task written)
    {
        // Off the thread that cancelled, which a full pipe would block, and after the call, which it must follow.
        await written.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        bool waiting;
        lock (_lock)
            waiting = _calls.ContainsKey(id);
        if (waiting)
            await WriteAsync(new RpcMessage(RpcKind.Cancel, id)).ConfigureAwait(false);
    }

    private void Notify(string method, ReadOnlyMemory<byte> arguments) =>
        _ = WriteAsync(new RpcMessage(RpcKind.Notification, 0, method, arguments));

    private void ThrowIfEnded()
    {
        lock (_lock)
        {
            if (_isEnded)
                throw new CSharpScriptConnectionLostException("The session's connection has ended.");
        }
    }

    /// <summary>
    /// Writes a message, unless <paramref name="drop"/> is cancelled while it waits for its turn: the call then ends
    /// cancelled. A write that fails breaks the connection, and this never throws.
    /// </summary>
    private async Task WriteAsync(RpcMessage message, CancellationToken drop = default)
    {
        using CancellationTokenSource? linked = drop.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(drop, _broken.Token)
            : null;
        try
        {
            await _transport.WriteAsync(message, linked?.Token ?? _broken.Token).ConfigureAwait(false);
        }
        // Never sent: the call ends as if the other end had cancelled it.
        catch (OperationCanceledException) when (drop.IsCancellationRequested)
        {
            Receive(new RpcMessage(RpcKind.Cancelled, message.Id));
        }
        // The loop's end: the connection is broken.
        catch (Exception e)
        {
            await BreakAsync(e).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task ReadAsync()
    {
        Exception? reason = null;
        try
        {
            while (await _transport.ReadAsync(_broken.Token).ConfigureAwait(false) is { } message)
                Receive(message);
        }
        // The loop's end: whatever stopped it breaks the connection.
        catch (Exception e)
        {
            reason = e;
        }
        await BreakAsync(reason).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private void Receive(RpcMessage message)
    {
        if (message.Kind is RpcKind.Call or RpcKind.Notification)
        {
            Answer(message);
            return;
        }
        lock (_lock)
        {
            switch (message.Kind)
            {
                case RpcKind.Cancel:
                    if (_answering.TryGetValue(message.Id, out Answering? cancelled))
                        _ = CancelCallAsync(cancelled.Cancel);
                    break;
                case RpcKind.Taken:
                    if (_answering.TryGetValue(message.Id, out Answering? streaming))
                        streaming.Items?.AddRoom();
                    break;
                case RpcKind.Items:
                    // A refused stream may have some on their way.
                    if (_calls.TryGetValue(message.Id, out PendingCall? stream))
                        stream.Items?.TryWrite(message.Payload);
                    break;
                default:
                    if (_calls.Remove(message.Id, out PendingCall? call))
                        call.Answer.SetResult(message);
                    break;
            }
        }
    }

    /// <summary>Starts answering a call after the one before it, unless its target's gate refuses it.</summary>
    private void Answer(RpcMessage call)
    {
        // Nothing cancels a notification.
        Answering? answering = null;
        Target? target;
        lock (_lock)
        {
            target = _targets.GetValueOrDefault(call.Method ?? "");
            if (target?.Gate?.TryEnter() == false)
            {
                if (call.Kind == RpcKind.Call)
                    _ = WriteAsync(new RpcMessage(RpcKind.Refused, call.Id));
                return;
            }
            if (call.Kind == RpcKind.Call)
            {
                RpcItemWriter? items =
                    target?.Method.IsStream == true
                        ? new(payload => WriteAsync(new RpcMessage(RpcKind.Items, call.Id, Payload: payload)))
                        : null;
                answering = new Answering(new CancellationTokenSource(), target?.Gate, items);
                _answering.Add(call.Id, answering);
            }
            // Read before the end, and admitted after it: nothing else would cancel it.
            if (_isEnded)
                answering?.Cancel.Cancel();
        }
        _starting = _starting.ContinueWith(_ => AnswerAsync(call, target, answering), TaskScheduler.Default);
    }

    private async Task AnswerAsync(RpcMessage call, Target? target, Answering? answering)
    {
        RpcMessage answer;
        try
        {
            if (target is null)
                throw new MissingMethodException($"The other side has no method {call.Method}.");
            ReadOnlyMemory<byte> result = await target
                .Method.InvokeAsync(
                    target.Instance,
                    call.Payload,
                    answering?.Items,
                    answering?.Cancel.Token ?? CancellationToken.None
                )
                .ConfigureAwait(false);
            answer = new RpcMessage(RpcKind.Result, call.Id, Payload: result);
        }
        catch (OperationCanceledException)
            when (answering?.Cancel.IsCancellationRequested == true || !_ownCancellationFails)
        {
            answer = new RpcMessage(answering?.IsClosing == true ? RpcKind.Refused : RpcKind.Cancelled, call.Id);
        }
        // The other end owns the failure.
        catch (Exception e)
        {
            answer = new RpcMessage(RpcKind.Failed, call.Id, Payload: SessionWire.Serializer.Serialize(_describe(e)));
        }
        if (answering is not null)
        {
            lock (_lock)
            {
                // Refused, and answered already.
                if (!_answering.Remove(call.Id))
                    return;
            }
            await WriteAsync(answer).ConfigureAwait(false);
        }
        target?.Gate?.Exit();
    }

    /// <summary>
    /// Answers each call into this end's targets that is in progress at once as refused, the session closing, and
    /// cancels its token. Their methods' own answers are dropped. Later calls are answered as usual. Never throws.
    /// </summary>
    public void RefuseCalls()
    {
        KeyValuePair<long, Answering>[] calls;
        lock (_lock)
        {
            calls = [.. _answering];
            _answering.Clear();
        }
        foreach ((long id, Answering call) in calls)
            _ = RefuseAsync(id, call);
    }

    /// <summary>
    /// Cancels each stream that this end answers, the session closing. Each is answered once its source has ended: the
    /// caller gets a cancelled one as refused.
    /// </summary>
    public void CloseStreams()
    {
        lock (_lock)
        {
            foreach (Answering stream in _answering.Values.Where(a => a.Items is not null))
            {
                stream.IsClosing = true;
                _ = CancelCallAsync(stream.Cancel);
            }
        }
    }

    private async Task RefuseAsync(long id, Answering call)
    {
        _ = CancelCallAsync(call.Cancel);
        await WriteAsync(new RpcMessage(RpcKind.Refused, id)).ConfigureAwait(false);
        call.Gate?.Exit();
    }

    private Task BreakAsync(Exception? reason)
    {
        lock (_lock)
            return _ending ??= Task.Run(() => EndAsync(reason));
    }

    private async Task EndAsync(Exception? reason)
    {
        _broken.Cancel();
        try
        {
            await _lost().ConfigureAwait(false);
        }
        finally
        {
            PendingCall[] calls;
            lock (_lock)
            {
                _isEnded = true;
                calls = [.. _calls.Values];
                _calls.Clear();
                foreach (Answering call in _answering.Values)
                    _ = CancelCallAsync(call.Cancel);
            }
            foreach (PendingCall call in calls)
                call.Answer.SetException(
                    new CSharpScriptConnectionLostException("The session's connection has ended.", reason)
                );
            _transport.Dispose();
            _ended.SetResult();
        }
    }

    /// <summary>
    /// Cancels a call's token at once, and runs its callbacks on the thread pool: they may block. What they throw is
    /// dropped, and the call ends as it ends.
    /// </summary>
    private static async Task CancelCallAsync(CancellationTokenSource call) =>
        await call.CancelAsync().ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    private sealed record Target(object Instance, RpcMethod Method, CallGate? Gate);

    /// <summary>A call this end made, with where its items go if it streams.</summary>
    private sealed record PendingCall(
        TaskCompletionSource<RpcMessage> Answer,
        ChannelWriter<ReadOnlyMemory<byte>>? Items
    );

    /// <summary>A call this end answers, with the gate that admitted it, and its items if it streams.</summary>
    private sealed record Answering(CancellationTokenSource Cancel, CallGate? Gate, RpcItemWriter? Items)
    {
        /// <summary>Set before the token is cancelled, when the session's end cancels it rather than the caller.</summary>
        public bool IsClosing { get; set; }
    }

    /// <summary>A proxy's way into the connection.</summary>
    private sealed class Channel : IScriptBridgeChannel
    {
        private readonly RpcConnection _connection;
        private readonly IReadOnlyDictionary<string, RpcMethod> _methods;
        private readonly string _prefix;
        private readonly Func<string?>? _refusal;

        public Channel(
            RpcConnection connection,
            IReadOnlyDictionary<string, RpcMethod> methods,
            string prefix,
            Func<string?>? refusal
        )
        {
            _connection = connection;
            _methods = methods;
            _prefix = prefix;
            _refusal = refusal;
        }

        public async Task<TResult> CallAsync<TResult>(
            string method,
            object?[] arguments,
            CancellationToken cancellationToken
        )
        {
            RpcMessage result = await CallAsync(_methods[method], arguments, cancellationToken).ConfigureAwait(false);
            return _methods[method].ReadResult<TResult>(result.Payload);
        }

        public Task CallAsync(string method, object?[] arguments, CancellationToken cancellationToken) =>
            CallAsync(_methods[method], arguments, cancellationToken);

        /// <summary>
        /// Calls a method that returns a stream, and reads its items. It ends once the other end has answered, also when
        /// the consumer leaves early or cancels: the source is disposed by then.
        /// </summary>
        public async IAsyncEnumerable<TItem> StreamAsync<TItem>(
            string method,
            object?[] arguments,
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfClosed();
            RpcMethod called = _methods[method];
            ReadOnlyMemory<byte> written = called.WriteArguments(arguments);
            // Holds a window of items at most, which the other end keeps to.
            var items = System.Threading.Channels.Channel.CreateUnbounded<ReadOnlyMemory<byte>>(
                new UnboundedChannelOptions { SingleReader = true, SingleWriter = true }
            );
            using var leave = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            long id = _connection.NextId();
            Task call = CallToEndAsync();
            try
            {
                int taken = 0;
                await foreach (
                    ReadOnlyMemory<byte> payload in items.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false)
                )
                {
                    ReadOnlyMemory<byte> rest = payload;
                    while (!rest.IsEmpty)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        TItem item = called.ReadItem<TItem>(ref rest);
                        if (++taken == RpcItemWriter.Grant)
                        {
                            taken = 0;
                            _ = _connection.WriteAsync(new RpcMessage(RpcKind.Taken, id));
                        }
                        yield return item;
                    }
                }
                await call.ConfigureAwait(false);
            }
            finally
            {
                leave.Cancel();
                // The loop above has thrown its failure, or the consumer has left and asks for none.
                await call.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            async Task CallToEndAsync()
            {
                try
                {
                    await _connection
                        .CallAsync(id, _prefix + method, written, items.Writer, leave.Token)
                        .ConfigureAwait(false);
                }
                finally
                {
                    items.Writer.Complete();
                }
            }
        }

        public void Notify(string method, object?[] arguments)
        {
            ThrowIfClosed();
            _connection.Notify(_prefix + method, _methods[method].WriteArguments(arguments));
        }

        /// <summary>Fails in its task, also when the arguments can't be written; a cancelled call reads none.</summary>
        private async Task<RpcMessage> CallAsync(
            RpcMethod method,
            object?[] arguments,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfClosed();
            return await _connection
                .CallAsync(
                    _connection.NextId(),
                    _prefix + method.Name,
                    method.WriteArguments(arguments),
                    items: null,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        /// <summary>Fails a new call before it writes its arguments, while the owner refuses it or once it has ended.</summary>
        private void ThrowIfClosed()
        {
            if (_refusal?.Invoke() is { } reason)
                throw new CSharpScriptConnectionLostException(reason);
            _connection.ThrowIfEnded();
        }
    }
}

/// <summary>
/// Admits calls into a target until it closes. Closing completes once the admitted calls are answered.
/// </summary>
internal sealed class CallGate
{
    private readonly Lock _lock = new();
    private int _admitted;
    private TaskCompletionSource? _closed;

    public bool TryEnter()
    {
        lock (_lock)
        {
            if (_closed is not null)
                return false;
            _admitted++;
            return true;
        }
    }

    /// <summary>The call's answer is written.</summary>
    public void Exit()
    {
        lock (_lock)
        {
            if (--_admitted == 0)
                _closed?.TrySetResult();
        }
    }

    /// <summary>Refuses new calls. Completes once those admitted have been answered.</summary>
    public Task CloseAsync()
    {
        lock (_lock)
        {
            _closed ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (_admitted == 0)
                _closed.TrySetResult();
            return _closed.Task;
        }
    }
}
