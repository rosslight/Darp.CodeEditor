using System.ComponentModel;
using PolyType;

namespace Darp.CodeEditor.CSharpScript.Runner;

/// <summary>
/// Marks an interface as one half of a script API's bridge, for which this package's generator writes the proxy that
/// calls across the process boundary, also in a NativeAOT app.
/// </summary>
/// <remarks>
/// <para>
/// Declare the interface <c>partial</c>, at namespace level, and mark it
/// <c>[GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]</c> as well: its shape copies the data.
/// </para>
/// <para>
/// Each method has a name of its own, no body and no <c>[MethodShape]</c>, and returns <see cref="Task"/>,
/// <see cref="Task{TResult}"/>, <see cref="ValueTask"/> or <see cref="ValueTask{TResult}"/>, or <see langword="void"/>
/// for a notification that nothing awaits. Its one <see cref="CancellationToken"/> parameter, if any, is no data: the
/// other side gets a token of its own, which is cancelled when the caller's is, and the call ends with the other side's
/// answer to that.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class ScriptBridgeAttribute : Attribute;

/// <summary>
/// A half of a bridge, with its proxy: the generator implements it for each interface marked
/// <see cref="ScriptBridgeAttribute"/>.
/// </summary>
/// <typeparam name="TSelf">The interface itself.</typeparam>
public interface IScriptBridge<TSelf> : IShapeable<TSelf>
    where TSelf : IScriptBridge<TSelf>
{
    /// <summary>Creates a proxy whose calls go through <paramref name="channel"/>.</summary>
    /// <param name="channel">The session's end of the connection.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    static abstract TSelf CreateProxy(IScriptBridgeChannel channel);
}

/// <summary>What a generated proxy calls through: the session's end of the connection.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IScriptBridgeChannel
{
    /// <summary>Calls a method of the other side and returns its result.</summary>
    /// <param name="method">The method's name.</param>
    /// <param name="arguments">The arguments, without the token.</param>
    /// <param name="cancellationToken">Cancels the call on the other side.</param>
    Task<TResult> CallAsync<TResult>(string method, object?[] arguments, CancellationToken cancellationToken);

    /// <summary>Calls a method of the other side that returns no result.</summary>
    /// <inheritdoc cref="CallAsync{TResult}"/>
    Task CallAsync(string method, object?[] arguments, CancellationToken cancellationToken);

    /// <summary>Calls a method of the other side without waiting for it.</summary>
    /// <param name="method">The method's name.</param>
    /// <param name="arguments">The arguments.</param>
    void Notify(string method, object?[] arguments);
}

/// <summary>
/// The app failed a call from the runner: its method threw. Scripts and the session object get it from the app side of
/// the bridge.
/// </summary>
public sealed class ScriptBridgeException : Exception
{
    internal ScriptBridgeException(string exceptionType, string message, string? stackTrace)
        : base(message)
    {
        RemoteExceptionType = exceptionType;
        RemoteStackTrace = stackTrace;
    }

    /// <summary>The full name of the exception type that the app's method threw.</summary>
    public string RemoteExceptionType { get; }

    /// <summary>The stack trace in the app.</summary>
    public string? RemoteStackTrace { get; }
}
