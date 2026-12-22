using Darp.CodeEditor.CSharpScript.Runner;
using PolyType;

namespace Darp.CodeEditor.Benchmarks.ScriptApi;

/// <summary>
/// The app's half of the benchmarks' bridge: three ways to read the same messages, and how the reader answers.
/// </summary>
[ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
public partial interface IMessageApp
{
    /// <summary>One message for each call.</summary>
    Task<string> ReadMessageAsync(CancellationToken cancellationToken);

    /// <summary>Waits for a message, and returns it with those that are ready, up to <paramref name="max"/>.</summary>
    Task<string[]> ReadBatchAsync(int max, CancellationToken cancellationToken);

    /// <summary>The messages as a stream.</summary>
    IAsyncEnumerable<string> ReadStreamAsync(CancellationToken cancellationToken);

    /// <summary>The reader has a message that starts with <see cref="MessageSession.LastMark"/>.</summary>
    void LastArrived();
}

/// <summary>The session's half of the benchmarks' bridge.</summary>
[ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
public partial interface IMessageSession
{
    /// <summary>Reads the app's messages in the runner until the token is cancelled.</summary>
    Task ReadAsync(ReadMode mode, CancellationToken cancellationToken);
}

/// <summary>How the runner reads the app's messages.</summary>
public enum ReadMode
{
    /// <summary>A call for each message.</summary>
    Single,

    /// <summary>A call for each batch of the messages that are ready, up to 64.</summary>
    ManualBatch,

    /// <summary><c>await foreach</c> over the bridge.</summary>
    Stream,
}

/// <summary>The session object that reads the app's messages.</summary>
public sealed class MessageSession : IMessageSession, IScriptSessionObject<MessageSession, IMessageApp>
{
    /// <summary>Starts the last message of a burst.</summary>
    public const char LastMark = '!';

    private const int MaxBatch = 64;
    private readonly IMessageApp _app;

    private MessageSession(IMessageApp app) => _app = app;

    static MessageSession IScriptSessionObject<MessageSession, IMessageApp>.Create(IMessageApp app) => new(app);

    /// <inheritdoc />
    public async Task ReadAsync(ReadMode mode, CancellationToken cancellationToken)
    {
        switch (mode)
        {
            case ReadMode.Single:
                while (true)
                    Take(await _app.ReadMessageAsync(cancellationToken));
            case ReadMode.ManualBatch:
                while (true)
                {
                    foreach (string message in await _app.ReadBatchAsync(MaxBatch, cancellationToken))
                        Take(message);
                }
            case ReadMode.Stream:
                await foreach (string message in _app.ReadStreamAsync(cancellationToken))
                    Take(message);
                break;
        }

        void Take(string message)
        {
            if (message[0] == LastMark)
                _app.LastArrived();
        }
    }
}
