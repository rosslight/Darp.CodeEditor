#!/usr/bin/env bash
# Compares benchmarks of this working tree with a target ref, both measured in one BenchmarkDotNet run on this machine.
# Packs the target's packages outside this checkout, so that they build with the target's own build files, runs the
# selected cases of both versions in turn, and prints the comparison. See benchmarks/README.md.
#
# Usage: benchmarks/compare.sh <filter> [target-ref]
#   filter      core, for the core set, or BenchmarkDotNet filters, separated by spaces: '*.TypingBenchmarks.*'
#   target-ref  the commit to compare with; origin/main by default
set -euo pipefail

if [[ $# -lt 1 || $# -gt 2 ]]; then
    sed -n '6,8p' "${BASH_SOURCE[0]}" | cut -c3- >&2
    exit 2
fi
filter=$1
ref=${2:-origin/main}
repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
cd "$repo"

sha=$(git rev-parse --verify --quiet "$ref^{commit}") || {
    echo "Unknown ref '$ref': fetch it first." >&2
    exit 2
}
# A version per target commit: NuGet keeps the content of a version in its global folder for good.
version=0.0.0-baseline.g${sha:0:12}
feed=$repo/artifacts/benchmark-baseline

# Machines of agents are shared. A paired run cancels slow drifts, not other work that comes and goes during it.
load() { cut -d' ' -f1 /proc/loadavg 2>/dev/null || sysctl -n vm.loadavg | cut -d' ' -f2; }
cores=$(getconf _NPROCESSORS_ONLN)
start_load=$(load)
echo "Load average: $start_load on $cores cores."
if awk -v average="$start_load" -v cores="$cores" 'BEGIN { exit !(average > cores / 2) }'; then
    echo "warning: the machine is busy. Other work skews the timings: trust only large differences, or run again later." >&2
fi

# Both packages, so that a pack that failed halfway is done again.
if [[ ! -f $feed/Darp.CodeEditor.$version.nupkg || ! -f $feed/Darp.CodeEditor.CSharpScript.$version.nupkg ]]; then
    rm -rf "$feed"
    source=$(mktemp -d)
    trap 'rm -rf "$source"' EXIT
    git archive "$sha" | tar -x -C "$source"
    # From the target's folder, so that its global.json picks the SDK.
    (
        cd "$source"
        dotnet pack src/Darp.CodeEditor -c Release -o "$feed" "-p:Version=$version"
        dotnet pack src/Darp.CodeEditor.CSharpScript -c Release -o "$feed" "-p:Version=$version"
    )
    # The baseline packages of other targets take about 40 MB each.
    packages=$(dotnet nuget locals global-packages --list | sed 's/^global-packages: //')
    find "$packages/darp.codeeditor" "$packages/darp.codeeditor.csharpscript" -mindepth 1 -maxdepth 1 \
        -name '0.0.0-baseline.g*' ! -name "$version" -mtime +3 -exec rm -rf {} + 2>/dev/null || true
fi

read -ra filters <<<"$filter"
selection=(--filter "${filters[@]}")
[[ $filter == core ]] && selection=(--core)
results=BenchmarkDotNet.Artifacts/results
rm -rf "$results"
status=0
DARP_CODEEDITOR_BASELINE_VERSION=$version \
    dotnet run -c Release --project benchmarks/Darp.CodeEditor.Benchmarks -- "${selection[@]}" --join || status=$?

# The comparison, as the benchmark workflow posts it on a pull request.
report=BenchmarkDotNet.Artifacts/comparison.md
{
    cat "$results"/*-report-comparison.md 2>/dev/null || echo "No comparison: the run failed before it."
    if grep -q "Benchmarks with issues" "$results"/*-report-github.md 2>/dev/null; then
        echo
        echo "> A version could not be measured: see the run's output. When it is the target, it most likely lacks members these benchmarks use."
    fi
    for budgets in "$results"/*-report-budgets.md; do
        [[ -s $budgets ]] && echo && cat "$budgets"
    done
    echo
    echo "Load average: $start_load at the start, $(load) at the end, on $cores cores."
} >"$report"
echo
echo "Against $ref at ${sha:0:7}:"
echo
cat "$report"
exit $status
