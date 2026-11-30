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

The bridge references `StreamJsonRpc`. The runner side references the bridge and `Darp.CodeEditor.CSharpScript.Runner`.
The app references the runner package and marks what scripts may use: both projects, and any package that scripts use
directly:

```xml
<PropertyGroup>
  <!-- Publishing compiles the C# helpers. It needs a RuntimeIdentifier too, also in a NativeAOT app. -->
  <PublishReadyToRun Condition="'$(_IsPublishing)' == 'true'">true</PublishReadyToRun>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Darp.CodeEditor.CSharpScript.Runner" />
  <ProjectReference Include="..\MyApp.Bridge\MyApp.Bridge.csproj" CSharpScriptReference="true" />
  <ProjectReference Include="..\MyApp.RunnerSide\MyApp.RunnerSide.csproj" CSharpScriptReference="true" />
  <PackageReference Include="Microsoft.Data.Sqlite" CSharpScriptReference="true" />
</ItemGroup>
```

The package references leave out `Version`, as under central package management. Without it, add a version to each.

A marked package without assemblies of its own, such as `Microsoft.Data.Sqlite`, stands for the packages it depends on
directly. Marked projects and packages are published once, together, so NuGet resolves one version of each dependency.
A marked reference that needs another shared framework, such as ASP.NET Core, or a newer version of a package of the
bridge than the runner loads, fails the publish.

## Define the script API

The bridge's interfaces need `[JsonRpcContract]` and `[GenerateShape]`, and its project needs
`[assembly: ExportRpcContractProxies]`. `StartAsync` checks for that line in every build, because a NativeAOT app would
otherwise fail on its first call.

```csharp
--8<-- "csharp-scripts.cs:bridge"
```

The session object lives in the runner, once per session, and holds what the session's scripts share. It creates the
globals of each run, once per kind of script. The public members of the globals are what scripts see, so implement
`Create`, the factories and any disposal explicitly:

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
- **Calls:** accepting a method brings its parentheses, with the caret between them and signature help open, or after
  them when the method takes no arguments. Only `(` accepts a method as it is typed, and it goes in once. A generic
  method whose type arguments its arguments can't give, such as `Enum.Parse<TEnum>`, brings `<>` first, with the caret
  between them, and Tab or `>` goes on to the arguments; `<` accepts it. A method goes in as its name before arguments
  that are already there, inside a word, in `nameof`, in documentation comments and after `+=` or `-=`.
- **Signature help** shows one signature at a time, in calls and constructors, `this(` and `base(` initializers,
  attributes with their named arguments, indexers, collection initializers and type argument lists.
- **Docs:** hover shows the symbol as code, then its XML docs. Hover, completion's details and signature help show the
  docs of .NET's members and of the marked references that have them, so set `GenerateDocumentationFile` to `true` in
  the script API's projects. Code in these popups wraps at any character, so long names fit.
- **Occurrences** of the symbol at the caret are found by symbol, not by name, with writes apart from reads.
- **Diagnostics** are the compiler's errors and warnings. In the hover, a compiler code, such as `CS0103`, links to
  its page.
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
| The script or its globals threw | `CSharpScriptException` from the run |
| The session object threw in `Create`, or in a call through `Remote`, also in a callback that a script left | `CSharpScriptException` from `StartAsync` or the call |
| A session object's method, called through `Remote`, cancelled itself | `OperationCanceledException` from the call |
| Disposing the session object threw | Nothing thrown: `session.Exited` holds it as `DisposeException` |
| The script ended with `OperationCanceledException` after its stop token was cancelled | `OperationCanceledException`. A script that catches it and returns completes normally |
| The session's process ended first: killed, crashed or out of time | `ConnectionLostException`, and the reason in `session.Exited` |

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
`ConnectionLostException`. It gives the reason, `Disposed`, `Killed`, `StopTimedOut`, `Crashed` or `DisposeTimedOut`,
with the exit code and the last 100 lines of standard error.

`DisposeAsync` stops every run, waits for the calls in progress, disposes the session object and ends the process. It
doesn't throw for failures in the runner. `KillAsync` ends the process at once. Once disposing has begun, new runs and
calls fail while `Exited` is still pending, so stop using the session then. A session that has ended doesn't restart,
so start a new one.

## Output and child programs

`CSharpScriptSessionOptions.Output` receives each line that the process writes, on any thread. A slow callback delays
nothing, and keeps the newest 10,000 lines waiting.

A program that a script starts reads an empty standard input, and what it prints arrives in `Output` unless the script
redirects it. It can't touch the connection to the app. A child that outlives the session doesn't hold up `Exited`.

## Publish

Publish with a runtime identifier. The app's output then has a `helpers` folder with one .NET runtime, the C# server,
the runner and the marked references. The helpers run on that runtime, so a NativeAOT or self-contained app needs no
.NET on the target machine:

```sh
dotnet publish -c Release -r linux-x64 -p:PublishAot=true
```

The helpers start from the target platform's .NET app host. The SDK brings its own platform's, and restore fetches
another only for an app that uses one. So a NativeAOT app, or one with `UseAppHost=false`, that publishes for another
platform than the SDK's, such as `win-arm64` on an x64 machine, also sets `UseAppHost=true`.

The runtime comes with .NET's XML docs, 31 MB, which a build reads from the SDK instead. To leave them out, set
`PublishCSharpScriptFrameworkDocs` to `false`: scripts then show docs for the marked references only.

## Rules

- Mark the bridge, the runner side and every package that scripts use directly with `CSharpScriptReference="true"`.
- Add `[assembly: ExportRpcContractProxies]` to the bridge's project.
- Pass the run's stop token to everything that waits.
- Stop a run with `RunToEndAsync`'s token or `StopAsync`: the token of `StartScriptAsync` only cancels starting.
- A callback that outlives its run may use only what outlives the run: the session object, not the run's globals.
- Map a compile error or a `ScriptPosition` with `MapToCurrent` of the compiled document, and select it only while the
  editor shows that document.
- Stop using a session once you dispose it. Check `session.Exited.IsCompleted` before reusing one, and start a new one
  after a kill or a crash.
