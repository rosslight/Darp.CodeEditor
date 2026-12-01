# Contributing

## Tests

The packages target .NET 10 and .NET 11 and build with the .NET 11 SDK; everything else targets .NET 11. `dotnet test`
runs the tests, on the packages' .NET 11 build; `prove.sh` below runs their .NET 10 build in an app. The tests also run
as a NativeAOT app, which shows failures that only NativeAOT has. Publish the tests and the fixture processes they start
into one folder, for any runtime identifier, then run the executable. `NativeAotTests.proj` publishes them in one call,
side by side:

```sh
dotnet publish tests/NativeAotTests.proj -c Release -r linux-x64 -o artifacts/aot-tests
artifacts/aot-tests/Darp.CodeEditor.Tests
```

The tests of C# scripts publish into a folder of their own, with their fixture, and run against the published server:

```sh
dotnet publish tests/NativeAotScriptTests.proj -c Release -r linux-x64 -o artifacts/aot-script-tests
artifacts/aot-script-tests/Darp.CodeEditor.CSharpScript.Tests
```

`tests/Darp.CodeEditor.PackageConsumer` proves the NuGet packages as a customer uses them. It is outside the solution:
`prove.sh <rid>` packs them, copies the consumer to a temporary folder outside this repository's MSBuild imports, and
builds, publishes and runs it in each way an app ships: framework-dependent, self-contained and NativeAOT. A trimmed and
a single-file publish must leave C# scripts out with a warning. On Linux it runs the apps that need no installed .NET
with it hidden, which needs bubblewrap (`bwrap`).

## Sample app

[`samples/Darp.CodeEditor.Sample`](samples/Darp.CodeEditor.Sample) shows how an app uses the API.
`dotnet run --project samples/Darp.CodeEditor.Sample` runs it; its README says how to publish it as NativeAOT.

## Documentation

The [guides](https://rosslight.github.io/Darp.CodeEditor/) are in `docs/` and built with Zensical. A pull request that
changes public behavior updates the page that describes it.

```sh
uv tool install zensical==0.1.3
zensical serve
```

C# examples are regions of the single-file apps in `samples/docs`, which a page includes by file and region name. CI
compiles the apps and builds the site, so a broken example, region or internal link fails the pull request.

## Benchmarks

Each pull request that changes the product compares a small core set of benchmarks with its target branch. The other
benchmarks run on your machine: compare the ones of the area you change with `benchmarks/compare.sh` and paste the table
into the pull request. [`benchmarks/README.md`](benchmarks/README.md) says which to run and when a new case may join the
core set.
