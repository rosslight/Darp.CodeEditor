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
dotnet pack "$repo/src/Darp.CodeEditor.CSharpScript.Runner.Abstractions" -c Release -o "$work/feed" "-p:Version=$version"
# Packing the runner builds its helper, which is no reference of the package and so needs a restore of its own.
dotnet restore "$repo/src/Darp.CodeEditor.CSharpScript.Runner.Process"
dotnet pack "$repo/src/Darp.CodeEditor.CSharpScript.Runner" -c Release -o "$work/feed" "-p:Version=$version"
# The runner loads its own interfaces, so a script API must not need newer ones: the packed runner pins them.
unzip -p "$work/feed/Darp.CodeEditor.CSharpScript.Runner.$version.nupkg" tools/csharp-runner/bridge-pins.txt |
    tr -d '\r' | grep -qx "Darp.CodeEditor.CSharpScript.Runner.Abstractions $version" ||
    { echo "The packed runner doesn't pin its interfaces." >&2; exit 1; }
cd "$work"
export DarpCodeEditorVersion=$version
# A package in two versions, of which only the second needs another package at run time, and one with a native library.
export ConsumerPackageVersion=1.0.0-${version#*-} ConsumerVersionedNew=2.0.0-${version#*-}
dotnet pack Native -c Release -o feed "-p:Version=$ConsumerPackageVersion"
dotnet pack VersionedDependency -c Release -o feed "-p:Version=$ConsumerPackageVersion"
dotnet pack Versioned -c Release -o feed "-p:Version=$ConsumerPackageVersion"
dotnet pack Versioned -c Release -o feed "-p:Version=$ConsumerVersionedNew" -p:WithDependency=true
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
    [[ ! -e $out/helpers/csharp-runner/bridge-pins.txt ]] || fail "$out has the runner's bridge pins."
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
        # The runner side references the runner's interfaces alone, without the editor and Avalonia.
        [[ -z $(find "$out/helpers/script-api" \( -name 'Avalonia*.dll' -o -name Darp.CodeEditor.dll \)) ]] ||
            fail "$out has the editor or Avalonia in its script API."
    else
        [[ ! -e $out/helpers/script-api ]] || fail "$out has a script API of its own."
    fi
}

