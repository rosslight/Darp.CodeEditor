# C# scripts

Your app defines what its scripts can see. The editor checks scripts against that definition, the C# server compiles
them, and a separate process runs them. This page shows how to set that up in a JIT or NativeAOT app.

The examples on this page compile, but scripts run only once their parts are in the projects below. The
[sample app](https://github.com/rosslight/Darp.CodeEditor/tree/main/samples/Darp.CodeEditor.Sample) runs scripts in its
Typed globals, Talk to the app and Failures samples:

```sh
dotnet run --project samples/Darp.CodeEditor.Sample
```

## Set up the projects

A script API has two sides. Only the bridge crosses between the app and the process that runs scripts:

| Project | Holds | Analysed for NativeAOT |
|---|---|---|
| Bridge | The two interfaces between the app and the session, and the data they exchange | Yes |
| Runner side | The session object, the globals and any drivers | No: it may use reflection or native interop |
| App | Editors, the app's half of the bridge, and the calls that start scripts | Yes |

A script API without reflection-heavy drivers may keep the bridge and the runner side in one project.

The bridge and the runner side reference `Darp.CodeEditor.CSharpScript.Runner.Abstractions`, which holds what they use,
generates the bridge's proxies and keeps the editor and Avalonia out of what scripts compile against. The app references
the runner package and marks what scripts may use: both projects, and any package that scripts use directly:

```xml
<ItemGroup>
  <PackageReference Include="Darp.CodeEditor.CSharpScript.Runner" />
  <ProjectReference Include="..\MyApp.Bridge\MyApp.Bridge.csproj" CSharpScriptReference="true" />
  <ProjectReference Include="..\MyApp.RunnerSide\MyApp.RunnerSide.csproj" CSharpScriptReference="true" />
  <PackageReference Include="Microsoft.Data.Sqlite" CSharpScriptReference="true" />
</ItemGroup>
```

The package references leave out `Version`, as under central package management. Without it, add a version to each.

A marked package without assemblies of its own, such as `Microsoft.Data.Sqlite`, stands for the packages it depends on
directly. A publish restores the marked projects and packages together, so marked references that can't share a version
of a dependency fail it. So does a marked reference that needs another shared framework, such as ASP.NET Core, or a
newer version of a package of the bridge than the runner loads. The app itself may run on one: scripts then use a marked
package that the framework also has, such as `Microsoft.Extensions.Logging.Abstractions`, from the framework, as the app
does. NuGet warns about such a reference with `NU1510`, an error under `TreatWarningsAsErrors`: add `NoWarn="NU1510"` to
it.

## Define the script API

The bridge's interfaces are `partial` and need `[ScriptBridge]` and
`[GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]`. `[ScriptBridge]` generates each interface's proxy
at build time, so a NativeAOT app calls the other side without reflection. A method returns `Task`, `Task<T>`,
`ValueTask` or `ValueTask<T>`, `IAsyncEnumerable<T>` for a stream, or `void` for a notification without an answer; the
build fails with `DARPCS101` for anything else.

The other side reads a stream with `await foreach`. Items that are ready travel together, a lone item goes out as soon
as the source awaits the next one, and a slow reader makes the source wait. A source that blocks its thread holds its
items back. Leaving the loop cancels the source's token and waits until the source has ended, so the source must pass
that token to everything it waits for.

```csharp
--8<-- "csharp-scripts.cs:bridge"
```

The session object lives in the runner, once per session, and holds what the session's scripts share. It creates the
globals of each run, once per kind of script, and can end each run with the factory's `EndRunAsync`, after the globals
are disposed: it learns the run's failures and whether a stop was requested, can release what creating the globals
acquired, and what it throws joins the run's `Completion`. The public members of the globals are what scripts see, so implement
`Create`, the factories, `EndRunAsync` and any disposal explicitly:

```csharp
--8<-- "csharp-scripts.cs:runner-side"
```

The app implements its half of the bridge, which scripts call. Calls arrive on any thread:

```csharp
--8<-- "csharp-scripts.cs:app-side"
```

## Define what scripts see

One `CSharpScriptServer` serves the whole app: one process that checks and compiles every script. An environment says
what one kind of script sees, and its type argument, the globals type, names the kind:

```csharp
--8<-- "csharp-scripts.cs:environment"
```

A script sees:

- **The globals:** their public members, without qualification.
- **Assemblies:** .NET's, the globals type's, and those of the marked references, which `References` can narrow by
  assembly name. What they depend on binds their signatures, but scripts can't name it. A name in `References` that is
  neither .NET's nor marked, or a globals type whose assembly isn't marked, makes `CreateDocument` throw an
  `ArgumentException`.
- **Namespaces:** the .NET SDK's implicit usings, such as `System`, `System.Linq` and `System.Threading.Tasks`, and
  those in `Imports`.
- **Language:** the latest C#, with nullable reference types on. `LanguageVersion` and `Nullable` change that.
- **Compiler arguments:** `CompilerArguments` passes csc's arguments as they are, such as `-nowarn:CS0168` or
  `-optimize+`, after `LanguageVersion` and `Nullable`. They are for advanced uses, so use them with care. Relative
  paths start at the app's folder, and an argument that adds a reference or a source file is an error.

To check scripts with an analyzer, mark its reference with `CSharpScriptAnalyzer="true"`: it then checks the scripts
of every environment, not the app, and the arguments configure it. BannedApiAnalyzers, for example, reports calls to
the APIs that `BannedSymbols.txt` lists:

```xml
<PackageReference Include="Microsoft.CodeAnalysis.BannedApiAnalyzers" CSharpScriptAnalyzer="true" />
<None Include="BannedSymbols.txt" CopyToOutputDirectory="PreserveNewest" />
```

```csharp
--8<-- "csharp-scripts.cs:analyzers"
```

A marked project ships only its own DLL, to `helpers/script-analyzers/<project name>/`, so the app copies what its
analyzer needs at run time next to it; a package ships its dependencies itself:

```xml
<None Include="path/Utility.dll" Link="helpers/script-analyzers/MyAnalyzer/Utility.dll"
      CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
```

`#r`, `#load` and `#line` are compile errors, so a script uses only what its environment gives it.

The server's process starts with the first document or compilation. Call `StartAsync` to start it earlier, and bind
`State` for a status indicator, as for a [language server](language-servers.md).

## Edit a script

The server creates the documents of an environment, which editors show like any other:

```csharp
--8<-- "csharp-scripts.cs:edit"
```

Dispose documents when the user closes them, and the server when the app exits: `DisposeAsync()` in normal use,
`Dispose()` in the app's exit handler.

Completion, hover, signature help, diagnostics and semantic colors follow the environment:

- **Completion** orders items that match equally well, and all of them before anything is typed, in groups: the
  script's variables, then named arguments, fields and properties, methods (the type's own, then inherited ones, then
  those that every object has), extension methods, and types and keywords. The type of each variable and property and
  the return type of each method show on the right. Once a name is typed, it also lists types and extension methods from
  namespaces that the script doesn't import, and accepting one adds its `using`.
