using Darp.CodeEditor.CSharpScript.Runner;
using Microsoft.Extensions.Logging;
using PolyType;
using StreamJsonRpc;

[assembly: ExportRpcContractProxies]

namespace ConsumerWebHost;

/// <summary>The app's half of the bridge.</summary>
[JsonRpcContract, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
public partial interface IWebHostApp
{
    /// <summary>Receives what a script wrote.</summary>
    Task ReportAsync(string text, CancellationToken cancellationToken);
}

/// <summary>The session's half of the bridge, which this script API doesn't use.</summary>
[JsonRpcContract, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
public partial interface IWebHostSession;

/// <summary>What scripts see. It builds on a type of the logging abstractions, so loading it needs them.</summary>
public sealed class WebHostGlobals : ISupportExternalScope
{
    private readonly IWebHostApp _app;
    private readonly CancellationToken _stop;

    internal WebHostGlobals(IWebHostApp app, CancellationToken stop)
    {
        _app = app;
        _stop = stop;
    }

    /// <summary>The lowest level that the app logs, a type of the logging abstractions.</summary>
    public LogLevel Threshold => LogLevel.Warning;

    /// <summary>Tells the app the text.</summary>
    public Task ReportAsync(string text) => _app.ReportAsync(text, _stop);

    /// <inheritdoc />
    void ISupportExternalScope.SetScopeProvider(IExternalScopeProvider scopeProvider) { }
}

/// <summary>The session object.</summary>
public sealed class WebHostSession
    : IWebHostSession,
        IScriptSessionObject<WebHostSession, IWebHostApp>,
        IScriptGlobalsFactory<WebHostGlobals>
{
    private readonly IWebHostApp _app;

    private WebHostSession(IWebHostApp app) => _app = app;

    static WebHostSession IScriptSessionObject<WebHostSession, IWebHostApp>.Create(IWebHostApp app) => new(app);

    WebHostGlobals IScriptGlobalsFactory<WebHostGlobals>.CreateGlobals(CancellationToken stop) => new(_app, stop);
}
