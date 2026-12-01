---
name: darp-codeeditor
description: Darp.CodeEditor in Avalonia apps. Use when adding a CodeEditor, or working with its documents, language servers, C# scripts, saving, tabs or themes.
---

# Darp.CodeEditor

The app owns each `CodeDocument`: its text, undo history and diagnostics. A `CodeEditor` is a view of one document,
with its own caret, selection and scroll position.

Every member is documented in `lib/net10.0/Darp.CodeEditor.xml` in this package. Read a type's `<remarks>` before using
it in a way this page does not cover. Task guides for the latest release are at
<https://rosslight.github.io/Darp.CodeEditor/llms.txt>. Where they differ, the XML documentation matches the installed
version.

## Add an editor

Add the styles once, after the app's theme:

```xml
<Application xmlns:ce="using:Darp.CodeEditor" ...>
  <Application.Styles>
    <FluentTheme />
    <ce:CodeEditorStyles />
  </Application.Styles>
</Application>
```

Place the editor in a view:

```xml
<ce:CodeEditor Name="Editor" />
```

Create a document and show it:

```csharp
CodeDocument document = CodeDocument.Create(CodeLanguage.Json, """{ "name": "value" }""");
Editor.Document = document;
```

The built-in languages are `PlainText`, `Json`, `Jsonc` (JSON with comments), `Xml` and `Yaml`. For another language, create one
`new CodeLanguage(id, grammarUri, configurationUri)` from a VS Code extension's files and share it between documents.

## Documents

- **Lifetime:** dispose a document when the user closes it for good, including one without a server. Keep it across
  tab switches, so its undo history survives.
- **Tabs:** when one editor shows several documents, call `SaveViewState()` before switching and `RestoreViewState()`
  after switching back.
- **Threads:** use the editor and change documents on the UI thread. Read `CurrentSnapshot` from any thread.
- **Text changes:** listen to `TextChanged`, then read the text when needed. Each `Text` read copies the whole text.
- **Edits:** use `Replace(range, text)` for a change at a position. Editors keep their scroll position, and a caret
  after the range moves with the text.

The app reads and writes files itself. Save from a snapshot, so edits made during the write aren't marked as saved:

```csharp
TextSnapshot snapshot = document.CurrentSnapshot;
await File.WriteAllTextAsync(path, snapshot.GetText());
document.MarkUnmodified(snapshot);
```

If `MarkUnmodified` returns `false`, the text changed during the write, so save again.

## Language servers

A server provides completion, hover, signature help and diagnostics for the documents it creates:

```csharp
var server = new LanguageServer(new LanguageServerOptions
{
    FileName = serverPath,
    Arguments = ["--stdio"],
    StandardError = line => Trace.WriteLine(line, "language-server"),
});
CodeDocument document = server.CreateDocument(CodeLanguage.Json, text, filePath);
```

- The process starts with the first document and restarts after a crash. Bind `State` for a status indicator.
- Give each open document of a server a different `filePath`, or none.
- Keep one server for as long as the app needs it. Dispose its documents, then the server: `DisposeAsync()` during
  normal use, `Dispose()` in the app's exit handler.

Servers for JSON and YAML ship with the app, from `Darp.CodeEditor.Json` and `Darp.CodeEditor.Yaml`, so users install
nothing. Each `Create` returns a `LanguageServer`:

```csharp
LanguageServer json = JsonLanguageServer.Create([
    new JsonSchema(new Uri("avares://MyApp/Schemas/settings.schema.json")) { FileMatch = ["settings.json"] },
]);
CodeDocument document = json.CreateDocument(CodeLanguage.Json, text, filePath);
```

- `YamlLanguageServer.Create(schemas)` takes the same `JsonSchema`s. Documents of `CodeLanguage.Jsonc` may have
  comments.
- A schema's text comes from `avares://` when the server is created, from `file://` when the server needs it (call
  `NotifySettingsChanged()` after the file changes), or from `Content`. Schemas on the web or a network share need
  `Content`.
