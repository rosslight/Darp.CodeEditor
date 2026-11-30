#!/usr/bin/env bash
# Proves the NuGet packages as a customer uses them, on this machine's platform: packs them, copies the consumer outside
# the repository's MSBuild imports, then builds it, publishes it in each way an app can ship, and runs it. Usage:
# prove.sh <rid> [empty work directory]. On Linux it needs bubblewrap (bwrap), which hides the installed .NET.
set -euo pipefail

rid=$1
repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
work=${2:-$(mktemp -d)}
extension=""
[[ $rid == win-* ]] && extension=.exe
# A new version each run: NuGet keeps the content of a version in its global folder for good.
version=0.0.0-consumer.$(date +%s)
dotnet_root=$(dirname "$(readlink -f "$(command -v dotnet)")")
if [[ $(uname) == Linux ]]; then
    bwrap=$(command -v bwrap) || { echo "prove.sh needs bubblewrap (bwrap) to hide the installed .NET." >&2; exit 1; }
fi

cp -R "$repo/tests/Darp.CodeEditor.PackageConsumer/." "$work/"
cp "$repo/global.json" "$work/"
dotnet pack "$repo/src/Darp.CodeEditor" -c Release -o "$work/feed" "-p:Version=$version"
dotnet pack "$repo/src/Darp.CodeEditor.CSharpScript" -c Release -o "$work/feed" "-p:Version=$version"
# Packing the runner builds its helper, which is no reference of the package and so needs a restore of its own.
dotnet restore "$repo/src/Darp.CodeEditor.CSharpScript.Runner.Process"
dotnet pack "$repo/src/Darp.CodeEditor.CSharpScript.Runner" -c Release -o "$work/feed" "-p:Version=$version"
cd "$work"
export DarpCodeEditorVersion=$version
DarpStreamJsonRpcVersion=$(sed -n 's/.*Include="StreamJsonRpc" Version="\([^"]*\)".*/\1/p' "$repo/Directory.Packages.props")
export DarpStreamJsonRpcVersion
dotnet build PayloadProbe -c Release -o out/probe

fail() {
    echo "$1" >&2
    exit 1
}

# Runs a command with no installed .NET in reach: no PATH and no DOTNET_ variables, and on Linux every folder of an
# installation hidden. Windows keeps its system variables, which its processes need.
without_dotnet() {
    if [[ $(uname) == Linux ]]; then
        local hide=() dir
        for dir in $(for dir in "$dotnet_root" /usr/share/dotnet /usr/lib/dotnet /usr/local/share/dotnet /etc/dotnet \
            /opt/dotnet "$HOME/.dotnet"; do [[ -d $dir ]] && readlink -f "$dir"; done | sort -u); do
            hide+=(--tmpfs "$dir")
        done
        env -i HOME="$HOME" PATH= "$bwrap" --dev-bind / / "${hide[@]}" -- "$@"
    else
        env $(env | sed -n 's/^\(DOTNET_[^=]*\)=.*/-u \1/p') PATH= "$@"
    fi
}

# A published app: the helpers in their folders and not beside the app, .NET's XML docs in theirs, app hosts for the
# helpers only with a dotnet folder, the given number of .NET runtimes, and a script API of its own for "api" or the
# app's DLLs for "shared".
expect_layout() {
    local out=$1 runtimes=$2 api=$3
    [[ -f $out/helpers/csharp-server/Darp.CodeEditor.CSharpScript.Server.dll ]] || fail "$out has no server."
    [[ -f $out/helpers/csharp-runner/Darp.CodeEditor.CSharpScript.Runner.Process.dll ]] || fail "$out has no runner."
    [[ ! -e $out/Microsoft.CodeAnalysis.dll && ! -e $out/Darp.CodeEditor.CSharpScript.Runner.Process.dll ]] ||
        fail "$out has the helpers' files beside the app."
    [[ -f $out/helpers/framework-docs/System.Runtime.xml ]] || fail "$out has no XML docs of .NET."
    [[ -z $(find "$out" -name System.Runtime.xml -not -path "*/helpers/framework-docs/*") ]] ||
        fail "$out has XML docs of .NET outside helpers/framework-docs."
    local found
    found=$(find "$out" -name System.Private.CoreLib.dll | wc -l)
    ((found == runtimes)) || fail "$out has $found .NET runtimes instead of $runtimes."
    if [[ -d $out/dotnet ]]; then
        [[ -f $out/helpers/csharp-server/Darp.CodeEditor.CSharpScript.Server$extension ]] ||
            fail "$out has no app host for the server."
        [[ $(ls "$out/dotnet/shared") == Microsoft.NETCore.App && $(ls "$out/dotnet/shared/Microsoft.NETCore.App" | wc -l) == 1 ]] ||
            fail "$out/dotnet has other runtimes than one Microsoft.NETCore.App."
    else
        [[ ! -e $out/helpers/csharp-server/Darp.CodeEditor.CSharpScript.Server$extension ]] ||
            fail "$out has an app host for the server without a dotnet folder."
    fi
    if [[ $api == api ]]; then
        [[ -f $out/helpers/script-api/CSharpScriptApiRoot.dll ]] || fail "$out has no script API of its own."
    else
        [[ ! -e $out/helpers/script-api ]] || fail "$out has a script API of its own."
    fi
}

