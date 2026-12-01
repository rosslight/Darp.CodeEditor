#!/usr/bin/env bash
# Proves the NuGet packages as a customer uses them, on this machine's platform: packs them, copies the consumer outside
# the repository's MSBuild imports, then builds, publishes and runs it. Usage: prove.sh <rid> [empty work directory].
set -euo pipefail

rid=$1
repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
work=${2:-$(mktemp -d)}
extension=""
[[ $rid == win-* ]] && extension=.exe
# A new version each run: NuGet keeps the content of a version in its global folder for good.
version=0.0.0-consumer.$(date +%s)

cp -R "$repo/tests/Darp.CodeEditor.PackageConsumer/." "$work/"
cp "$repo/global.json" "$work/"
dotnet pack "$repo/src/Darp.CodeEditor" -c Release -o "$work/feed" "-p:Version=$version"
dotnet pack "$repo/src/Darp.CodeEditor.CSharpScript" -c Release -o "$work/feed" "-p:Version=$version"
# Packing the runner builds its helper, which is no reference of the package and so needs a restore of its own.
dotnet restore "$repo/src/Darp.CodeEditor.CSharpScript.Runner.Process"
dotnet pack "$repo/src/Darp.CodeEditor.CSharpScript.Runner" -c Release -o "$work/feed" "-p:Version=$version"
# The bundled servers' packages from a copy of the repository in a folder whose path has a $, which no shell may expand
# when the build bundles the servers.
sources="$work/code\$checkout"
mkdir -p "$sources"
(cd "$repo" && git ls-files -z | tar --null -T - -cf -) | tar -xf - -C "$sources"
for package in BundledServers Json Yaml; do
    dotnet pack "$sources/src/Darp.CodeEditor.$package" -c Release -o "$work/feed" "-p:Version=$version"
done
cd "$work"
export DarpCodeEditorVersion=$version
DarpStreamJsonRpcVersion=$(sed -n 's/.*Include="StreamJsonRpc" Version="\([^"]*\)".*/\1/p' "$repo/Directory.Packages.props")
export DarpStreamJsonRpcVersion

# Whether a published app has .NET's XML docs next to its helpers' runtime.
has_framework_docs() {
    compgen -G "$1/helpers/dotnet/shared/Microsoft.NETCore.App/*/System.Runtime.xml" >/dev/null
}

