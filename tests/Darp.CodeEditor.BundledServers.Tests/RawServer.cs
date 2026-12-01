using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace Darp.CodeEditor.BundledServers.Tests;

/// <summary>
/// A bundled server in its process, with a client that speaks the protocol message by message: for orders of messages
/// and URIs that the editor's client doesn't make, such as Windows paths on Linux. It answers the server's requests only
/// when a test does.
/// </summary>
internal sealed class RawServer : IAsyncDisposable
{
    private readonly Process _process;
    private int _lastId;

    public RawServer(string bundle)
    {
        var startInfo = new ProcessStartInfo(BundledServer.HostPath())
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "helpers", bundle, "server.js"));
        _process = Process.Start(startInfo) ?? throw new InvalidOperationException("The host did not start.");
        _process.ErrorDataReceived += (_, _) => { };
        _process.BeginErrorReadLine();
    }

    /// <summary>The messages that arrived while the client waited for another one.</summary>
    private List<JsonObject> Received { get; } = [];

    /// <summary>Initializes the server with schemas of the app, and tells it that it is initialized.</summary>
    public async Task InitializeAsync(params JsonObject[] schemas)
    {
        await RequestAsync(
            "initialize",
            new JsonObject
            {
                ["processId"] = null,
                ["rootUri"] = null,
                ["capabilities"] = new JsonObject { ["workspace"] = new JsonObject { ["configuration"] = true } },
                ["initializationOptions"] = new JsonObject { ["schemas"] = new JsonArray(schemas) },
            }
        );
        await NotifyAsync("initialized", new JsonObject());
    }

    public Task OpenAsync(string uri, string language, string text) =>
        NotifyAsync(
            "textDocument/didOpen",
            new JsonObject
            {
                ["textDocument"] = new JsonObject
                {
                    ["uri"] = uri,
                    ["languageId"] = language,
                    ["version"] = 0,
                    ["text"] = text,
                },
            }
        );

    /// <summary>Gives a document its new <paramref name="text"/> whole, as its <paramref name="version"/>.</summary>
    public Task ChangeAsync(string uri, int version, string text) =>
        NotifyAsync(
            "textDocument/didChange",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = version },
                ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = text }),
            }
        );

    public Task CloseAsync(string uri) =>
        NotifyAsync("textDocument/didClose", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri } });

    public Task NotifyAsync(string method, JsonObject parameters) =>
        SendAsync(
            new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = method,
                ["params"] = parameters,
            }
        );

    /// <summary>The result of a request, once it arrives.</summary>
    public async Task<JsonNode?> RequestAsync(string method, JsonObject parameters)
    {
        int id = ++_lastId;
        await SendAsync(
            new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = method,
                ["params"] = parameters,
            }
        );
        JsonObject answer = await NextAsync(message =>
            !message.ContainsKey("method") && message["id"]?.GetValue<int>() == id
        );
        return answer["result"];
    }

    /// <summary>The server's next request of <paramref name="method"/>, which waits for its answer.</summary>
    public Task<JsonObject> ServerRequestAsync(string method) =>
        NextAsync(message => message["method"]?.GetValue<string>() == method && message.ContainsKey("id"));

    /// <summary>Answers a request of the server with <paramref name="result"/>.</summary>
    public Task AnswerAsync(JsonObject request, JsonNode? result) =>
        SendAsync(
            new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = request["id"]?.DeepClone(),
                ["result"] = result,
            }
        );

    /// <summary>The messages of each diagnostics that the server published for <paramref name="uri"/> so far.</summary>
    public string[][] PublishedSoFar(string uri)
    {
        JsonObject[] published = [.. Received.Where(message => IsDiagnosticsOf(message, uri))];
        Received.RemoveAll(message => published.Contains(message));
        return [.. published.Select(Messages)];
    }

    /// <summary>The messages of each diagnostics that the server publishes for <paramref name="uri"/>, next.</summary>
    public async Task<string[]> DiagnosticsAsync(string uri)
    {
        return Messages(await NextAsync(message => IsDiagnosticsOf(message, uri)));
    }

    private static bool IsDiagnosticsOf(JsonObject message, string uri) =>
        message["method"]?.GetValue<string>() == "textDocument/publishDiagnostics"
        && message["params"]?["uri"]?.GetValue<string>() is { } published
        && Uri.UnescapeDataString(published).Equals(Uri.UnescapeDataString(uri), StringComparison.OrdinalIgnoreCase);

    private static string[] Messages(JsonObject published) =>
        [.. (published["params"]?["diagnostics"]?.AsArray() ?? []).Select(d => d?["message"]?.ToString() ?? "")];

    /// <summary>The position of <paramref name="offset"/> in <paramref name="text"/>, as the protocol counts.</summary>
    public static JsonObject At(string uri, string text, int offset)
    {
        int lineStart = offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;
        return new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject
            {
                ["line"] = text[..offset].Count(c => c == '\n'),
                ["character"] = offset - lineStart,
            },
        };
    }

    public async ValueTask DisposeAsync()
    {
        _process.Kill();
        await _process.WaitForExitAsync();
        _process.Dispose();
    }

    /// <summary>The first message, received earlier or next, that <paramref name="matches"/>.</summary>
    private async Task<JsonObject> NextAsync(Func<JsonObject, bool> matches)
    {
        if (Received.FirstOrDefault(matches) is { } earlier)
        {
            Received.Remove(earlier);
            return earlier;
        }
        while (true)
        {
            JsonObject message = (await ReceiveAsync()).AsObject();
            if (matches(message))
                return message;
            Received.Add(message);
        }
    }

    private async Task SendAsync(JsonObject message)
    {
        byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString());
        Stream input = _process.StandardInput.BaseStream;
        await input.WriteAsync(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
        await input.WriteAsync(body);
        await input.FlushAsync();
    }

    private async Task<JsonNode> ReceiveAsync()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        Stream output = _process.StandardOutput.BaseStream;
        var header = new List<byte>();
        byte[] one = new byte[1];
        while (header.Count < 4 || header[^4..] is not [(byte)'\r', (byte)'\n', (byte)'\r', (byte)'\n'])
        {
            await output.ReadExactlyAsync(one, timeout.Token);
            header.Add(one[0]);
        }
        string text = Encoding.ASCII.GetString([.. header]);
        int length = int.Parse(text["Content-Length:".Length..text.IndexOf('\r')].Trim());
        byte[] body = new byte[length];
        await output.ReadExactlyAsync(body, timeout.Token);
        return JsonNode.Parse(body) ?? throw new InvalidDataException("A message was null.");
    }
}
