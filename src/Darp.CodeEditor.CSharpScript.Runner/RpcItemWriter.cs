using System.Buffers;
using Nerdbank.MessagePack;
using PolyType;

namespace Darp.CodeEditor.CSharpScript.Runner;

/// <summary>
/// Sends the items of a stream that this end answers. The caller has room for <see cref="Window"/> items and says when
/// it has taken <see cref="Grant"/> of them; the source is not asked for an item that has no room. The items that the
/// source has ready share a message, and they go out as soon as it has to wait.
/// </summary>
internal sealed class RpcItemWriter
{
    /// <summary>How many items the caller buffers at most.</summary>
    public const int Window = 256;

    /// <summary>
    /// How many items the caller takes before it says so. Less than <see cref="Window"/>, so that the source goes on
    /// while the message is on its way.
    /// </summary>
    public const int Grant = Window / 2;

    /// <summary>How many items share a message at most.</summary>
    public const int MaxBatch = 64;

    /// <summary>The size at which a message goes out without waiting for more items: other calls share the pipe.</summary>
    private const int FullBatchBytes = 64 * 1024;

    private readonly Func<ReadOnlyMemory<byte>, Task> _send;
    private readonly SemaphoreSlim _room = new(Window);

    /// <param name="send">Sends a message's items, one after another. Never throws, and copies them.</param>
    public RpcItemWriter(Func<ReadOnlyMemory<byte>, Task> send) => _send = send;

    /// <summary>The caller has taken <see cref="Grant"/> more items.</summary>
    public void AddRoom() => _room.Release(Grant);

    /// <summary>
    /// Sends <paramref name="items"/> until they end, fail or are cancelled. The items before a failure are sent.
    /// </summary>
    public async Task SendAsync<T>(IAsyncEnumerable<T> items, ITypeShape<T> shape, CancellationToken cancellationToken)
    {
        // The next call starts once this one yields: a source that never waits must not hold it up.
        await Task.Yield();
        var batch = new ArrayBufferWriter<byte>();
        int count = 0;
        // Of the whole items: one that fails to be written may leave a part behind them.
        int size = 0;
        IAsyncEnumerator<T> source = items.GetAsyncEnumerator(cancellationToken);
        await using (source.ConfigureAwait(false))
        {
            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!_room.Wait(0, CancellationToken.None))
                    {
                        await FlushAsync().ConfigureAwait(false);
                        await _room.WaitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    ValueTask<bool> next = source.MoveNextAsync();
                    if (!next.IsCompleted)
                        await FlushAsync().ConfigureAwait(false);
                    if (!await next.ConfigureAwait(false))
                    {
                        // A source that ends quietly once it is cancelled hasn't sent all its items.
                        cancellationToken.ThrowIfCancellationRequested();
                        break;
                    }
                    Append(source.Current);
                    if (count == MaxBatch || size >= FullBatchBytes)
                        await FlushAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                await FlushAsync().ConfigureAwait(false);
            }
        }

        void Append(T item)
        {
            var writer = new MessagePackWriter(batch);
            SessionWire.Serializer.Serialize(ref writer, item, shape, CancellationToken.None);
            writer.Flush();
            size = batch.WrittenCount;
            count++;
        }

        async Task FlushAsync()
        {
            if (count == 0)
                return;
            await _send(batch.WrittenMemory[..size]).ConfigureAwait(false);
            batch.ResetWrittenCount();
            (count, size) = (0, 0);
        }
    }
}
