using Darp.CodeEditor.CSharpScript.Runner;

namespace Darp.CodeEditor.CSharpScript.Tests;

/// <summary>
/// Stops a message on its way, so that a test can force the order of two events on the pipe, and sees the transport
/// disposed, the last step of the end.
/// </summary>
internal sealed class GatedTransport : IRpcTransport
{
    private readonly IRpcTransport _inner;
    private readonly Func<RpcMessage?, Task>? _read;
    private readonly Func<RpcMessage, CancellationToken, Task>? _write;
    private readonly Func<RpcMessage, bool>? _drop;
    private readonly Action? _dispose;

    public GatedTransport(
        IRpcTransport inner,
        Func<RpcMessage?, Task>? read = null,
        Func<RpcMessage, CancellationToken, Task>? write = null,
        Func<RpcMessage, bool>? drop = null,
        Action? dispose = null
    )
    {
        _inner = inner;
        _read = read;
        _write = write;
        _drop = drop;
        _dispose = dispose;
    }

    public async ValueTask<RpcMessage?> ReadAsync(CancellationToken cancellationToken)
    {
        RpcMessage? message = await _inner.ReadAsync(cancellationToken);
        if (_read is not null)
            await _read(message);
        return message;
    }

    public async ValueTask WriteAsync(RpcMessage message, CancellationToken cancellationToken)
    {
        if (_write is not null)
            await _write(message, cancellationToken);
        if (_drop?.Invoke(message) is not true)
            await _inner.WriteAsync(message, cancellationToken);
    }

    public void Dispose()
    {
        _dispose?.Invoke();
        _inner.Dispose();
    }
}
