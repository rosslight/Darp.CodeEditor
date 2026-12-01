using System.Text.Json.Nodes;
using Darp.CodeEditor.LanguageClient;

namespace Darp.CodeEditor.BundledServers.Tests;

/// <summary>
/// A server of the tests' own, as an app ships one: GreetingServer/server.js, bundled by the build and shipped by its
/// <c>BundledServer</c> item.
/// </summary>
public sealed class OwnBundleTests
{
    [Fact]
    public async Task Starts_an_apps_own_bundle_with_its_initialization_options()
    {
        await using var server = new LanguageServer(
            BundledServer.Options("greeting-server") with
            {
                InitializationOptions = new JsonObject { ["greeting"] = "Hello from the app" },
            }
        );
        using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "First line\n// TODO: more");

        IReadOnlyList<Diagnostic> diagnostics = await Editor.DiagnosticsAsync(document, d => d.Count > 0);

        Diagnostic todo = diagnostics.ShouldHaveSingleItem();
        todo.Message.ShouldBe("Still to do.");
        todo.Range.ShouldBe(new TextRange("First line\n// ".Length, 4));
        (await Editor.HoverAsync(document, 0)).ShouldBe("Hello from the app");
    }

    /// <summary>The names that the <c>BundledServer</c> item refuses, as the package's proof shows for its targets.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("servers/greeting-server")]
    [InlineData(@"servers\greeting-server")]
    [InlineData("QuickJS")]
    [InlineData("CON")]
    [InlineData("nul.json")]
    [InlineData("com1")]
    [InlineData("LPT9.txt")]
    [InlineData("COM¹")]
    [InlineData("LPT².txt")]
    [InlineData("server.")]
    [InlineData("server ")]
    public void Takes_only_a_folder_name_for_a_bundle(string name) =>
        Should.Throw<ArgumentException>(() => BundledServer.Options(name));

    [Theory]
    [InlineData("O'Brien")]
    [InlineData("console")]
    [InlineData("com10")]
    [InlineData(".server")]
    public void Takes_any_other_name(string name) =>
        BundledServer.Options(name).Arguments.ShouldHaveSingleItem().ShouldEndWith(Path.Combine(name, "server.js"));
}
