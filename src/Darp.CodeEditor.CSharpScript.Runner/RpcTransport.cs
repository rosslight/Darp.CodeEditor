using System.Buffers;
using System.Buffers.Binary;
using Nerdbank.MessagePack;

namespace Darp.CodeEditor.CSharpScript.Runner;

/// <summary>What a message on a session's connection says.</summary>
internal enum RpcKind : byte
{
    /// <summary>Calls <see cref="RpcMessage.Method"/> with the payload's arguments.</summary>
    Call,

    /// <summary>A <see cref="Call"/> without an id or an answer.</summary>
    Notification,

    /// <summary>Answers a call with the payload's result.</summary>
    Result,

    /// <summary>Answers that the call failed, with a <see cref="RunFailure"/> as the payload.</summary>
    Failed,

    /// <summary>Answers that the call ended with a cancellation.</summary>
    Cancelled,

    /// <summary>Answers that the call was refused, as the session is closing.</summary>
    Refused,

    /// <summary>Asks the other side to cancel a call.</summary>
    Cancel,

    /// <summary>
    /// The next items of a call that streams, before its answer. The payload is one item after another, which are one
    /// at least.
    /// </summary>
    Items,

    /// <summary>Says that the caller has taken <see cref="RpcItemWriter.Grant"/> more items of a stream.</summary>
    Taken,
}

/// <summary>
/// One message: a call, its answer, a cancellation, or a part of a stream, for the call <paramref name="Id"/> of the
/// side that made it. The payload is MessagePack, which the connection reads and writes by the method's shape.
/// </summary>
internal sealed record RpcMessage(RpcKind Kind, long Id, string? Method = null, ReadOnlyMemory<byte> Payload = default);

/// <summary>Carries a session's messages, until the connection disposes it at its end. Tests put gates in it.</summary>
internal interface IRpcTransport : IDisposable
{
    /// <summary>Reads the next message: null once the other side has closed the connection.</summary>
    ValueTask<RpcMessage?> ReadAsync(CancellationToken cancellationToken);

    /// <summary>Writes a message, after any other write under way.</summary>
    /// <param name="message">The message.</param>
    /// <param name="cancellationToken">
    /// Drops the message while it waits for its turn; once begun, it is written whole.
    /// </param>
    ValueTask WriteAsync(RpcMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// Messages in frames: a 4-byte big-endian length, then the header <c>[kind, id, method]</c> and the payload.
/// </summary>
internal sealed class FramedTransport : IRpcTransport
{
    private readonly Stream _output;
    private readonly Stream _input;
    private readonly byte[] _length = new byte[sizeof(int)];
    private readonly SemaphoreSlim _writing = new(1, 1);

    /// <param name="output">Where this side writes, such as the other process's standard input.</param>
    /// <param name="input">What this side reads, such as the other process's standard output.</param>
    public FramedTransport(Stream output, Stream input)
    {
        _output = output;
        _input = new BufferedStream(input);
    }

    public async ValueTask<RpcMessage?> ReadAsync(CancellationToken cancellationToken)
    {
        int read = await _input
            .ReadAtLeastAsync(_length, _length.Length, throwOnEndOfStream: false, cancellationToken)
            .ConfigureAwait(false);
        if (read == 0)
            return null;
        if (read < _length.Length)
            throw new EndOfStreamException("The connection ended inside a message.");
        int length = BinaryPrimitives.ReadInt32BigEndian(_length);
        if (length < 0)
            throw new InvalidDataException($"The connection carries a frame of {length} bytes.");
        byte[] frame = new byte[length];
        await _input.ReadExactlyAsync(frame, cancellationToken).ConfigureAwait(false);
        return Decode(frame);
    }

    private static RpcMessage Decode(byte[] frame)
    {
        var reader = new MessagePackReader(frame);
        reader.ReadArrayHeader();
        var kind = (RpcKind)reader.ReadByte();
        long id = reader.ReadInt64();
        string? method = reader.ReadString();
        return new RpcMessage(kind, id, method, frame.AsMemory((int)reader.Consumed));
    }

    public async ValueTask WriteAsync(RpcMessage message, CancellationToken cancellationToken)
    {
        byte[] frame = Encode(message);
        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _output.WriteAsync(frame, CancellationToken.None).ConfigureAwait(false);
            await _output.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _writing.Release();
        }
    }

    public void Dispose()
    {
        foreach (Stream stream in (Stream[])[_output, _input])
        {
            try
            {
                stream.Dispose();
            }
            // Closing flushes, which fails once the other side has gone: the connection has ended either way.
            catch (Exception) { }
        }
    }

    private static byte[] Encode(RpcMessage message)
    {
        var header = new ArrayBufferWriter<byte>();
        var writer = new MessagePackWriter(header);
        writer.WriteArrayHeader(3);
        writer.Write((byte)message.Kind);
        writer.Write(message.Id);
        writer.Write(message.Method);
        writer.Flush();
        byte[] frame = new byte[sizeof(int) + header.WrittenCount + message.Payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, frame.Length - sizeof(int));
        header.WrittenSpan.CopyTo(frame.AsSpan(sizeof(int)));
        message.Payload.Span.CopyTo(frame.AsSpan(sizeof(int) + header.WrittenCount));
        return frame;
    }
}