- `FileMatch` matches the document's `filePath`.
- A JavaScript language server of the app's own ships the same way: bundle it into one `server.js` that uses the host
  interface of Darp.QuickJs.Native, add `<BundledServer Include="out/server.js" Name="my-server" />` to the project,
  and start it with `new LanguageServer(BundledServer.Options("my-server") with { InitializationOptions = ... })`.
  Guide: <https://rosslight.github.io/Darp.CodeEditor/language-servers/#ship-your-own-javascript-server>.

## C# scripts

`Darp.CodeEditor.CSharpScript` edits and compiles scripts, and `Darp.CodeEditor.CSharpScript.Runner` runs them in a
separate process, a session. Guide: <https://rosslight.github.io/Darp.CodeEditor/csharp-scripts/>. The Typed globals,
Talk to the app and Failures samples of the sample app run scripts:
<https://github.com/rosslight/Darp.CodeEditor/tree/main/samples/Darp.CodeEditor.Sample>.

- **Projects:** a bridge project with two `[JsonRpcContract, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]`
  interfaces and `[assembly: ExportRpcContractProxies]`; a runner-side project with the session object and the globals.
  The app marks both with `CSharpScriptReference="true"`, and so each `PackageReference` that scripts use directly. With
  `GenerateDocumentationFile` in the script API's projects, hover and completion show their docs.
- **Session object:** implements the session side, `IScriptSessionObject<TSelf, TAppSide>` and one
  `IScriptGlobalsFactory<TGlobals, TInput>` per kind of script, explicitly. The globals' public members are what scripts
  see.
- **Editing:** one `CSharpScriptServer` per app. Per kind of script, an environment,
  `new CSharpScriptEnvironment<TGlobals> { Imports = [...] }`, then `server.CreateDocument(environment, text)`. Scripts
  see .NET's assemblies, the globals type's and the marked ones, which `References` narrows, and the SDK's implicit
  usings plus `Imports`. `#r`, `#load` and `#line` are compile errors.
- **Running:** `document.CompileAsync()` compiles the text at the call. Then
  `CSharpScriptSession.StartAsync<TAppSide, TSessionSide, TSessionObject>(...)`,
  `session.StartScriptAsync(script, input)` and `run.RunToEndAsync(stop, killSessionAfter)`. `session.Remote` calls the
  session object. The tokens of `CompileAsync`, `StartAsync` and `StartScriptAsync` only cancel that step;
  `RunToEndAsync`'s token or `run.StopAsync()` stops the run.
- **Failures:** compile errors leave `compilation.Script` null, with the errors in `compilation.Diagnostics`. A script's
  exception is `CSharpScriptException`; so is the session object's in a call through `Remote`. Its `ScriptPosition`, if
  it has one, is in `ScriptSnapshot`: map it with the compiled document's `MapToCurrent` only when that is the
  compilation's `Snapshot`, and select it only while the editor shows that document. A stopped run throws
  `OperationCanceledException`, or completes normally if the script caught it. The session object's disposal failure is
  `session.Exited`'s `DisposeException`. After `ConnectionLostException`, await `session.Exited` for the reason. A
  session doesn't restart: stop using it once disposing begins, and start a new one.
- **Publishing:** needs a `RuntimeIdentifier` and `PublishReadyToRun=true`, also in a NativeAOT app. A NativeAOT app, or
  one with `UseAppHost=false`, that publishes for another platform than the SDK's also sets `UseAppHost=true`.
  `PublishCSharpScriptFrameworkDocs=false` leaves out .NET's XML docs, 31 MB, which scripts then don't show.
- A callback that outlives its run may use only what outlives the run: the session object, not the run's globals.

## Look and keys

- Editors follow the app's theme variant. To change one editor, wrap it in a `ThemeVariantScope`, so its popups match.
- The editor handles plain Enter, Tab and Escape itself. Bind app shortcuts to other keys on its ancestors.
