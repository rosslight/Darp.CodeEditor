using Nerdbank.MessagePack;
using PolyType;

namespace Darp.CodeEditor.CSharpScript.Runner;

/// <summary>What the app asks of the runner itself, beside the script API's own bridge on the same connection.</summary>
[ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
internal partial interface IRunnerControl
{
    /// <summary>
    /// Creates the session object. What <c>Create</c> threw comes back as data: a thrown
    /// <see cref="OperationCanceledException"/> would otherwise arrive as a cancelled call.
    /// </summary>
    Task<RunFailure?> InitializeAsync();

    /// <summary>Accepts a run and starts it; returns without waiting for the globals.</summary>
    Task BeginAsync(RunRequest request);

    /// <summary>
    /// Waits until an accepted run's script starts: true, or false when the run ended without starting or was joined.
    /// </summary>
    Task<bool> StartupAsync(int id);

    /// <summary>Waits for the end of an accepted run.</summary>
    Task<RunOutcome> JoinAsync(int id);

    /// <summary>Cancels a run's stop token.</summary>
    Task StopAsync(int id);

    /// <summary>
    /// Refuses new calls, ends every run, cancels the streams, finishes the calls admitted, and disposes the session
    /// object.
    /// </summary>
    Task<RunFailure?> CloseAsync();
}

/// <summary>One run, with the compiled script and its input by value.</summary>
internal sealed record RunRequest(
    int Id,
    string Globals,
    string InputType,
    byte[] Input,
    byte[] Image,
    string EntryType,
    string EntryMethod
);

/// <summary>
/// A failure of a call or a run, as it crosses the connection; <paramref name="Run"/> is 0 when no frame of a script is
/// on its stack, always in the app.
/// </summary>
[GenerateShape]
internal sealed partial record RunFailure(string Type, string Message, string? Stack, int Run, int Line, int Column)
{
    /// <summary>A failure without a place in a script.</summary>
    public static RunFailure Of(Exception exception) => Of(exception, 0, 0, 0);

    /// <summary>A failure at a place in a script. Never throws: an exception that can't be read is its type alone.</summary>
    public static RunFailure Of(Exception exception, int run, int line, int column)
    {
        string type = exception.GetType().FullName ?? exception.GetType().Name;
        try
        {
            return new(type, exception.Message, exception.StackTrace, run, line, column);
        }
        // Its message or its stack threw.
        catch (Exception)
        {
            return new(type, "The exception can't be described.", null, run, line, column);
        }
    }
}

/// <summary>How a run ended, and whether its script started before.</summary>
internal sealed record RunOutcome(bool Started, bool Stopped, RunFailure[] Failures);

/// <summary>The session's connection, as both ends set it up.</summary>
internal static class SessionWire
{
    /// <summary>Control methods carry it, so that they can't collide with a script API's method.</summary>
    internal const string ControlPrefix = "darp/runner/";

    internal static readonly MessagePackSerializer Serializer = new();
}
