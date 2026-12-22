using System.Runtime.CompilerServices;
using Darp.CodeEditor.CSharpScript.Runner;
using PolyType;

namespace ScriptTests.Api;

/// <summary>An app side with a stream.</summary>
[ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
public partial interface IStreamApp
{
    /// <summary>Items that scripts and the session object read.</summary>
    IAsyncEnumerable<string> ReadAsync(int port, CancellationToken cancellationToken);
}

/// <summary>A session side with a stream.</summary>
[ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
public partial interface IStreamSession
{
    /// <summary>Counts until its reader leaves.</summary>
    IAsyncEnumerable<int> CountAsync(int from, CancellationToken cancellationToken);

    /// <summary>Reads the app's stream to its end, and returns how many items it had.</summary>
    Task<int> ReadToEndAsync(int port, CancellationToken cancellationToken);
}

/// <summary>A session object that streams, and reads the app's stream.</summary>
public sealed class StreamSession
    : IStreamSession,
        IScriptSessionObject<StreamSession, IStreamApp>,
        IScriptGlobalsFactory<StreamGlobals>
{
    private readonly IStreamApp _app;
    private volatile int _counted;

    private StreamSession(IStreamApp app) => _app = app;

    static StreamSession IScriptSessionObject<StreamSession, IStreamApp>.Create(IStreamApp app) => new(app);

    StreamGlobals IScriptGlobalsFactory<StreamGlobals>.CreateGlobals(CancellationToken stop) =>
        new(_app, stop, () => _counted);

    /// <inheritdoc />
    public async IAsyncEnumerable<int> CountAsync(
        int from,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        try
        {
            for (int i = from; ; i++)
            {
                yield return i;
                _counted = i;
                await Task.Delay(1, cancellationToken);
            }
        }
        finally
        {
            Console.WriteLine("The count has ended.");
        }
    }

    /// <inheritdoc />
    public async Task<int> ReadToEndAsync(int port, CancellationToken cancellationToken)
    {
        int items = 0;
        await foreach (string _ in _app.ReadAsync(port, cancellationToken))
            items++;
        return items;
    }
}

/// <summary>What scripts that read the app's stream see.</summary>
public sealed class StreamGlobals
{
    private readonly IStreamApp _app;
    private readonly CancellationToken _stop;
    private readonly Func<int> _counted;

    internal StreamGlobals(IStreamApp app, CancellationToken stop, Func<int> counted)
    {
        _app = app;
        _stop = stop;
        _counted = counted;
    }

    /// <summary>The app's stream, until the run is stopped.</summary>
    public IAsyncEnumerable<string> ReadAsync(int port) => _app.ReadAsync(port, _stop);

    /// <summary>Waits until the run is stopped, and then until the session object has counted ten more.</summary>
    public async Task EndOnceMoreAreCountedAsync()
    {
        await Task.Delay(Timeout.Infinite, _stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        int counted = _counted();
        while (_counted() < counted + 10)
            await Task.Delay(1, CancellationToken.None);
    }
}
