# Language servers

A language server adds completion, signature help, hover, diagnostics, semantic colors and occurrence highlights. This
page shows how to use the servers that ship with your app, connect any other, configure it, follow its state and shut
it down. The editor connects to servers over stdio and uses the features each one offers. Diagnostics must be pushed
with `textDocument/publishDiagnostics`. For C# scripts, the `Darp.CodeEditor.CSharpScript` package brings its own
server: see [C# scripts](csharp-scripts.md).

Completion rows show what the server sends, as in VS Code: an item's label details, such as a method's parameters
after its name and a variable's type on the right, and deprecated items struck through.

## Use the servers that ship with your app

Two packages bring a server that ships with your app, so your users install nothing:

| Package | Server | Documents |
|---|---|---|
| `Darp.CodeEditor.Json` | `JsonLanguageServer`, VS Code's JSON language service | `CodeLanguage.Json`, and `CodeLanguage.Jsonc` for JSON with comments |
| `Darp.CodeEditor.Yaml` | `YamlLanguageServer`, yaml-language-server | `CodeLanguage.Yaml` |

Each creates a `LanguageServer` that works as any other on this page:

```csharp
--8<-- "bundled-servers.cs:json"
```

The servers check a document against the schema whose `FileMatch` matches its path, and against the schema that the
document names: with `$schema` in JSON, or a `# yaml-language-server: $schema=...` comment in YAML. A `JsonSchema`
comes from one of three sources:

```csharp
--8<-- "bundled-servers.cs:schemas"
```

| Source | Read |
|---|---|
| `avares://` | From your app's resources, when you create the server. Use it in a shipped app |
| `file://` | When the server needs it. After the file changes, call `NotifySettingsChanged()` |
| `Content` | Never: the server has the text, under the URI you choose |

Schemas on the web or on a network share don't load by their URI: pass their text as `Content`.

The servers run in their own processes, on a QuickJS executable that the packages put in `helpers/` next to your app,
for Windows, Linux and macOS on x64 and Arm64. Every way of publishing works, also a single file and NativeAOT.

To run the example:

```sh
dotnet run samples/docs/bundled-servers.cs
```

## Ship your own JavaScript server

A language server written in JavaScript ships with your app the same way, on the runtime of the JSON and YAML servers.
Reference `Darp.CodeEditor.BundledServers`, which the JSON and YAML packages bring too.

1. Bundle the server into one script, `server.js`, for example with esbuild:

    ```sh
    esbuild src/server.js --bundle --format=iife --platform=browser --target=es2022 --outfile=out/server.js
    ```

    The script has no Node.js APIs. It talks to the client through
    [the host interface](https://github.com/rosslight/Darp.QuickJs.Native#the-host-interface): `host.onmessage`,
    `host.send`, `host.readFile`, `host.log`, `host.exit`, `setTimeout`, `clearTimeout` and `console`. A server built on
    `vscode-languageserver` gets its connection from
    [`connection.js`](https://github.com/rosslight/Darp.CodeEditor/blob/main/src/Darp.CodeEditor.BundledServers/Server/connection.js):
    copy it next to your server and call `createHostConnection()`.

2. Ship the bundle with a `BundledServer` item. Its files go to `helpers/<Name>/` in the build and the publish, next
   to a single-file app. The build refuses a `Name` that is no folder name, `quickjs`, or the name of another bundle:

    ```xml
    <ItemGroup>
      <BundledServer Include="out/server.js" Name="my-server" />
    </ItemGroup>
    ```

3. Start it by its name. `BundledServer.Options` returns the `LanguageServerOptions` that run the bundle on the
   runtime for the user's machine; add what your server needs:

    ```csharp
    var server = new LanguageServer(
        BundledServer.Options("my-server") with
        {
            InitializationOptions = new JsonObject { ["greeting"] = "Hello" },
        }
    );
    ```

## Connect a server

This example connects VS Code's JSON server from npm, as any other server connects:

```sh
npm install -g vscode-langservers-extracted
```

On Windows, npm installs a `.cmd` script, so set `FileName` to its full path.

Describe the server, then let it create the document:

```csharp
--8<-- "language-server.cs:connect"
```

The process starts with the first document, and the UI never waits for it. Text and colors show at once, and language
features follow when the server answers. To start it earlier, call `StartAsync`, which throws with the reason if the
process doesn't start.

One server can serve several documents and languages. Give each open document of a server a different `filePath`, or
none. Servers use the path to find nearby files and configuration. The document never reads or writes that file.

To run the complete example:

```sh
dotnet run samples/docs/language-server.cs
```

## Configure a server

`LanguageServerOptions` describes the process and what to tell it:

| Option | Use |
|---|---|
| `FileName`, `Arguments` | The executable and its arguments, usually `--stdio` |
| `WorkingDirectory`, `EnvironmentVariables` | The process environment |
| `RootPath` | The workspace folder, if the server needs one |
| `InitializationOptions` | The `initializationOptions` of the `initialize` request |
| `Settings` | The app's settings, per section |
| `StandardError` | Each line that the server writes to standard error |

`Settings` receives a section, or `null` for all settings. It can run on any thread:

```csharp
--8<-- "language-server.cs:settings"
```

Answer both forms, because servers differ: VS Code's JSON server reads its settings only when the client sends all of
them, and the YAML server asks for its section. The JSON server also validates only when a setting turns that on.

Call `NotifySettingsChanged()` when the answers change.

## Follow its state

`State` is a `LanguageServerState`, for a status indicator. Changes are raised on the UI thread:

```csharp
--8<-- "language-server.cs:state"
```

| State | Meaning |
|---|---|
| `NotStarted` | No document needed the server yet |
| `Starting` | The process hasn't answered `initialize` yet |
| `Running` | The server answers requests |
| `Restarting` | It crashed or stopped answering, and a new process starts shortly |
| `Failed` | It failed too often in a row. `StartAsync` tries again |
| `Stopped` | The server was disposed |

Documents keep working when a server fails. They only lose language features until it runs again. Pass `StandardError`
to your log, because servers explain their failures there.

## Use diagnostics

`document.Diagnostics` holds the server's latest diagnostics, and `PropertyChanged` reports when they change. Each
one refers to the snapshot the server analyzed, so map its range before you use it in the current text:

```csharp
--8<-- "language-server.cs:diagnostic"
```

Each diagnostic has a `DiagnosticSeverity`: `Error`, `Warning`, `Information` or `Hint`. F8 skips hints. Use the severity
to summarize problems:

```csharp
--8<-- "language-server.cs:problems"
```

`Diagnostics` holds everything the server reported. Editors show at most 10,000 per document, the most severe first.

## Shut down

Keep one server for as long as your app needs it. Dispose its documents first, then the server. During normal use, stop
it gracefully:

```csharp
--8<-- "language-server.cs:stop"
```

In the app's exit handler, where only synchronous code runs, use `Dispose()`, which kills the process at once:

```csharp
--8<-- "language-server.cs:exit"
```

## Rules

- Create server documents with `server.CreateDocument`, not `CodeDocument.Create`.
- Give the documents of the JSON and YAML servers a `filePath`: schemas find their documents by it.
- Give each open document of a server a different `filePath`, or none.
- Answer the `null` section in `Settings` as well as named sections.
- Map a diagnostic's range with `MapToCurrent` before you select it.
- Dispose documents before their server: `DisposeAsync()` in normal use, `Dispose()` at app exit.
