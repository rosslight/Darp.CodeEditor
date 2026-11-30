using Darp.CodeEditor.LanguageClient;
using Darp.CodeEditor.Lsp;

namespace Darp.CodeEditor.CSharpScript.Tests;

/// <summary>
/// Methods complete as calls, as in Rider: with their parentheses, the caret between them and their parameter hints
/// open, or after them for a method without parameters; as their name where a call does not fit.
/// </summary>
[Collection(ScriptServerFixture.Collection)]
public sealed class CallCompletionTests(ScriptServerFixture fixture)
{
    private const string ParameterHints = "editor.action.triggerParameterHints";

    private readonly ScriptServerFixture _fixture = fixture;

    [Fact]
    public async Task A_method_goes_in_with_the_caret_between_its_parentheses_and_opens_its_parameter_hints()
    {
        using var script = await _fixture.OpenAsync("using System.Linq;\nvar sum = Ad|");
        CompletionList list = await script.CompleteAsync();
        CompletionItem add = list.Items.Single(item => item.Label == "Add");
        add.Edit.NewText.ShouldBe("Add($0)");
        add.Snippet.ShouldNotBeNull();
        add.Command.ShouldBe(ParameterHints);
        // Typed, "(" commits it and goes in once; ".", ";" or a space would go in between the parentheses.
        add.CommitCharacters.ShouldBe("(");
        // A generic method's item, whose type arguments its arguments give.
        list.Items.Single(item => item.Label == "Pick<>").Edit.NewText.ShouldBe("Pick($0)");

        // Overloads with and without parameters, and an extension method.
        using var members = await _fixture.OpenAsync("using System.Linq;\nvar text = Greeting.|");
        CompletionList memberList = await members.CompleteAsync();
        memberList.Items.Single(item => item.Label == "ToString").Edit.NewText.ShouldBe("ToString($0)");
        CompletionItem where = memberList.Items.Single(item => item.Label == "Where<>");
        where.Edit.NewText.ShouldBe("Where($0)");
        where.Command.ShouldBe(ParameterHints);
    }

    [Fact]
    public async Task A_method_without_parameters_goes_in_as_a_whole_call()
    {
        using var script = await _fixture.OpenAsync("void Report() {}\nRepo|");
        CompletionItem report = (await script.CompleteAsync()).Items.Single(item => item.Label == "Report");
        report.Edit.NewText.ShouldBe("Report()");
        report.Snippet.ShouldBeNull();
        report.Command.ShouldBeNull();
        report.CommitCharacters.ShouldBe("(");

        // An extension method's receiver is no argument.
        using var extension = await _fixture.OpenAsync("using System.Linq;\nvar list = new[] { 1 }.ToLi|");
        CompletionItem toList = (await extension.CompleteAsync()).Items.Single(item => item.Label == "ToList<>");
        toList.Edit.NewText.ShouldBe("ToList()");
        toList.Command.ShouldBeNull();
    }

    [Fact]
    public async Task A_generic_method_whose_arguments_do_not_give_its_type_arguments_goes_in_with_the_caret_between_them()
    {
        using var script = await _fixture.OpenAsync("using System.Linq;\nvar items = new object[] { 1 }.OfT|");
        CompletionList list = await script.CompleteAsync();
        // Its only parameter is the receiver, which does not name its type parameter.
        CompletionItem ofType = list.Items.Single(item => item.Label == "OfType<>");
        ofType.Edit.NewText.ShouldBe("OfType<$1>()$0");
        ofType.Command.ShouldBeNull();
        // Typed, "<" commits it and goes in once; "(" would go in between the angle brackets.
        ofType.CommitCharacters.ShouldBe("<");
        // The receiver gives Select's first type argument, and the lambda its second.
        CompletionItem select = list.Items.Single(item => item.Label == "Select<>");
        select.Edit.NewText.ShouldBe("Select($0)");
        select.CommitCharacters.ShouldBe("(");

        // Tab goes on to the arguments.
        using var parse = await _fixture.OpenAsync("var day = System.Enum.Pars|");
        CompletionList parseList = await parse.CompleteAsync();
        CompletionItem generic = parseList.Items.Single(item => item.Label == "Parse<>");
        generic.Edit.NewText.ShouldBe("Parse<$1>($0)");
        generic.Command.ShouldBe(ParameterHints);
        // The overloads that take a type go in as other calls.
        parseList.Items.Single(item => item.Label == "Parse").Edit.NewText.ShouldBe("Parse($0)");

        // One overload that infers them is enough, as Deserialize's of a JsonTypeInfo<TValue>.
        using var json = await _fixture.OpenAsync("var value = System.Text.Json.JsonSerializer.Deser|");
        (await json.CompleteAsync())
            .Items.Single(item => item.Label == "Deserialize<>")
            .Edit.NewText.ShouldBe("Deserialize($0)");

        // Between the angle brackets, signature help shows the type parameters.
        using var typeArguments = await _fixture.OpenAsync("var day = System.Enum.Parse<|>(\"Monday\");");
        SignatureHelpInfo help = (await typeArguments.SignatureHelpAsync()).ShouldNotBeNull();
        help.Signatures[help.ActiveSignature].Label.ShouldContain("Parse<");
    }

    [Theory]
    // The call's arguments follow already, as when its name is typed anew.
    [InlineData("var sum = Ad|(1, 2);", "Add")]
    [InlineData("var sum = Ad| (1, 2);", "Add")]
    // Inside a word, inserting would leave the rest of the word after the parentheses.
    [InlineData("var sum = Ad|xy;", "Add")]
    // nameof names the method.
    [InlineData("var name = nameof(Ad|);", "Add")]
    [InlineData("var name = nameof(Greeting.ToUpp|);", "ToUpper")]
    // A documentation comment names it too, with its parameters' types where it has parameters.
    [InlineData("/// <see cref=\"Repo|\"/>\nvoid Report(int times) {}", "Report(int)")]
    [InlineData("/// <see cref=\"Repo|\"/>\nvoid Report() {}", "Report")]
    // An event subscribes the method, and unsubscribes it.
    [InlineData(
        "class C { public event System.Action? Changed; }\nvoid OnChanged() {}\nnew C().Changed += OnCha|;",
        "OnChanged"
    )]
    [InlineData(
        "class C { public event System.Action? Changed; }\nvoid OnChanged() {}\nnew C().Changed -= OnCha|;",
        "OnChanged"
    )]
    [InlineData(
        "class C { public event System.Action? Changed; public static void OnChanged() {} }\nnew C().Changed += C.OnCha|;",
        "OnChanged"
    )]
    public async Task Where_a_call_does_not_fit_a_method_goes_in_as_its_name(string text, string label)
    {
        using var script = await _fixture.OpenAsync(text);
        CompletionItem item = (await script.CompleteAsync()).Items.Single(i => i.Label == label);
        item.Edit.NewText.ShouldBe(label);
        item.Snippet.ShouldBeNull();
        item.Command.ShouldBeNull();
    }

    [Fact]
    public async Task Nothing_commits_a_call_where_the_list_only_suggests()
    {
        using var script = await _fixture.OpenAsync("var upper = Greeting.|");
        CompletionList afterDot = await script.CompleteAsync(
            new CompletionTrigger(CompletionTriggerKind.TriggerCharacter, '.')
        );
        CompletionItem item = afterDot.Items.Single(i => i.Label == "ToUpper");
        item.Edit.NewText.ShouldBe("ToUpper($0)");
        item.CommitCharacters.ShouldBeEmpty();
    }
}
