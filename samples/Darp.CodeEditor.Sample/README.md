# Darp.CodeEditor sample app

An Avalonia app that uses Darp.CodeEditor: a small catalog of samples in an IDE-like shell, one editor, and settings.
It is built on the Avalonia template, with FluentAvalonia for its look. It shows how to use the API, nothing else.

```sh
dotnet run --project samples/Darp.CodeEditor.Sample
```

## What it shows

Each sample is one class in `Samples/`, with a few documents as tabs. Its last tab, named after that class's file, shows
how the sample uses the editor in short C#: the calls that matter, in the order the app makes them. The app ships these
summaries, from `Samples/Summaries`, as Avalonia resources, and does not compile them.

| Sample | Where | API |
|---|---|---|
| Files | `Samples/FilesSample.cs` | a document with a file of the app's own: saving the text of a `TextSnapshot`, then `MarkUnmodified(snapshot)`; `IsModified` for its state; reloading when another program changes the file, with `Text` in one step that the user can undo, a bar to choose when the document has unsaved changes, and a deleted file. The editor watches no files: a `FileSystemWatcher` does, and the ⋯ menu changes or deletes the file as another program would |
| Languages | `Samples/LanguagesSample.cs` | `CodeDocument.Create` with the built-in `PlainText` and `Xml`, and INI as a `CodeLanguage` of the app's own, from a grammar and a configuration shipped as Avalonia resources |
| Read-only viewer | `Samples/ReadOnlyViewerSample.cs` | JSON that the app produced, in the editor with `IsReadOnly` |
| Schemas | `Samples/SchemasSample.cs`, `Shell/LanguageServers.cs` | documents of a language server (`CreateDocument`) with a `FilePath`; `Settings` that turn on the JSON server's checks, and `NotifySettingsChanged` once the schema is saved |
| Python | `Samples/PythonSample.cs` | Python as a `CodeLanguage` of the app's own, from VS Code's files shipped as Avalonia resources, served by Pyright |
| Typed globals, Talk to the app, Failures | `Samples/ScriptSample.cs`, `Darp.CodeEditor.Sample.ScriptApi` | C# script documents from `CSharpScriptServer.CreateDocument`, in a `CSharpScriptEnvironment` over a globals type that the project marks with `CSharpScriptReference`, with `CompilerArguments` for BannedApiAnalyzers, which the project marks with `CSharpScriptAnalyzer`; running them: `CompileAsync`, a session per sample from `CSharpScriptSession.StartAsync`, `StartScriptAsync`, `RunToEndAsync` with the Stop button's token, `Output`, and `KillAsync` to force a stop; the bridge, where scripts call the app (`AskAsync`, `NotifyAsync`) and read a stream of it (`ReadBookingsAsync`); a failure's `CSharpScriptException` with a link to its `ScriptPosition`, through `MapToCurrent` |

The shell, in `Shell/` and the window, shows what every sample shares:

| Where | API |
|---|---|
| `App.axaml` | `CodeEditorStyles` after the app's theme |
| `App.axaml.cs`, `MainViewModel.cs` | the app owns its language servers and its samples' documents, and disposes them when it exits |
| `Shell/LanguageServers.cs` | `LanguageServer` and its `LanguageServerOptions`: VS Code's JSON server, the YAML server and Pyright, found on `PATH`, with `StandardError` into the app's log; the C# script server; each server's `State` for the status bar and the settings |
| `Shell/SamplePage.axaml.cs` | one editor for every tab, with `SaveViewState` and `RestoreViewState`; the Problems panel from `Diagnostics`, selected with `MapToCurrent`; `Undo` and `Redo`; `OpenSearch`; go to line with `GetOffset`, `Selection` and `ScrollTo`; `Replace` at the selection; `CaretPosition` for the status bar |
| `MainWindow.axaml.cs` | the title bar, with `CanUndo` and `CanRedo`, Save for documents with a file, and the run button: Run, Stop, and a forced stop while stopping; the status bar, with the document's `Indentation` and its server's state |
| `Settings/EditorKeys.cs`, `Settings/SettingsView.axaml` | the editor's `KeyBindings`, each naming its command in `CommandParameter`, listed with their keys on the settings page; the Languages sample's last tab shows how an app changes a key by setting a binding's `Gesture` |
| `Shell/SamplePage.axaml`, `Settings/` | `WordWrap`, `ShowLineNumbers` and `FontSize`, from the title bar's View menu; the app's theme variant, which editors follow |

The Files sample keeps its `settings.json` in the app's folder of the local application data, such as
`~/.local/share/Darp.CodeEditor.Sample` on Linux, and creates it there when it is missing.

## Language servers

Besides its C# script server, the sample ships no language server. It looks for these on `PATH` when it starts, and
starts each one with the first document it serves:

| Documents | Server | npm package |
|---|---|---|
| JSON | `vscode-json-language-server` | `vscode-langservers-extracted` |
| YAML | `yaml-language-server` | `yaml-language-server` |
| Python | `pyright-langserver` | `pyright` |

```sh
npm install -g vscode-langservers-extracted yaml-language-server pyright
```

Without them the samples still work: their documents have colors and editing rules, and the status bar and the
settings page say which server is not installed, with the command that installs it. XML, INI and plain text have no
server. On Windows the sample also finds npm's `.cmd` scripts; that is untested.

The Schemas sample has a JSON schema, `Schemas/Pipeline.schema.json`, which `Pipeline.yaml` names in its first line. The
YAML server applies it again when you save the schema. `retries: 7` breaks a rule: see the squiggle and the entry in
Problems, hover it for the message, and press Ctrl+Space for the properties and values that fit.

## Publishing

One project, published both ways:

```sh
dotnet publish samples/Darp.CodeEditor.Sample -c Release -r linux-x64                      # JIT
dotnet publish samples/Darp.CodeEditor.Sample -c Release -r linux-x64 -p:PublishAot=true   # NativeAOT
```

CI publishes it as NativeAOT with `/warnaserror`. FluentAvalonia's theme styles the DataGrid, so the DataGrid's code
stays in the app with trim and AOT warnings, although the app shows none; the project file ignores those, and only
those.

Third-party notices: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