- **Accepting:** Roslyn's commit characters accept the selected item, so typing `.` accepts a member and lists its
  members. A named argument, such as `amount:`, brings its colon, and a colon typed after it stays single. In a
  documentation comment, `<` lists the tags, and in an interpolation `:` lists formats, as in
  `$"{DateTime.Now:yyyy}"`. Obsolete members are struck through.
- **Calls:** accepting a method adds its parentheses and opens signature help. A generic method that can't infer its
  type arguments, such as `Enum.Parse<TEnum>`, asks for them first: `Parse<|>()`.
- **Signature help** shows one signature at a time, in calls and constructors, `this(` and `base(` initializers,
  attributes with their named arguments, indexers, collection initializers and type argument lists.
- **Docs:** hover shows the symbol as code, then its XML docs: the summary, parameters, type parameters, returns, value,
  exceptions, remarks, examples with their code blocks, and what to see also, with web pages as links. A constructor
  without docs, such as one the compiler adds, shows its type's. Hover,
  completion's details and signature help show the docs of .NET's members and of the marked references that have them, so set `GenerateDocumentationFile` to `true` in
  the script API's projects. Code in these popups wraps at any character, so long names fit.
- **Occurrences** of the symbol at the caret are found by symbol, not by name, with writes apart from reads.
- **Diagnostics** are the compiler's errors and warnings, and the analyzers'. In the hover, a code, such as `CS0103`,
  links to its page.