# The publish must fail, and say this.
expect_failure() {
    local project=$1 message=$2 log
    if log=$(dotnet publish "$project" -c Release -r "$rid" -o "out/failing" 2>&1); then
        echo "$project published, but it must fail." >&2
        exit 1
    fi
    grep -q "$message" <<<"$log" || { echo "$log" >&2; echo "$project failed without '$message'." >&2; exit 1; }
    echo "$project failed as it should: $message"
}

echo "=== Development launch"
dotnet build Consumer -c Debug
"Consumer/bin/Debug/net10.0/Consumer$extension"
# The server reads .NET's XML docs where the build found .NET's reference assemblies.
docs=$(tr -d '\r' <Consumer/bin/Debug/net10.0/helpers/script-framework-docs.txt)
[[ -f $docs/System.Runtime.xml ]] || fail "The build named '$docs' for .NET's XML docs."

echo "=== Framework-dependent, portable: the installed .NET runs the app and the helpers"
dotnet publish Consumer -c Release -o out/portable
dotnet out/portable/Consumer.dll
expect_layout out/portable 0 shared
"out/probe/PayloadProbe$extension" out/portable/Consumer.dll

# All the publishes below share Consumer/obj: the app host of each must look for .NET where its publish says.
echo "=== Framework-dependent for $rid"
dotnet publish Consumer -c Release -r "$rid" -o out/framework-dependent
DOTNET_ROOT=$dotnet_root "out/framework-dependent/Consumer$extension"
expect_layout out/framework-dependent 0 shared
"out/probe/PayloadProbe$extension" out/framework-dependent/Consumer.dll

echo "=== Self-contained: the app and the helpers share dotnet/"
dotnet publish Consumer -c Release -r "$rid" --self-contained -o out/self-contained
without_dotnet "$PWD/out/self-contained/Consumer$extension"
expect_layout out/self-contained 1 shared
"out/probe/PayloadProbe$extension" out/self-contained/Consumer.dll

echo "=== Self-contained single file: the script API stays next to the bundle"
dotnet publish Consumer -c Release -r "$rid" --self-contained -p:PublishSingleFile=true -o out/single-file
without_dotnet "$PWD/out/single-file/Consumer$extension"
expect_layout out/single-file 1 shared
[[ ! -e out/single-file/Consumer.dll && -f out/single-file/ScriptApi.dll ]] ||
    fail "The single-file app bundled its script API, or not itself."
"out/probe/PayloadProbe$extension" "out/single-file/Consumer$extension"

echo "=== Trimmed: the app keeps its own runtime, and the helpers get one with an untrimmed script API"
dotnet publish Consumer -c Release -r "$rid" --self-contained -p:PublishTrimmed=true -o out/trimmed
without_dotnet "$PWD/out/trimmed/Consumer$extension"
expect_layout out/trimmed 2 api
"out/probe/PayloadProbe$extension" out/trimmed/helpers/script-api/CSharpScriptApiRoot.dll

echo "=== NativeAOT"
dotnet publish Consumer -c Release -r "$rid" -p:PublishAot=true -o out/aot
without_dotnet "$PWD/out/aot/Consumer$extension"
expect_layout out/aot 1 api
"out/probe/PayloadProbe$extension" out/aot/helpers/script-api/CSharpScriptApiRoot.dll

echo "=== The app host of a publish looks for .NET where that publish says, whatever an earlier one said"
dotnet publish Consumer -c Release -r "$rid" --self-contained -p:AppHostRelativeDotNet=elsewhere -o out/self-contained
dotnet publish Consumer -c Release -r "$rid" --self-contained -o out/self-contained
without_dotnet "$PWD/out/self-contained/Consumer$extension"
dotnet publish Consumer -c Release -r "$rid" -o out/framework-dependent
DOTNET_ROOT=$dotnet_root "out/framework-dependent/Consumer$extension"

echo "=== A republish without a reference and without .NET's XML docs leaves nothing of them"
dotnet publish Consumer -c Release -r "$rid" --self-contained -p:PublishTrimmed=true -o out/trimmed \
    -p:WithoutCompatibleA=true -p:PublishCSharpScriptFrameworkDocs=false
if [[ -e out/trimmed/helpers/script-api/CompatibleA.dll ]] || grep -q CompatibleA out/trimmed/helpers/script-references.txt; then
    fail "A removed reference stayed in the payload."
fi
[[ ! -e out/trimmed/helpers/framework-docs ]] || fail "The XML docs of .NET stayed in the payload."

echo "=== What must fail"
expect_failure Incompatible/App NU1107
expect_failure SharedFramework/App Microsoft.AspNetCore.App
expect_failure NewerBridge/App "NU1605.*Nerdbank.Streams"

if [[ $rid == win-* ]]; then
    echo "=== A script calls a Windows Runtime API"
    dotnet publish WindowsRuntime/App -c Release -r "$rid" -o out/windows
    DOTNET_ROOT=$dotnet_root dotnet out/windows/App.dll
fi
echo "All passed."
