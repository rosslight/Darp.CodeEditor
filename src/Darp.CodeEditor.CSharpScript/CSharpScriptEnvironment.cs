namespace Darp.CodeEditor.CSharpScript;

/// <summary>
/// What a kind of script sees: its globals, the assemblies it may use and the namespaces it gets without
/// <c>using</c>. The editor checks scripts against it, and the compiler and the session use the same one.
/// </summary>
/// <remarks>
/// <para>
/// A kind of script is its globals type: scripts use the globals' public members without qualification, as if the
/// script were one of its methods. The globals are an ordinary class of the script API, and the editor and the
/// compiler need nothing else of them. The type parameter travels through documents and compilations to the session,
/// whose object creates the globals of each run, so the compiler rejects a script started in a session that can't
/// create them, or with the wrong input.
/// </para>
/// <para>
/// The library finds the globals type's DLL by name in the build's list and reads the type from the file, so the app
/// never reflects over the type's members; naming it compiles none of its code into a NativeAOT app.
/// </para>
/// <para>
/// Scripts can use the assemblies of references that the app's project marks with <c>CSharpScriptReference="true"</c>,
/// plus .NET's own. The build writes a list of the marked assemblies, whose DLLs a publish puts next to the app, or in
/// its <c>helpers/script-api</c> folder for a NativeAOT app: the language server reads those files, and the runner loads
/// them.
/// </para>
/// <para>
/// The analyzers of references that the app's project marks with <c>CSharpScriptAnalyzer="true"</c> check every
/// script, and only scripts: the build keeps them out of the app's own compilation. Their errors keep a script from
/// compiling, as the compiler's do. <see cref="CompilerArguments"/> configures them, such as with
/// <c>-additionalfile:</c> or <c>-nowarn:</c>.
/// </para>
/// <para>
/// Documents and compilations keep a copy of the environment, so changing its lists afterwards has no effect. Two
/// environments of one globals type are equal when all their settings are, lists compared by content; the server
/// prepares an environment's references once and reuses them for equal ones.
/// </para>
/// </remarks>
/// <typeparam name="TGlobals">The globals type, from an assembly marked <c>CSharpScriptReference</c>.</typeparam>
public sealed record CSharpScriptEnvironment<TGlobals>
    where TGlobals : class
{
    /// <summary>
    /// Creates the environment of scripts with <typeparamref name="TGlobals"/>. Set references, imports and compiler
    /// options in the initializer.
    /// </summary>
    public CSharpScriptEnvironment() { }

    /// <summary>
    /// The names of the assemblies scripts may use, such as <c>System.Text.Json</c> or <c>MyApp.ScriptApi</c>, besides
    /// .NET's and the globals type's, which they can always use. Null: every assembly marked with
    /// <c>CSharpScriptReference</c>. What these assemblies depend on loads at run time without becoming visible to
    /// scripts.
    /// </summary>
    public IReadOnlyList<string>? References { get; init; }

    /// <summary>
    /// Further namespaces every script uses without a <c>using</c> directive, such as the script API's, besides the
    /// .NET SDK's implicit usings, which scripts always get: <c>System</c>, <c>System.Collections.Generic</c>,
    /// <c>System.IO</c>, <c>System.Linq</c>, <c>System.Net.Http</c>, <c>System.Threading</c> and
    /// <c>System.Threading.Tasks</c>.
    /// </summary>
    public IReadOnlyList<string> Imports { get; init; } = [];

    /// <summary>The C# language version, such as <c>13</c> or <c>latest</c>. Default: <c>latest</c>.</summary>
    public string LanguageVersion { get; init; } = "latest";

    /// <summary>Whether nullable reference types are on, with their warnings. Default: on.</summary>
    public bool Nullable { get; init; } = true;

    /// <summary>
    /// Further arguments of the C# compiler, one per item as csc takes them, such as <c>-nowarn:CS0168</c>,
    /// <c>-define:TRACE</c> or <c>-additionalfile:BannedSymbols.txt</c>. Advanced, so use them with care: the server
    /// passes them to the compiler as they are, after <see cref="LanguageVersion"/> and <see cref="Nullable"/>, and a
    /// later argument wins, as in csc. Relative paths, also of response files, start at the app's folder. The server
    /// keeps what makes a script a script, its output and its debug symbols, so arguments for those have no effect.
    /// Scripts get their assemblies from <see cref="References"/> and their namespaces from <see cref="Imports"/>: an
    /// argument that adds a reference or a source file, or one that the compiler rejects, is an error at the start of
    /// every script. Default: none.
    /// </summary>
    public IReadOnlyList<string> CompilerArguments { get; init; } = [];

    /// <summary>Compares all settings, lists by content.</summary>
    public bool Equals(CSharpScriptEnvironment<TGlobals>? other) =>
        other is not null
        && LanguageVersion == other.LanguageVersion
        && Nullable == other.Nullable
        && Imports.SequenceEqual(other.Imports)
        && CompilerArguments.SequenceEqual(other.CompilerArguments)
        && (
            References is null || other.References is null
                ? References is null && other.References is null
                : References.SequenceEqual(other.References)
        );

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(LanguageVersion);
        hash.Add(Nullable);
        foreach (string import in Imports)
            hash.Add(import);
        foreach (string argument in CompilerArguments)
            hash.Add(argument);
        hash.Add(References is null);
        foreach (string reference in References ?? [])
            hash.Add(reference);
        return hash.ToHashCode();
    }

    /// <summary>A copy that keeps its lists when the app changes the ones it passed.</summary>
    internal CSharpScriptEnvironment<TGlobals> Copy() =>
        this with
        {
            Imports = [.. Imports],
            CompilerArguments = [.. CompilerArguments],
            References = References is null ? null : [.. References],
        };
}