- **Semantic colors** mark static members and read-only fields with the `static` and `readonly` modifiers, which a
  color theme can color apart.

## Run a script

A session is one process, with one session object that its scripts share. Compile the document, start a session and
start the script in it:

```csharp
--8<-- "csharp-scripts.cs:run"
```

- **What runs:** `CompileAsync` compiles the text as it is at the call. Edits after it don't change what runs, and
  `compilation.Snapshot` is that text. To compile a string without a document, use
  `server.CompileAsync(environment, code)`.
- **The session side:** `session.Remote` calls the session object, such as for the script API's setup before scripts
  run.
- **Two kinds of token:** the token of `CompileAsync`, `StartAsync` and `StartScriptAsync` cancels only that step. It
  doesn't stop a run: a run that the runner has admitted starts, even when the token is cancelled while
  `StartScriptAsync` waits for the runner. `RunToEndAsync`'s token stops the run: it cancels the script's stop token,
  then waits for the end. One Stop button may pass its token to all of them.
- **Starting:** `StartScriptAsync` returns once the runner has accepted the run, without waiting for its globals.
  `run.Startup` completes once they exist and the runner calls the script. When the run ends before that, such as when
  creating the globals throws, it fails as `Completion` does.
- **Stopping:** with `killSessionAfter`, a script that doesn't stop in time gets the whole session killed. `StopAsync`
  stops a run without a token.
- **Results:** a script's return value is ignored. Results go through the bridge.
- **Overlapping runs:** a session can run several scripts at once, each with its own input and kind of globals.
- **Starting early:** a session takes about 100 ms to answer. Start one when a page opens, to hide that wait.
- **Isolation:** a kill or a crash takes only its own session down. A session is not a security sandbox.

## Failures and the end of a session

Each outcome other than a normal end has its own signal:

| What happened | What the app gets |
|---|---|
| The script doesn't compile | No `compilation.Script`, and the errors in `compilation.Diagnostics` |
| The script, its globals or the session object's `EndRunAsync` threw | `CSharpScriptException` from the run |
| The session object threw in `Create`, or in a call through `Remote`, also in a callback that a script left | `CSharpScriptException` from `StartAsync` or the call |
| A session object's method, called through `Remote`, cancelled itself | `OperationCanceledException` from the call |
| Disposing the session object threw | Nothing thrown: `session.Exited` holds it as `DisposeException` |
| The script ended with `OperationCanceledException` after its stop token was cancelled | `OperationCanceledException`. A script that catches it and returns completes normally |
| The app threw in a call from a script or the session object | `ScriptBridgeException` in the runner, with the app's exception type, message and stack trace |
| The session's process ended first: killed, crashed or out of time | `CSharpScriptConnectionLostException`, and the reason in `session.Exited` |

```csharp
--8<-- "csharp-scripts.cs:failures"
```

A `CSharpScriptException` has the type, message and stack trace of the script's exception. `ScriptPosition` is the
start of the statement that threw in the script's own code, and null for a failure outside it, such as in the session
object.

A compile error and `ScriptPosition` point into the text that was compiled: the diagnostic's `Snapshot`, and
`ScriptSnapshot`. Map the place with the document that was compiled, as the user may have typed since, and select it
only while the editor shows that document:

```csharp
--8<-- "csharp-scripts.cs:select"
```

When the process ends, `session.Exited` completes before the runs and calls that fail for it throw
`CSharpScriptConnectionLostException`. It gives the reason, `Disposed`, `Killed`, `StopTimedOut`, `Crashed` or
`DisposeTimedOut`, with the exit code and the last 100 lines of standard error.

`DisposeAsync` first refuses the app side's calls in progress: the scripts that made them get
`CSharpScriptConnectionLostException` at once, and their tokens are cancelled. Then it stops every run, cancels the
streams that the app reads from `session.Remote`, whose readers get `CSharpScriptConnectionLostException`, waits for the
calls on it in progress, disposes the session object and ends the process. It doesn't throw for failures in the runner.
`KillAsync` ends the process at once, and cancels the app side's calls in progress. Neither waits for the
app side's methods: one may await either, and may still be running after either has returned. Once disposing has begun, new runs and calls on `session.Remote` fail while `Exited` is still pending, so
stop using the session then. A session that has ended doesn't restart, so start a new one.