# The build must fail, and say this.
expect_build_failure() {
    local project=$1 message=$2 log
    shift 2
    if log=$(dotnet build "$project" -c Release "$@" 2>&1); then
        echo "$project $* built, but it must fail." >&2
        exit 1
    fi
    grep -q "$message" <<<"$log" || { echo "$log" >&2; echo "$project $* failed without '$message'." >&2; exit 1; }
    echo "$project $* failed as it should: $message"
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
[[ -f $docs/System.Runtime.xml ]] || { echo "The build named '$docs' for .NET's XML docs." >&2; exit 1; }

echo "=== JIT"
dotnet publish Consumer -c Release -r "$rid" --self-contained false -o out/jit
# The app runs on the installed .NET, wherever it is. The variable only proves that its helper looks in ../dotnet.
DOTNET_ROOT=/nonexistent dotnet out/jit/Consumer.dll
has_framework_docs out/jit || { echo "The JIT publish has no XML docs of .NET." >&2; exit 1; }
dotnet build PayloadProbe -c Release -r "$rid" --self-contained false -o out/probe
DOTNET_ROOT="$PWD/out/jit/helpers/dotnet" DOTNET_MULTILEVEL_LOOKUP=0 "out/probe/PayloadProbe$extension" out/jit

echo "=== NativeAOT"
dotnet publish Consumer -c Release -r "$rid" -p:PublishAot=true -o out/aot
DOTNET_ROOT=/nonexistent "out/aot/Consumer$extension"
has_framework_docs out/aot || { echo "The NativeAOT publish has no XML docs of .NET." >&2; exit 1; }
DOTNET_ROOT="$PWD/out/aot/helpers/dotnet" DOTNET_MULTILEVEL_LOOKUP=0 "out/probe/PayloadProbe$extension" out/aot

echo "=== A republish without a reference and without .NET's XML docs leaves nothing of them"
dotnet publish Consumer -c Release -r "$rid" --self-contained false -o out/jit -p:WithoutCompatibleA=true \
    -p:PublishCSharpScriptFrameworkDocs=false
if [[ -e out/jit/helpers/script-api/CompatibleA.dll ]] || grep -q CompatibleA out/jit/helpers/script-references.txt; then
    echo "A removed reference stayed in the payload." >&2
    exit 1
fi
if has_framework_docs out/jit; then
    echo "The XML docs of .NET stayed in the payload." >&2
    exit 1
fi

echo "=== Language servers: build, then publish without a runtime identifier, with one, as a single file and NativeAOT"
dotnet build LanguageServers -c Debug
"LanguageServers/bin/Debug/net10.0/LanguageServers$extension"
dotnet publish LanguageServers -c Release -o out/servers-portable
dotnet out/servers-portable/LanguageServers.dll
dotnet publish LanguageServers -c Release -r "$rid" --self-contained false -o out/servers-rid
if [[ $rid != win-* ]]; then
    # As published on Windows, which has no execute bit: the app gives the host its bit again.
    chmod -x "out/servers-rid/helpers/quickjs/$rid/darp-quickjs"
fi
"out/servers-rid/LanguageServers$extension"
dotnet publish LanguageServers -c Release -r "$rid" --self-contained true -p:PublishSingleFile=true -o out/servers-single
"out/servers-single/LanguageServers$extension"
dotnet publish LanguageServers -c Release -r "$rid" -p:PublishAot=true -o out/servers-aot
"out/servers-aot/LanguageServers$extension"

echo "=== What must fail"
expect_failure Incompatible/App NU1107
expect_failure SharedFramework/App Microsoft.AspNetCore.App
expect_failure NewerBridge/App "NU1605.*Nerdbank.Streams"
expect_build_failure BundleNames "is no name of a folder in helpers/" -p:Bundle=../other
expect_build_failure BundleNames "is no name of a folder in helpers/" -p:Bundle=quickjs
expect_build_failure BundleNames "is no name of a folder in helpers/" -p:Bundle=CON
expect_build_failure BundleNames "is no name of a folder in helpers/" -p:Bundle=nul.json
expect_build_failure BundleNames "is no name of a folder in helpers/" -p:Bundle=COM¹
expect_build_failure BundleNames "is no name of a folder in helpers/" -p:Bundle=server.
expect_build_failure BundleNames "Two bundles are named 'json-server'" -p:Bundle=json-server
expect_build_failure BundleNames "Two bundles are named.*(JSON-SERVER)" -p:Bundle=JSON-SERVER
if [[ $rid == linux-* ]]; then
    # Two folders, where file names have case: the one name would keep only one of their scripts.
    mkdir -p BundleNames/one BundleNames/ONE
    cp BundleNames/server.js BundleNames/one/
    cp BundleNames/server.js BundleNames/ONE/
    expect_build_failure BundleNames "Two bundles are named 'mine'" -p:Folders=true
fi
# A name with a quote, which no check of the build may take for the end of a string.
dotnet build BundleNames -c Release "-p:Bundle=O'Brien" -o out/bundle-names
[[ -f "out/bundle-names/helpers/O'Brien/server.js" ]] || { echo "The bundle named O'Brien is missing." >&2; exit 1; }

if [[ $rid == win-* ]]; then
    echo "=== A script calls a Windows Runtime API"
    dotnet publish WindowsRuntime/App -c Release -r "$rid" --self-contained false -o out/windows
    DOTNET_ROOT=/nonexistent dotnet out/windows/App.dll
fi
echo "All passed."
