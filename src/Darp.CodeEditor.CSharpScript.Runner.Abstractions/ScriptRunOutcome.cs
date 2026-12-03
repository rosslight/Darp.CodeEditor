namespace Darp.CodeEditor.CSharpScript.Runner;

/// <summary>How a run ended, as <see cref="IScriptGlobalsFactory{TGlobals, TInput}.EndRunAsync"/> learns it.</summary>
/// <param name="Failures">
/// What creating the globals or the script threw, then what the stop token's callbacks and the disposal of the globals
/// threw: the run's failures, in the order of <c>CSharpScriptRun.Completion</c>. Empty when the run ended normally or
/// stopped. An <see cref="OperationCanceledException"/> that the script ended with after its stop token was cancelled
/// is a stop, not a failure.
/// </param>
/// <param name="StopRequested">
/// Whether the run's stop token was cancelled before its code ended: the app stopped the run, or the session ended. Also
/// true for a script that caught its cancellation and returned.
/// </param>
public sealed record ScriptRunOutcome(IReadOnlyList<Exception> Failures, bool StopRequested);