## Output and child programs

`CSharpScriptSessionOptions.Output` receives each line that the process writes, on any thread. A slow callback delays
nothing, and keeps the newest 10,000 lines waiting.

A program that a script starts reads an empty standard input, and what it prints arrives in `Output` unless the script
redirects it. It can't touch the connection to the app. A child that outlives the session doesn't hold up `Exited`.

## Publish

A published app ships the C# server and the runner, the helpers, next to it, with one .NET runtime for both where it
can. Scripts use the app's DLLs, or under NativeAOT an untrimmed copy of the marked references, whose package versions
NuGet resolves for them alone. An app with C# scripts publishes in one of three ways:

| The app sets | The helpers run on | Scripts use |
|---|---|---|
| Nothing: framework-dependent | The installed .NET that runs the app | The app's DLLs |
| `SelfContained=true` | `dotnet/`, which the app runs on too | The app's DLLs |
| `PublishAot=true` | `dotnet/`, a runtime of their own | `helpers/script-api/` |

```text
MyApp/
  MyApp               and its DLLs, the marked references among them
  helpers/
    csharp-server/
    csharp-runner/
    framework-docs/   the XML docs of .NET and its other shared frameworks
    script-api/       for a NativeAOT app
    script-analyzers/ the references marked CSharpScriptAnalyzer
  dotnet/             for a self-contained or NativeAOT app
```

A self-contained app is published framework-dependent on `dotnet/`, with an app host that looks only there.
Set `SelfContained`, `PublishAot`, `PublishTrimmed` and `PublishSingleFile` in the project, `Directory.Build.props`, a
publish profile or on the command line: the package reads them before `Directory.Build.targets`. An app with an
analyzer project among its references sets `PublishAot` in its project or a publish profile.

`PublishTrimmed=true` or `PublishSingleFile=true` without `PublishAot` publishes the app without the helpers, so its
scripts don't run, and warns with `DARPCS001`. If you ship the helpers yourself, add `DARPCS001` to `NoWarn`.

A publish for a runtime identifier gets the helpers' runtime, ReadyToRun compiler and app host from NuGet. To publish
with `--no-restore` and no package source, pass the same `-p:PublishReadyToRun=true` to the restore and the publish, or
`false`, which needs no compiler. The app's restore then puts all that the publish needs in the package cache, which must
still hold it. A NativeAOT app on another shared framework too is the exception: its script API needs the packages of
that framework that the app's restore skips, so put them in the cache first, as one online publish does.

```sh
dotnet publish -c Release -r linux-x64 -p:PublishAot=true
```

These settings shape what a publish ships:

- `CSharpScriptReference="true"` on each project or package reference that scripts use.
- `RuntimeIdentifier`, `SelfContained` and `PublishAot`, as for any app.
- `SatelliteResourceLanguages`, as for any app: `helpers/script-api/` ships resources in the same languages, and never
  the symbols of a package's native libraries, which only a native debugger reads.
- `PublishReadyToRun`: with a runtime identifier the helpers are compiled ReadyToRun unless it is `false`. `true`
  compiles the app too.
- `PublishCSharpScriptFrameworkDocs=false` leaves out the shared frameworks' XML docs, which a build reads from the SDK
  instead. Scripts then show docs only for the marked references that the app ships.

To ship less, `PublishReadyToRun=false` saves about 40 MB, and the helpers start slower;
`PublishCSharpScriptFrameworkDocs=false` saves about 30 MB, and hovers lose .NET's docs.

## Rules

- Mark the bridge, the runner side and every package that scripts use directly with `CSharpScriptReference="true"`.
- Mark the bridge's interfaces `partial`, `[ScriptBridge]` and
  `[GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]`.
- Pass the run's stop token to everything that waits.
- Stop a run with `RunToEndAsync`'s token or `StopAsync`: the token of `StartScriptAsync` only cancels starting.
- A callback that outlives its run may use only what outlives the run: the session object, not the run's globals.
- Map a compile error or a `ScriptPosition` with `MapToCurrent` of the compiled document, and select it only while the
  editor shows that document.
- Stop using a session once you dispose it. Check `session.Exited.IsCompleted` before reusing one, and start a new one
  after a kill or a crash.
