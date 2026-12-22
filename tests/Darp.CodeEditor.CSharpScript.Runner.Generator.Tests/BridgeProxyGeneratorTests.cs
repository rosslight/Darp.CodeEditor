using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using PolyType.SourceGenerator;

namespace Darp.CodeEditor.CSharpScript.Runner.Generator.Tests;

/// <summary>Bridges compiled in memory, with the generators that a build runs on them.</summary>
public sealed class BridgeProxyGeneratorTests
{
    private static readonly CSharpParseOptions s_options = new(LanguageVersion.Preview);

    /// <summary>.NET, PolyType and the bridge's package: what a bridge project references.</summary>
    private static readonly MetadataReference[] s_references =
    [
        .. (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator)
            .Where(path =>
                Path.GetFileNameWithoutExtension(path)
                    is "netstandard"
                        or "PolyType"
                        or "Darp.CodeEditor.CSharpScript.Runner.Abstractions"
                || Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal)
            )
            .Select(path => MetadataReference.CreateFromFile(path)),
    ];

    [Theory]
    [InlineData("DefaultAsync", "Task<int> DefaultAsync() => Task.FromResult(11);")]
    [InlineData("FooAsync", "Task<int> FooAsync(int x); Task<string> FooAsync(string x, int n);")]
    [InlineData("PingAsync", """[MethodShape(Name = "wirePing")] Task PingAsync();""")]
    [InlineData("BothAsync", "Task BothAsync(CancellationToken first, CancellationToken second);")]
    [InlineData("Ping", "int Ping();")]
    [InlineData("SendAsync", "Task SendAsync(IAsyncEnumerable<int> items);")]
    [InlineData("ReadAsync", "Task<IAsyncEnumerable<int>> ReadAsync();")]
    [InlineData("ReadAsync", "IAsyncEnumerable<IAsyncEnumerable<int>> ReadAsync();")]
    [InlineData("HousekeepingAsync", "internal Task HousekeepingAsync();")]
    public void A_method_that_a_proxy_cant_carry_fails_the_build_there(string method, string members)
    {
        (ImmutableArray<Diagnostic> generated, _, SourceText source) = Run(
            $$"""
            [ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
            public partial interface IBridge
            {
                {{members}}
            }
            """
        );

        Diagnostic diagnostic = generated.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("DARPCS101");
        diagnostic.GetMessage().ShouldStartWith(method + " can't be part of a script bridge");
        At(diagnostic, source).ShouldBe(method);
    }

    [Theory]
    [InlineData("[ScriptBridge]")]
    [InlineData("[ScriptBridge, GenerateShape]")]
    [InlineData("[ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicStatic)]")]
    public void A_bridge_whose_shape_leaves_out_its_methods_fails_the_build_there(string attributes)
    {
        (ImmutableArray<Diagnostic> generated, _, SourceText source) = Run(
            $$"""
            {{attributes}}
            public partial interface IBridge
            {
                Task PingAsync();
            }
            """
        );

        Diagnostic diagnostic = generated.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("DARPCS101");
        diagnostic.GetMessage().ShouldStartWith("IBridge can't be part of a script bridge");
        At(diagnostic, source).ShouldBe("IBridge");
    }

    [Fact]
    public void A_member_from_a_library_fails_the_build_at_the_bridge_and_leaves_other_bridges_alone()
    {
        (ImmutableArray<Diagnostic> generated, ImmutableArray<Diagnostic> compiled, SourceText source) = Run(
            """
            [ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
            public partial interface IComparableBridge : IComparable;

            [ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
            public partial interface IValid
            {
                Task PingAsync();
            }

            public static class Uses
            {
                private static void Bridge<T>() where T : IScriptBridge<T> { }

                public static void Valid() => Bridge<IValid>();
            }
            """
        );

        Diagnostic diagnostic = generated.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("DARPCS101");
        diagnostic.GetMessage().ShouldStartWith("CompareTo can't be part of a script bridge");
        At(diagnostic, source).ShouldBe("IComparableBridge");
        compiled.ShouldBeEmpty();
    }

    [Fact]
    public void Bridges_compile_without_warnings_whatever_their_methods_and_parameters_are_called()
    {
        (ImmutableArray<Diagnostic> generated, ImmutableArray<Diagnostic> compiled, _) = Run(
            """
            [ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
            public partial interface IDevice
            {
                Task<string> SelectAsync(string channel, CancellationToken cancellationToken);

                ValueTask TuneAsync(int @event, int _channel);

                void Notify(string channel);

                IAsyncEnumerable<string?> ReadAsync(int channel, CancellationToken token);

                IAsyncEnumerable<int[]> Watch();

                Task _channel();

                Task IDeviceProxy();
            }

            [ScriptBridge, GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
            public partial interface IEmpty;
            """
        );

        generated.ShouldBeEmpty();
        compiled.ShouldBeEmpty();
    }

    /// <summary>
    /// Runs the generators on <paramref name="bridges"/>: what they reported, the warnings and errors of the
    /// compilation with their sources, and the source that the bridges are in.
    /// </summary>
    private static (ImmutableArray<Diagnostic> Generated, ImmutableArray<Diagnostic> Compiled, SourceText Source) Run(
        string bridges
    )
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(
            $"""
            using System;
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;
            using Darp.CodeEditor.CSharpScript.Runner;
            using PolyType;

            namespace Bridges;

            {bridges}
            """,
            s_options,
            path: "Bridges.cs"
        );
        var compilation = CSharpCompilation.Create(
            "Bridges",
            [tree],
            s_references,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );
        CSharpGeneratorDriver
            .Create(
                [new BridgeProxyGenerator().AsSourceGenerator(), new PolyTypeGenerator().AsSourceGenerator()],
                parseOptions: s_options
            )
            .RunGeneratorsAndUpdateCompilation(
                compilation,
                out Compilation output,
                out ImmutableArray<Diagnostic> generated
            );
        return (
            generated,
            [.. output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning)],
            tree.GetText()
        );
    }

    /// <summary>The source that a diagnostic points at, in the bridges' file.</summary>
    private static string At(Diagnostic diagnostic, SourceText source)
    {
        diagnostic.Location.GetLineSpan().Path.ShouldBe("Bridges.cs");
        return source.ToString(diagnostic.Location.SourceSpan);
    }
}
