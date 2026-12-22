# Benchmarks

BenchmarkDotNet benchmarks of the editor and its C# scripts, in two tiers:

- **Core**: the cases marked `[Core]`, whose classes live in `Core/`. A few cases that catch large regressions and
  track the latency budgets of [the design](../design/design.md#12-budgets). The benchmark workflow compares them with
  the target branch on every pull request that changes the product, the benchmarks or the build, and posts the
  comparison, the budgets and the run's time.
- **Extended**: every other case, most of them in `Extended/`. CI only runs each once to prove that it still runs.
  Compare the ones of the area you change on your machine and paste the table into the pull request.

## Running

```sh
benchmarks/compare.sh core                                  # the core set against origin/main
benchmarks/compare.sh '*.HoverBenchmarks.*'                 # cases by BenchmarkDotNet filter
benchmarks/compare.sh '*.SearchBenchmarks.* *.ReplaceAllBenchmarks.*' origin/feat/search
```

`compare.sh` packs the target's packages outside the checkout, runs each case of both versions back to back in one
run and prints the comparison, the budgets of the cases that measure one, and the load average. A verdict needs the 95%
confidence intervals of the versions' process means to lie more than 10% apart.

Machines are shared: compare only within one paired run, never with numbers of another run, and rerun when the script
warns about the load. The script measures the working tree, uncommitted changes included, and packs the target
once per target commit, again only when one of its packages is missing.

Without a comparison: `dotnet run -c Release --project benchmarks/Darp.CodeEditor.Benchmarks -- --filter '*Scrolling*'`.
Every case once, as CI does: `-- --smoke`.

## Which extended cases to run

| If you change | Compare |
| --- | --- |
| C# scripts (`src/Darp.CodeEditor.CSharpScript*`) | `*.CSharpScriptBenchmarks.*` |
| The connection between an app and its scripts (`RpcConnection`, `RpcItemWriter`) | `*.BridgeStreamBenchmarks.*` |
| The connection to language servers (`LanguageClient/`, `src/Darp.CodeEditor.Lsp`) | `*.CompletionBenchmarks.* *.OccurrenceBenchmarks.* *.SemanticTokenBenchmarks.* *.CSharpScriptBenchmarks.*` |
| Completion, signature help, snippets (`Completion/`) | `*.Completion*Benchmarks.* *.SnippetBenchmarks.*` |
| Semantic tokens (`SemanticHighlighter`, `SemanticTokenLines`) | `*.SemanticTokenBenchmarks.* *.DenseTokenBenchmarks.*` |
| TextMate highlighting, languages, themes (`Highlighting/`, `Loading/`) | `*.HighlightingBenchmarks.* *.LoadBenchmarks.*` |
| Occurrence highlighting (`OccurrenceHighlighter`, `DocumentHighlights`) | `*.OccurrenceBenchmarks.*` |
| Diagnostics, squiggles, hover (`Diagnostics/`, `Popups/`) | `*.DiagnosticBatchBenchmarks.* *.HoverBenchmarks.*` |
| Scroll bars and their marks (`Scrolling/`) | `*.ScrollBarMarkBenchmarks.*` |
| Rendering and layout of the text view | `*.DenseTokenBenchmarks.* *.DiagnosticBatchBenchmarks.* *.ScrollBarMarkBenchmarks.*` |
| Editing, brackets, indentation, line commands (`Editing/`, `Commands/`) | `*.EditingBenchmarks.* *.BracketMatchingBenchmarks.* *.LineCommandBenchmarks.*` |
| Search and replace (`Search/`) | `*.SearchBenchmarks.* *.ReplaceAllBenchmarks.*` |
| Documents, snapshots, positions (`CodeDocument`, `TextSnapshot`, `SnapshotEdits`) | `*.DocumentBenchmarks.* *.MapToCurrentBenchmarks.*` |

## Adding a case

New cases go to `Extended/`, without a category. Prefer a method or a parameter on an existing class, or a change to an
existing case, over a new class.

A case joins the core set only when its pull request says why: a budget or a hot path that no core case covers. It also
shows that no core case already catches the same regression and that the case can't be merged into one, and what it
adds to the core run's time. A core case carries `[Core]`, and its class lives in `Core/`: a core run builds the target
branch from `Core/` and the shared files alone, so that extended cases that use new members can't break it.

When the target branch lacks a member that a case uses, mark the class `[NotInBaseline]` and wrap its file in
`#if !BENCHMARK_BASELINE`, and remove both once the target branch has the member.

## Core time budget

A core run should execute its benchmarks in about 6 minutes (`CoreAttribute.TimeBudget`). The report shows the run's
time against it. Going over fails nothing; it is the time to make a core case cheaper or to move one out.
