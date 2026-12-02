using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using ScriptTests.Api;

namespace Darp.CodeEditor.CSharpScript.Tests;

[Collection(ScriptServerFixture.Collection)]
public sealed class ScriptCompilerArgumentTests(ScriptServerFixture fixture)
{
    private const string End = Script<ScriptTestGlobals>.EndMarker;
    private readonly ScriptServerFixture _fixture = fixture;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Arguments_apply_after_the_language_version_and_nullable_and_win()
    {
        using var script = await _fixture.OpenAsync(
            $"int[] items = [1, 2];\nstring value = null;\n{End}",
            new()
            {
                LanguageVersion = "11",
                Nullable = true,
                CompilerArguments = ["-langversion:13", "-nullable:disable"],
            }
        );
        (await script.DiagnosticsAsync()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("-nowarn:CS0168", null)]
    [InlineData("-warn:0", null)]
    [InlineData("-warnaserror+:CS0168", DiagnosticSeverity.Error)]
    public async Task Warning_options_apply_in_the_editor(string argument, DiagnosticSeverity? severity)
    {
        using var script = await _fixture.OpenAsync(
            $"void Method() {{ int unused; }}\nMethod();\n{End}",
            new() { CompilerArguments = [argument] }
        );
        IReadOnlyList<Diagnostic> diagnostics = await script.DiagnosticsAsync();
        if (severity is null)
        {
            diagnostics.ShouldBeEmpty();
            return;
        }
        Diagnostic diagnostic = diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe("CS0168");
        diagnostic.Severity.ShouldBe(severity.Value);
    }

    [Theory]
    [InlineData("-r:Example.dll")]
    [InlineData("/ReFeReNcE:alias=Example.dll")]
    [InlineData("-REFERENCE:\"With Spaces.dll\"")]
    public async Task A_reference_is_an_error_at_the_start_of_the_script(string argument)
    {
        using var script = await _fixture.OpenAsync($"\n{End}", new() { CompilerArguments = [argument] });
        Diagnostic diagnostic = (await script.DiagnosticsAsync()).ShouldHaveSingleItem();
        diagnostic.Start.ShouldBe(new TextPosition(1, 1));
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
        diagnostic.Message.ShouldContain("CSharpScriptReference");
    }

    [Theory]
    [InlineData("-invalid", "CS2007")]
    [InlineData("-langversion:invalid", "CS1617")]
    [InlineData("-r", "CS2006")]
    public async Task What_the_compiler_rejects_is_an_error_with_its_code_at_the_start_of_the_script(
        string argument,
        string code
    )
    {
        using var script = await _fixture.OpenAsync($"\n{End}", new() { CompilerArguments = [argument] });
        Diagnostic diagnostic = (await script.DiagnosticsAsync()).ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(code);
        diagnostic.Start.ShouldBe(new TextPosition(1, 1));
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task A_response_file_is_relative_to_the_app_and_its_arguments_keep_their_place()
    {
        string name = $"script-{Guid.NewGuid():N}.rsp";
        string path = Path.Combine(AppContext.BaseDirectory, name);
        await File.WriteAllTextAsync(path, "-define:FROM_RESPONSE -langversion:13", Token);
        try
        {
            using var script = await _fixture.OpenAsync(
                $"#if !FROM_RESPONSE\n#error The response file was not read\n#endif\nint[] numbers = [1];\n{End}",
                new() { LanguageVersion = "11", CompilerArguments = ["@" + name] }
            );
            (await script.DiagnosticsAsync()).ShouldBeEmpty();

            await File.WriteAllTextAsync(path, "/REFERENCE:alias=Example.dll", Token);
            using var rejected = await _fixture.OpenAsync(
                End,
                new() { CompilerArguments = ["@" + name, "-optimize+"] }
            );
            (await rejected.DiagnosticsAsync()).ShouldHaveSingleItem().Message.ShouldContain("CSharpScriptReference");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task A_source_file_is_an_error_at_the_start_of_the_script()
    {
        using var script = await _fixture.OpenAsync(End, new() { CompilerArguments = ["Other.csx", "-unsafe"] });
        Diagnostic diagnostic = (await script.DiagnosticsAsync()).ShouldHaveSingleItem();
        diagnostic.Start.ShouldBe(new TextPosition(1, 1));
        diagnostic.Message.ShouldContain("source files");
    }

    [Fact]
    public async Task Output_options_leave_a_library_with_embedded_symbols_and_the_quiet_unification_warnings()
    {
        Assert.SkipUnless(ScriptServerFixture.HasServer, "This app has no C# helpers next to it.");
        var environment = new CSharpScriptEnvironment<ScriptTestGlobals>
        {
            CompilerArguments =
            [
                "-out:ignored-output.exe",
                "-pdb:ignored-output.pdb",
                "-debug+",
                "-target:winexe",
                "-optimize+",
                "-warnaserror+:CS1701,CS1702",
            ],
        };
        CSharpScriptCompilation<ScriptTestGlobals> compilation = await _fixture.Server.CompileAsync(
            environment,
            "int number = 42;\nnumber",
            Token
        );
        using var pe = new PEReader(new MemoryStream(compilation.Script.ShouldNotBeNull().Image.Assembly));
        pe.PEHeaders.IsDll.ShouldBeTrue();
        pe.ReadDebugDirectory().ShouldContain(entry => entry.Type == DebugDirectoryEntryType.EmbeddedPortablePdb);
        DebuggingModes(pe).HasFlag(DebuggableAttribute.DebuggingModes.DisableOptimizations).ShouldBeFalse();
        File.Exists(Path.Combine(AppContext.BaseDirectory, "ignored-output.exe")).ShouldBeFalse();
        File.Exists(Path.Combine(AppContext.BaseDirectory, "ignored-output.pdb")).ShouldBeFalse();
    }

    [Theory]
    [InlineData("-debug:embedded -embed")]
    [InlineData("-debug:portable -sourcelink:sourcelink.json")]
    [InlineData("-target:exe -platform:anycpu32bitpreferred")]
    [InlineData("-platform:x86")]
    [InlineData("-keyfile:script.snk")]
    [InlineData("-keycontainer:ScriptKeys")]
    [InlineData("-delaysign+ -keyfile:script.snk")]
    [InlineData("-publicsign+")]
    public async Task Output_arguments_that_csc_takes_leave_an_unsigned_library_for_any_platform(string arguments)
    {
        Assert.SkipUnless(ScriptServerFixture.HasServer, "This app has no C# helpers next to it.");
        CSharpScriptCompilation<ScriptTestGlobals> compilation = await _fixture.Server.CompileAsync(
            new CSharpScriptEnvironment<ScriptTestGlobals> { CompilerArguments = arguments.Split(' ') },
            "int number = 42;\nnumber",
            Token
        );
        compilation.Diagnostics.ShouldBeEmpty();
        using var pe = new PEReader(new MemoryStream(compilation.Script.ShouldNotBeNull().Image.Assembly));
        pe.PEHeaders.IsDll.ShouldBeTrue();
        pe.PEHeaders.CorHeader.ShouldNotBeNull().Flags.ShouldBe(CorFlags.ILOnly);
        pe.GetMetadataReader().GetAssemblyDefinition().PublicKey.IsNil.ShouldBeTrue();
    }

    /// <summary>The modes of the assembly's <see cref="DebuggableAttribute"/>, which tell whether it is optimized.</summary>
    internal static DebuggableAttribute.DebuggingModes DebuggingModes(PEReader pe)
    {
        MetadataReader metadata = pe.GetMetadataReader();
        foreach (CustomAttributeHandle handle in metadata.GetAssemblyDefinition().GetCustomAttributes())
        {
            CustomAttribute attribute = metadata.GetCustomAttribute(handle);
            if (
                attribute.Constructor.Kind == HandleKind.MemberReference
                && metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent
                    is { Kind: HandleKind.TypeReference } parent
                && metadata.StringComparer.Equals(
                    metadata.GetTypeReference((TypeReferenceHandle)parent).Name,
                    nameof(DebuggableAttribute)
                )
            )
            {
                BlobReader value = metadata.GetBlobReader(attribute.Value);
                value.ReadUInt16().ShouldBe((ushort)1);
                return (DebuggableAttribute.DebuggingModes)value.ReadInt32();
            }
        }
        throw new InvalidOperationException("The script's assembly has no DebuggableAttribute.");
    }
}