# PublishItemsOutputGroup, from which packaging tools such as MSIX take an app's files instead of its publish folder,
# lists each file of the helpers and dotnet/ that a publish of Consumer with the same settings put in the folder. The
# settings include what dotnet publish implies, such as SelfContained=true for NativeAOT.
expect_publish_items() {
    local out=$1 listed published
    shift
    listed=$(dotnet msbuild Consumer -t:PublishItemsOutputGroup -p:Configuration=Release "$@" \
        -getItem:PublishItemsOutputGroupOutputs | sed -n 's/^ *"TargetPath": "\(.*\)",\{0,1\}$/\1/p' |
        sed 's|\\\\|/|g' | { grep -E '^(helpers|dotnet)/' || true; } | sort)
    published=$(cd "$out" && find . -type f \( -path './helpers/*' -o -path './dotnet/*' \) | sed 's|^\./||' | sort)
    [[ -n $published && $listed == "$published" ]] || {
        diff <(echo "$published") <(echo "$listed") >&2
        fail "PublishItemsOutputGroup doesn't list the helpers and dotnet/ of $out."
    }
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
expect_publish_items out/portable
"out/probe/PayloadProbe$extension" out/portable/Consumer.dll

# All the publishes below share Consumer/obj: the app host of each must look for .NET where its publish says.
echo "=== Framework-dependent for $rid"
dotnet publish Consumer -c Release -r "$rid" -o out/framework-dependent
DOTNET_ROOT=$dotnet_root "out/framework-dependent/Consumer$extension"
expect_layout out/framework-dependent 0 shared
expect_publish_items out/framework-dependent "-p:RuntimeIdentifier=$rid"
[[ -f out/framework-dependent/consumer_native.dll ]] || fail "The native library of a marked package is missing."
if grep -q consumer_native out/framework-dependent/helpers/script-references.txt; then
    fail "A native library is listed as a script reference."
fi
"out/probe/PayloadProbe$extension" out/framework-dependent/Consumer.dll

echo "=== Self-contained: the app and the helpers share dotnet/"
dotnet publish Consumer -c Release -r "$rid" --self-contained -o out/self-contained
without_dotnet "$PWD/out/self-contained/Consumer$extension"
expect_layout out/self-contained 1 shared
expect_publish_items out/self-contained "-p:RuntimeIdentifier=$rid" -p:SelfContained=true
"out/probe/PayloadProbe$extension" out/self-contained/Consumer.dll

echo "=== A self-contained app with dots in its name finds its helpers and DLLs"
dotnet publish Consumer -c Release -r "$rid" --self-contained -p:ConsumerName=Company.Consumer -o out/dotted
without_dotnet "$PWD/out/dotted/Company.Consumer$extension"

# The SDK's own publish, with one warning of the package, which names the setting. The others are the trimmer's and
# the single-file analysis' about the app's code, IL followed by a number. MSBuild repeats each in its summary.
echo "=== A trimmed or single-file app publishes without the C# helpers, and warns"
for way in PublishTrimmed=true PublishSingleFile=true; do
    out=out/${way%=*}
    log=$(dotnet publish Consumer -c Release -r "$rid" --self-contained "-p:$way" -o "$out" 2>&1) ||
        { echo "$log" >&2; fail "The publish with $way failed."; }
    warnings=$(grep -o 'warning [A-Z]*[0-9]*: .*' <<<"$log" | grep -v '^warning IL[0-9]' | sort -u)
    [[ $warnings == "warning DARPCS001: C# scripts are not published with $way:"* && $(wc -l <<<"$warnings") == 1 ]] ||
        { echo "$log" >&2; fail "The publish with $way didn't warn once with DARPCS001, or warned with more."; }
    [[ ! -e $out/helpers && ! -e $out/dotnet ]] || fail "$out has C# helpers or dotnet/."
done

echo "=== NativeAOT"
dotnet publish Consumer -c Release -r "$rid" -p:PublishAot=true -o out/aot
without_dotnet "$PWD/out/aot/Consumer$extension"
expect_layout out/aot 1 api
expect_publish_items out/aot "-p:RuntimeIdentifier=$rid" -p:PublishAot=true -p:SelfContained=true
if grep -q consumer_native out/aot/helpers/script-references.txt; then
    fail "A native library is listed as a script reference."
fi
[[ -f out/aot/helpers/script-api/consumer_native.dll && ! -e out/aot/helpers/script-api/consumer_native.pdb ]] ||
    fail "The script API lacks the native library of a marked package or has its symbols."
resources=$(find out/aot/helpers/script-api -name '*.resources.dll' -not -path '*/de/*')
[[ -d out/aot/helpers/script-api/de && -z $resources ]] ||
    fail "The script API's resources aren't those of the app's languages."
"out/probe/PayloadProbe$extension" out/aot/helpers/script-api/CSharpScriptApiRoot.dll

# The script API's own publish must follow neither the app's publish profile, which packaging tools pass as
# PublishProfileFullPath and Visual Studio as WebPublishProfileFile, nor PublishSelfContained.
echo "=== A NativeAOT app published with a publish profile, as packaging tools and Visual Studio do"
profile=("-p:PublishProfileFullPath=$PWD/Profile.pubxml" "-p:WebPublishProfileFile=$PWD/Profile.pubxml")
dotnet publish Consumer -c Release -r "$rid" -p:PublishAot=true -p:PublishSelfContained=true "${profile[@]}"
without_dotnet "$PWD/out/profile/Consumer$extension"
expect_layout out/profile 1 api
expect_publish_items out/profile "-p:RuntimeIdentifier=$rid" -p:PublishAot=true -p:PublishSelfContained=true "${profile[@]}"

echo "=== A self-contained app looks for .NET in dotnet/ only, whatever the app or an earlier publish set"
# A framework-dependent publish whose app host looks elsewhere leaves that host in obj/.
dotnet publish Consumer -c Release -r "$rid" -p:AppHostDotNetSearch=AppRelative -p:AppHostRelativeDotNet=elsewhere \
    -o out/framework-dependent
dotnet publish Consumer -c Release -r "$rid" --self-contained -p:AppHostDotNetSearch=Global -o out/self-contained
without_dotnet "$PWD/out/self-contained/Consumer$extension"
dotnet publish Consumer -c Release -r "$rid" -o out/framework-dependent
DOTNET_ROOT=$dotnet_root "out/framework-dependent/Consumer$extension"

echo "=== A republish without a reference and without .NET's XML docs leaves nothing of them"
dotnet publish Consumer -c Release -r "$rid" -p:PublishAot=true -o out/aot \
    -p:WithoutCompatibleA=true -p:PublishCSharpScriptFrameworkDocs=false
if [[ -e out/aot/helpers/script-api/CompatibleA.dll ]] || grep -q CompatibleA out/aot/helpers/script-references.txt; then
    fail "A removed reference stayed in the payload."
fi
[[ ! -e out/aot/helpers/framework-docs ]] || fail "The XML docs of .NET stayed in the payload."

# Over the NativeAOT app, which has no DLLs of its own.
echo "=== A republish of the NativeAOT app as a self-contained one into its folder lists the app's DLLs"
dotnet publish Consumer -c Release -r "$rid" --self-contained -o out/aot
if [[ -e out/aot/helpers/script-api ]] || grep -q script-api out/aot/helpers/script-references.txt; then
    fail "The republish kept the script API of the NativeAOT app."
fi
without_dotnet "$PWD/out/aot/Consumer$extension"

echo "=== An app that runs on ASP.NET Core too has it in dotnet/, and scripts use the packages that it also has from it"
# A script uses a type of such a package, runs on the assembly that the app uses, and completes its members. The list
# names the framework's assembly, and nothing of the package is next to the app.
expect_framework_package() {
    grep -q '^shared/Microsoft.AspNetCore.App/Microsoft.Extensions.Logging.Abstractions.dll' \
        "$1/helpers/script-references.txt" || fail "$1 doesn't list ASP.NET Core's assembly of the package."
    [[ -z $(find "$1" -name Microsoft.Extensions.Logging.Abstractions.dll -not -path "*/dotnet/shared/*") ]] ||
        fail "$1 has a copy of the package that ASP.NET Core has."
}
dotnet build WebHost/App -c Debug
"WebHost/App/bin/Debug/net10.0/App$extension"
expect_framework_package WebHost/App/bin/Debug/net10.0
grep -q Microsoft.AspNetCore.App.Ref WebHost/App/bin/Debug/net10.0/helpers/script-framework-docs.txt ||
    fail "The build named no folder of ASP.NET Core's XML docs."
dotnet publish WebHost/App -c Release -r "$rid" --self-contained -o out/webhost
for framework in Microsoft.NETCore.App Microsoft.AspNetCore.App; do
    compgen -G "out/webhost/dotnet/shared/$framework/*" >/dev/null || fail "out/webhost/dotnet has no $framework."
done
without_dotnet "$PWD/out/webhost/App$extension"
expect_framework_package out/webhost
[[ -f out/webhost/helpers/framework-docs/Microsoft.Extensions.Logging.Abstractions.xml ]] ||
    fail "out/webhost has no XML docs of the package that ASP.NET Core has."
dotnet publish WebHost/App -c Release -r "$rid" -o out/webhost-framework-dependent
DOTNET_ROOT=$dotnet_root "out/webhost-framework-dependent/App$extension"
expect_framework_package out/webhost-framework-dependent

echo "=== A NativeAOT app that runs on ASP.NET Core too has the package in its script API"
dotnet publish WebHost/App -c Release -r "$rid" -p:PublishAot=true -o out/webhost-aot
without_dotnet "$PWD/out/webhost-aot/App$extension"
grep -q '^helpers/script-api/Microsoft.Extensions.Logging.Abstractions.dll' \
    out/webhost-aot/helpers/script-references.txt || fail "out/webhost-aot lists no copy of the package."

# .NET leaves the newer copy of an earlier publish in the folder; the runner loads the framework's assembly all the same.
echo "=== A newer version of that package than ASP.NET Core's comes with the app, and a republish with an older one doesn't"
dotnet publish WebHost/App -c Release -r "$rid" --self-contained -p:WebHostLoggingVersion=11.0.0 -o out/webhost-version
without_dotnet "$PWD/out/webhost-version/App$extension"
grep -q '^Microsoft.Extensions.Logging.Abstractions.dll' out/webhost-version/helpers/script-references.txt ||
    fail "out/webhost-version doesn't list its newer copy of the package."
dotnet publish WebHost/App -c Release -r "$rid" --self-contained -o out/webhost-version
without_dotnet "$PWD/out/webhost-version/App$extension"
grep -q '^shared/' out/webhost-version/helpers/script-references.txt ||
    fail "out/webhost-version doesn't list ASP.NET Core's assembly of the package after the republish."

echo "=== A republish without the mark lists nothing of that package and leaves nothing of it next to the app"
dotnet publish WebHost/App -c Release -r "$rid" --self-contained -p:WebHostLoggingMarked=false -o out/webhost
if grep -q Logging.Abstractions out/webhost/helpers/script-references.txt ||
    [[ -n $(find out/webhost -name 'Microsoft.Extensions.Logging.Abstractions.*' -not -path "*/dotnet/shared/*") ]]; then
    fail "The republish without the mark kept the package in the payload."
fi

echo "=== What must fail"
expect_failure Incompatible/App NU1107
expect_failure SharedFramework/App Microsoft.AspNetCore.App
expect_failure NewerBridge/App "NU1605.*Nerdbank.MessagePack"

# The helpers' runtime, ReadyToRun compiler and app host come from the app's restore when its project sets
# PublishReadyToRun: a build or publish without restore then needs no package from the internet, only those of this
# folder. Also in an app that runs on ASP.NET Core too, whose packages that the framework has are pruned.
echo "=== A build and publish without restore, offline, from what the restore of a project with PublishReadyToRun fetched"
export NUGET_PACKAGES=$work/offline-packages
for app in Consumer WebHost/App; do
    dotnet restore $app -r "$rid" -p:SelfContained=true -p:PublishReadyToRun=true
    dotnet build $app -c Debug --no-restore "-p:RestoreSources=$work/feed"
    dotnet publish $app -c Release -r "$rid" --self-contained -p:PublishReadyToRun=true --no-restore \
        "-p:RestoreSources=$work/feed" -o "out/offline/${app%/*}"
    without_dotnet "$PWD/out/offline/${app%/*}/${app#*/}$extension"
done
unset NUGET_PACKAGES

# The packages' net11.0 libraries, with the helpers built for net10.0, which run on the app's newer runtime.
echo "=== A self-contained app for .NET 11 runs its helpers on the runtime of its dotnet/"
dotnet publish Consumer -c Release -r "$rid" --self-contained -p:ConsumerFramework=net11.0 -o out/net11
compgen -G "out/net11/dotnet/shared/Microsoft.NETCore.App/11.*" >/dev/null || fail "The app has no .NET 11 in dotnet/."
without_dotnet "$PWD/out/net11/Consumer$extension"
expect_layout out/net11 1 shared

if [[ $rid == win-* ]]; then
    echo "=== A script calls a Windows Runtime API"
    dotnet publish WindowsRuntime/App -c Release -r "$rid" -o out/windows
    DOTNET_ROOT=$dotnet_root dotnet out/windows/App.dll
fi
echo "All passed."
