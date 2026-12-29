using Darp.CodeEditor.LanguageClient;
using Darp.CodeEditor.Lsp;
using ScriptTests.Api;

namespace Darp.CodeEditor.CSharpScript.Tests;

[Collection(ScriptServerFixture.Collection)]
public sealed class CompletionAndHoverTests(ScriptServerFixture fixture)
{
    private const int MethodKind = 2;
    private const int PropertyKind = 10;
    private const int KeywordKind = 14;
    private const int ClassKind = 7;

    private readonly ScriptServerFixture _fixture = fixture;

    private static string HoverText(HoverInfo hover) => string.Join("\n", hover.Contents.Select(c => c.Text));

    [Fact]
    public async Task Globals_members_complete_and_hover_with_their_xml_docs()
    {
        using var script = await _fixture.OpenAsync("var text = Greeting|;");
        CompletionList list = await script.CompleteAsync();
        CompletionItem greeting = list.Items.Single(item => item.Label == "Greeting");
        greeting.Kind.ShouldBe(PropertyKind);
        CompletionItem resolved = (
            await list.ResolveAsync(greeting, TestContext.Current.CancellationToken)
        ).ShouldNotBeNull();
        resolved.Detail.ShouldNotBeNull().ShouldContain("Greeting");
        resolved.Documentation.ShouldNotBeNull().Text.ShouldContain("The greeting that scripts read.");

        string hover = HoverText((await script.HoverAsync(script.Caret - 1)).ShouldNotBeNull());
        hover.ShouldContain("```csharp");
        hover.ShouldContain("string Greeting { get; }");
        hover.ShouldContain("The greeting that scripts read.");
    }

    [Fact]
    public async Task Dotnet_members_hover_with_their_xml_docs()
    {
        // At runtime string is in System.Private.CoreLib, and its docs are in the reference pack's System.Runtime.xml.
        using var script = await _fixture.OpenAsync("var text = string.Con|cat(\"a\", \"b\");");
        string hover = HoverText((await script.HoverAsync()).ShouldNotBeNull());
        hover.ShouldContain("string.Concat(");
        hover.ShouldContain("Concatenates two specified instances of");
    }

    [Fact]
    public async Task Dotnet_docs_show_code_as_code_spans()
    {
        // Its returns: An <c>IEnumerable<IGrouping<TKey, TSource>></c> in C# or ... where each <see cref="..."/> ...
        using var script = await _fixture.OpenAsync("var groups = new[] { 1 }.Group|By(n => n % 2);");
        string hover = HoverText((await script.HoverAsync()).ShouldNotBeNull());
        hover.ShouldContain("**Returns:** An `IEnumerable<IGrouping<TKey, TSource>>` in C\\# or");
        hover.ShouldContain("each `IGrouping<TKey, TElement>` object");
        hover.ShouldContain("**Exceptions:**\n\n- `ArgumentNullException` — `source` or `keySelector` is `null`.");
    }

    [Fact]
    public async Task Hover_shows_every_section_of_the_xml_docs()
    {
        using var script = await _fixture.OpenAsync(
            """
            /// <summary>
            /// Counts <paramref name="text"/>.
            /// <example>Counts once.</example>
            /// </summary>
            /// <param name="text">The text.</param>
            /// <param name="times">How often.</param>
            /// <returns>The count.</returns>
            /// <exception cref="System.ArgumentException">The text is empty.</exception>
            /// <remarks>Fast.</remarks>
            /// <example>
            /// <code>
            /// var n = Count("a", 2);
            /// if (n > 0)
            ///     Print(n);
            /// </code>
            /// </example>
            /// <seealso cref="string"/>
            /// <seealso href="https://example.com/(docs)">The docs</seealso>
            int Count(string text, int times) => text.Length * times;
            var n = Cou|nt("a", 2);
            """
        );
        string hover = HoverText((await script.HoverAsync()).ShouldNotBeNull());
        hover.ShouldStartWith("```csharp\nint Count(string text, int times)\n```\n\n");
        hover.ShouldEndWith(
            """
            Counts `text`.

            **Example:** Counts once.

            **Parameters:**

            - `text` — The text.
            - `times` — How often.

            **Returns:** The count.

            **Exceptions:**

            - `ArgumentException` — The text is empty.

            **Remarks:** Fast.

            **Example:**

            ```csharp
            var n = Count("a", 2);
            if (n > 0)
                Print(n);
            ```

            **See also:** `string`, [The docs](https://example.com/%28docs%29)
            """.ReplaceLineEndings("\n")
        );
    }

    [Fact]
    public async Task Hover_on_a_parameter_shows_what_its_member_says_of_it()
    {
        using var script = await _fixture.OpenAsync(
            """
            /// <summary>Counts.</summary>
            /// <param name="text">The text.</param>
            int Count(string text) => te|xt.Length;
            """
        );
        string hover = HoverText((await script.HoverAsync()).ShouldNotBeNull());
        hover.ShouldContain("```\n\nThe text.\n\n");
        hover.ShouldNotContain("Counts.");
    }

    [Fact]
    public async Task Hover_shows_the_sections_that_docs_inherit()
    {
        using var script = await _fixture.OpenAsync(
            """
            interface IRunner
            {
                /// <summary>Runs.</summary>
                /// <returns>Whether it ran.</returns>
                /// <seealso cref="string"/>
                bool Run();
            }
            class Runner : IRunner
            {
                /// <inheritdoc/>
                /// <remarks>Quickly.</remarks>
                public bool Run() => true;
            }
            var ran = new Runner().R|un();
            """
        );
        string hover = HoverText((await script.HoverAsync()).ShouldNotBeNull());
        hover.ShouldEndWith("Runs.\n\n**Returns:** Whether it ran.\n\n**Remarks:** Quickly.\n\n**See also:** `string`");
    }

    [Fact]
    public async Task Hover_inherits_inside_a_section_and_where_its_own_sections_say_nothing()
    {
        using var script = await _fixture.OpenAsync(
            """
            class Base
            {
                /// <summary>Runs.</summary>
                /// <exception cref="System.ArgumentException">Always.</exception>
                public virtual void Run() { }
            }
            class Derived : Base
            {
                /// <inheritdoc/>
                /// <summary><inheritdoc/> Then derives.<example> </example></summary>
                /// <exception/>
                public override void Run() { }
            }
            new Derived().R|un();
            """
        );
        string hover = HoverText((await script.HoverAsync()).ShouldNotBeNull());
        hover.ShouldEndWith("Runs. Then derives.\n\n**Exceptions:**\n\n- `ArgumentException` — Always.");
    }

    [Fact]
    public async Task Hover_on_an_attribute_shows_its_types_docs()
    {
        using var script = await _fixture.OpenAsync(
            """
            /// <summary>Marks a class.</summary>
            class MarkAttribute : System.Attribute
            {
                /// <summary>Makes a mark.</summary>
                public MarkAttribute(int index) { }
            }
            [Ma|rk(0)] class Marked { }
            """
        );
        string hover = HoverText((await script.HoverAsync()).ShouldNotBeNull());
        hover.ShouldContain("class MarkAttribute");
        hover.ShouldContain("Marks a class.");
        hover.ShouldNotContain("Makes a mark.");
    }

    [Fact]
    public async Task Hover_on_a_constructed_type_shows_the_constructors_docs()
    {
        using var script = await _fixture.OpenAsync(
            """
            /// <summary>A box.</summary>
            class Box
            {
                /// <summary>Makes an empty box.</summary>
                public Box() { }
            }
            var box = new B|ox();
            """
        );
        string hover = HoverText((await script.HoverAsync()).ShouldNotBeNull());
        hover.ShouldContain("Makes an empty box.");
        hover.ShouldNotContain("A box.");
    }

    [Theory]
    [InlineData(
        """
            /// <summary>The options of a run.</summary>
            record Options
            {
                public string? Name { get; init; }
            }
            var options = new Opt|ions { Name = "a" };
            """,
        "The options of a run."
    )]
    [InlineData(
        """
            /// <summary>A box.</summary>
            class Box { }
            var box = new B|ox();
            """,
        "A box."
    )]
    [InlineData("var time = new Date|Time();", "Represents an instant in time")]
    public async Task Hover_on_a_constructor_without_docs_shows_its_types_docs(string code, string docs)
    {
        using var script = await _fixture.OpenAsync(code);
        HoverText((await script.HoverAsync()).ShouldNotBeNull()).ShouldContain(docs);
    }

    [Fact]
    public async Task Docs_name_code_as_code_spans_and_label_sections_in_bold()
    {
        using var script = await _fixture.OpenAsync("var copies = Repeat|(\"a\", 2);");
        string hover = HoverText((await script.HoverAsync(script.Caret - 1)).ShouldNotBeNull());
        hover.ShouldContain("Repeats `text`, or returns `null` for none.\n\nEach copy follows the last.");
        hover.ShouldContain("**Returns:** The copies.");

        CompletionList list = await script.CompleteAsync();
        CompletionItem resolved = (
            await list.ResolveAsync(
                list.Items.Single(item => item.Label == "Repeat"),
                TestContext.Current.CancellationToken
            )
        ).ShouldNotBeNull();
        resolved.Documentation.ShouldNotBeNull().Text.ShouldContain("Repeats `text`, or returns `null` for none.");
    }

    [Fact]
    public async Task Inherited_globals_members_complete_and_hover()
    {
        using var script = await _fixture.OpenAsync("var value = InheritedValue|;");
        CompletionList list = await script.CompleteAsync();
        CompletionItem item = list.Items.Single(i => i.Label == "InheritedValue");
        CompletionItem resolved = (
            await list.ResolveAsync(item, TestContext.Current.CancellationToken)
        ).ShouldNotBeNull();
        resolved.Documentation.ShouldNotBeNull().Text.ShouldContain("A value that the globals inherit.");
        HoverText((await script.HoverAsync(script.Caret - 1)).ShouldNotBeNull()).ShouldContain("InheritedValue");
    }

    [Fact]
    public async Task A_list_has_keywords_and_kinds_of_items()
    {
        using var script = await _fixture.OpenAsync("|");
        CompletionList list = await script.CompleteAsync();
        list.Items.Single(item => item.Label == "await").Kind.ShouldBe(KeywordKind);
        list.Items.First(item => item.Label == "Add").Kind.ShouldBe(MethodKind);
        list.Items.First(item => item.Label == "Greeting").Kind.ShouldBe(PropertyKind);
        list.Items.First(item => item.Label == "Task").Kind.ShouldBe(ClassKind);
    }

    [Fact]
    public async Task The_scripts_variables_come_first_then_members_then_objects_then_types_and_keywords()
    {
        using var script = await _fixture.OpenAsync("var zebra = 1;\nforeach (var apple in new[] { 1 })\n{\n    |\n}");
        CompletionList list = await script.CompleteAsync();

        // As the client orders them before anything is typed.
        CompletionItem[] items = [.. list.Items.OrderBy(item => item.SortKey)];
        items.Take(2).Select(item => item.Label).ShouldBe(["apple", "zebra"]);
        int rest = Array.FindIndex(items, item => item.Kind is KeywordKind or ClassKind);
        string[] members = [.. items[2..rest].Select(item => item.Label)];
        string[] objects = ["Equals", "GetHashCode", "GetType", "ReferenceEquals", "ToString"];
        members[^objects.Length..].ShouldBe(objects);
        members.ShouldContain("Greeting");
        members.ShouldContain("Add");
        items[rest..].ShouldAllBe(item => item.Kind != PropertyKind && item.Kind != MethodKind);
    }

    [Fact]
    public async Task Named_arguments_come_after_the_variables_and_before_members()
    {
        using var script = await _fixture.OpenAsync("var zebra = 1;\nNamed(|)");
        CompletionList list = await script.CompleteAsync();

        CompletionItem[] items = [.. list.Items.OrderBy(item => item.SortKey)];
        items.Take(3).Select(item => item.Label).ShouldBe(["zebra", "name:", "value:"]);
        items[3].Kind.ShouldBeOneOf([PropertyKind, MethodKind]);
        // A named argument shows no type.
        items[1].LabelDetails.ShouldBeNull();
    }

    [Fact]
    public async Task A_method_shows_the_return_type_of_an_overload_that_its_receiver_reaches()
    {
        using var script = await _fixture.OpenAsync(
            """
            class C
            {
                public string Get() => "";
                public static int Get(int x) => x;
                public int Make() => 0;
                public T Make<T>() => default!;
            }
            C.|
            """
        );
        CompletionList statics = await script.CompleteAsync();
        statics.Items.Single(item => item.Label == "Get").LabelDetails.ShouldNotBeNull().Description.ShouldBe("int");

        using var instance = await _fixture.OpenAsync(script.Document.Text.Replace("C.", "new C().") + "|");
        CompletionList members = await instance.CompleteAsync();
        members.Items.Single(item => item.Label == "Get").LabelDetails.ShouldNotBeNull().Description.ShouldBe("string");
        members.Items.Single(item => item.Label == "Make").LabelDetails.ShouldNotBeNull().Description.ShouldBe("int");
        members.Items.Single(item => item.Label == "Make<>").LabelDetails.ShouldNotBeNull().Description.ShouldBe("T");
    }

    [Theory]
    [InlineData("class C { public int Greeting { get; set; } }\nvar c = new C { Gre| };", "Greeting")]
    [InlineData("class C { public int Greeting { get; set; } }\nvar c = new C { | };", "Greeting")]
    [InlineData("record R(int Greeting);\nvar r = new R(1) with { Gre| };", "Greeting")]
    [InlineData("var list = new System.Collections.Generic.List<int> { Cap| };", "Capacity")]
    [InlineData("class B { protected int Greeting; }\nclass D : B { void M() { base.Gre| } }", "Greeting")]
    [InlineData(
        "class B { public static string Pick(int x) => \"\"; public int Pick() => 0; }\nclass D : B { void M() { base.Pic| } }",
        "Pick"
    )]
    public async Task An_initializer_and_base_show_the_types_of_their_members(string text, string label)
    {
        // The globals have a string Greeting of their own.
        using var script = await _fixture.OpenAsync(text);
        CompletionList list = await script.CompleteAsync();
        list.Items.Single(item => item.Label == label).LabelDetails.ShouldNotBeNull().Description.ShouldBe("int");
    }

    [Fact]
    public async Task Groups_follow_the_symbols_not_the_names()
    {
        // An escaped name is a script's variable.
        using var escaped = await _fixture.OpenAsync("int @object = 1;\n|");
        CompletionItem[] items = [.. (await escaped.CompleteAsync()).Items.OrderBy(item => item.SortKey)];
        items[0].Label.ShouldBe("@object");

        // A type's field of a script variable's name is a member.
        using var field = await _fixture.OpenAsync(
            "class C { public int Apple; public int Zebra; }\nvar Zebra = 2;\nnew C().|"
        );
        items = [.. (await field.CompleteAsync()).Items.OrderBy(item => item.SortKey)];
        items.Take(2).Select(item => item.Label).ShouldBe(["Apple", "Zebra"]);

        // A static method of object's names is the type's own.
        using var statics = await _fixture.OpenAsync("class C { public static string ToString(int x) => \"\"; }\nC.|");
        items = [.. (await statics.CompleteAsync()).Items.OrderBy(item => item.SortKey)];
        items.Select(item => item.Label).ShouldBe(["ToString", "Equals", "ReferenceEquals"]);
    }

    private const string RecordWithExtensions = """
        using ScriptTests.Api.AnyExtensions;
        record struct Size(int Width, int Height)
        {
            public int Area() => Width * Height;
        }
        var value = new Size(2, 3);

        """;

    [Fact]
    public async Task Members_come_as_properties_then_own_methods_then_objects_then_extension_methods()
    {
        using var script = await _fixture.OpenAsync(RecordWithExtensions + "value.|");
        CompletionList list = await script.CompleteAsync();

        // The record's overrides of object's methods are its own; GetType is object's.
        list.Items.OrderBy(item => item.SortKey)
            .Select(item => item.Label)
            .ShouldBe([
                "Height",
                "Width",
                "Area",
                "Deconstruct",
                "Equals",
                "GetHashCode",
                "ToString",
                "GetType",
                "As<>",
                "Let<>",
                "Pipe<>",
            ]);
    }

    [Fact]
    public async Task A_typed_prefix_ranks_before_the_groups()
    {
        using var script = await _fixture.OpenAsync(RecordWithExtensions + "value.H|");
        CompletionItem[] items = [.. (await script.CompleteAsync()).Items.OrderBy(item => item.SortKey)];

        // As the client ranks them once "H" is typed, which GetHashCode matches too.
        List<RankedCompletion> ranked = new CompletionMatcher().Rank(
            [
                .. items.Select(item => new CompletionCandidate(
                    "H",
                    item.Label,
                    item.FilterText,
                    item.FilterTextIsLabel
                )),
            ],
            TestContext.Current.CancellationToken
        );
        items[ranked[0].Index].Label.ShouldBe("Height");
    }

    [Fact]
    public async Task Methods_of_the_receivers_type_come_before_inherited_ones_and_objects()
    {
        using var script = await _fixture.OpenAsync(
            """
            class Base { public void Zoom() { } public override string ToString() => ""; }
            class Derived : Base { public int Value; public void Move() { } }
            new Derived().|
            """
        );
        CompletionList list = await script.CompleteAsync();

        // A base type's override of object's method stays with object's.
        list.Items.OrderBy(item => item.SortKey)
            .Select(item => item.Label)
            .ShouldBe(["Value", "Move", "Zoom", "Equals", "GetHashCode", "GetType", "ToString"]);
    }

    [Fact]
    public async Task An_extension_blocks_method_comes_with_the_extension_methods()
    {
        using var script = await _fixture.OpenAsync(
            "using ScriptTests.Api.AnyExtensions;\nint reading = 1;\nreading.|"
        );
        string[] labels =
        [
            .. (await script.CompleteAsync()).Items.OrderBy(item => item.SortKey).Select(item => item.Label),
        ];

        labels[^4..].ShouldBe(["As<>", "ClampToByte", "Let<>", "Pipe<>"]);
        labels[^5].ShouldBe("GetType");
    }

    [Fact]
    public async Task A_static_classs_extension_methods_are_its_own_on_the_class()
    {
        using var script = await _fixture.OpenAsync("System.Linq.Enumerable.|");
        string[] labels =
        [
            .. (await script.CompleteAsync()).Items.OrderBy(item => item.SortKey).Select(item => item.Label),
        ];

        labels[0].ShouldBe("Aggregate<>");
        labels[^2..].ShouldBe(["Equals", "ReferenceEquals"]);
    }

    [Fact]
    public async Task A_collections_entry_lists_the_scripts_methods_before_the_globals()
    {
        using var script = await _fixture.OpenAsync(
            "int Absolute() => 1;\nnew System.Collections.Generic.List<int> { 0, | };"
        );
        string[] labels =
        [
            .. (await script.CompleteAsync()).Items.OrderBy(item => item.SortKey).Select(item => item.Label),
        ];

        labels.IndexOf("Absolute").ShouldBeLessThan(labels.IndexOf("Add"));
    }

    [Fact]
    public async Task Variables_and_members_show_their_type_and_methods_their_return_type()
    {
        using var script = await _fixture.OpenAsync(
            "var zebra = 1;\nforeach (var apple in new[] { \"a\" })\n{\n    |\n}"
        );
        CompletionList list = await script.CompleteAsync();
        string? TypeOf(string label) => list.Items.First(item => item.Label == label).LabelDetails?.Description;
        // A var of a reference type is nullable, as its hover says.
        TypeOf("apple").ShouldBe("string?");
        TypeOf("zebra").ShouldBe("int");
        TypeOf("Greeting").ShouldBe("string");
        TypeOf("Add").ShouldBe("int");
        TypeOf("Write").ShouldBe("void");
        TypeOf("Repeat").ShouldBe("string?");
        TypeOf("Pick<>").ShouldBe("T");
        TypeOf("@class").ShouldBe("int");
        // As .NET declares object's.
        TypeOf("ToString").ShouldBe("string?");
        TypeOf("Task").ShouldBeNull();
        TypeOf("await").ShouldBeNull();

        // After a dot, the receiver's members, also extension methods.
        using var access = await _fixture.OpenAsync("using System.Linq;\nGreeting.|");
        CompletionList members = await access.CompleteAsync();
        string? MemberTypeOf(string label) =>
            members.Items.First(item => item.Label == label).LabelDetails?.Description;
        MemberTypeOf("Length").ShouldBe("int");
        MemberTypeOf("ToUpper").ShouldBe("string");
        MemberTypeOf("Count<>").ShouldBe("int");
    }

    [Fact]
    public async Task A_deprecated_item_shows_as_deprecated()
    {
        using var script = await _fixture.OpenAsync("[Obsolete(\"Use New.\")] void Old() {}\nvoid New() {}\nOl|");
        CompletionList list = await script.CompleteAsync();
        list.Items.Single(item => item.Label == "Old").IsDeprecated.ShouldBeTrue();
        list.Items.Single(item => item.Label == "New").IsDeprecated.ShouldBeFalse();
    }

    [Fact]
    public async Task Directives_that_scripts_cannot_use_are_not_suggested()
    {
        using var script = await _fixture.OpenAsync("int line = 1;\n#|");
        string[] labels = [.. (await script.CompleteAsync()).Items.Select(item => item.Label)];
        labels.ShouldContain("region");
        labels.ShouldContain("nullable");
        labels.ShouldNotContain("r");
        labels.ShouldNotContain("load");
        labels.ShouldNotContain("line");

        // Without "r", "region" matches "#r": typing on, as with a space, must not commit it.
        using var typed = await _fixture.OpenAsync("#r|");
        CompletionList list = await typed.CompleteAsync();
        list.Items.ShouldContain(item => item.Label == "region");
        list.Items.ShouldAllBe(item => item.CommitCharacters.Length == 0);
    }

    [Fact]
    public async Task Punctuation_commits_a_member_once_its_name_is_typed()
    {
        using var script = await _fixture.OpenAsync("var length = Greeting.|");
        // Right after the dot, punctuation goes in as it is, and typing a name asks again.
        CompletionList afterDot = await script.CompleteAsync(
            new CompletionTrigger(CompletionTriggerKind.TriggerCharacter, '.')
        );
        afterDot.IsIncomplete.ShouldBeTrue();
        afterDot.Items.Single(item => item.Label == "Length").CommitCharacters.ShouldBeEmpty();

        script.Document.Replace(new TextRange(script.Caret, 0), "Le");
        script.Caret += 2;
        CompletionList typed = await script.CompleteAsync(
            new CompletionTrigger(CompletionTriggerKind.TriggerForIncompleteCompletions)
        );
        typed.IsIncomplete.ShouldBeFalse();
        string commit = typed.Items.Single(item => item.Label == "Length").CommitCharacters;
        commit.ShouldContain('.');
        commit.ShouldContain(';');
        commit.ShouldContain('(');
    }

    [Fact]
    public async Task Nothing_commits_by_punctuation_where_a_new_name_may_be_typed()
    {
        using var script = await _fixture.OpenAsync("var upper = Greeting.Where(c|");
        CompletionList list = await script.CompleteAsync();
        list.Items.ShouldNotBeEmpty();
        list.Items.ShouldAllBe(item => item.CommitCharacters.Length == 0);
    }

    [Fact]
    public async Task Inside_a_word_an_item_inserts_before_the_rest_of_it_or_replaces_it()
    {
        using var script = await _fixture.OpenAsync("awa|totals");
        CompletionList list = await script.CompleteAsync();
        CompletionItem keyword = list.Items.Single(item => item.Label == "await");
        // Enter inserts, and "totals" stays after it; Tab replaces the whole word.
        keyword.Edit.ShouldBe(new CompletionEdit(TextRange.FromBounds(0, script.Caret), "await"));
        keyword.ReplaceRange.ShouldBe(TextRange.FromBounds(0, "awatotals".Length));
        // The server reads the item back with its two ranges.
        CompletionItem resolved = (
            await list.ResolveAsync(keyword, TestContext.Current.CancellationToken)
        ).ShouldNotBeNull();
        resolved.Detail.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_named_argument_puts_in_its_colon_and_over_one_that_follows()
    {
        using var script = await _fixture.OpenAsync("var sum = Add(le|");
        CompletionItem left = (await script.CompleteAsync()).Items.Single(item => item.Label == "left:");
        left.Edit.NewText.ShouldBe("left:");
        // Typed, the colon commits it, and goes in once.
        left.CommitCharacters.ShouldContain(':');

        // One colon stays, also when it is typed.
        const string text = "var sum = Add(le : 1, right: 2);";
        using var followed = await _fixture.OpenAsync(text.Insert(text.IndexOf(" :", StringComparison.Ordinal), "|"));
        left = (await followed.CompleteAsync()).Items.Single(item => item.Label == "left:");
        left.Edit.ShouldBe(
            new CompletionEdit(
                TextRange.FromBounds(text.IndexOf("le", StringComparison.Ordinal), text.IndexOf(':') + 1),
                "left:"
            )
        );
        left.CommitCharacters.ShouldContain(':');

        // After a line break or a comment, the colon stays where it is, and typing another commits nothing.
        foreach (string apart in new[] { "var sum = Add(le|\n: 1, right: 2);", "var sum = Add(le| /* l */ : 1);" })
        {
            using var separated = await _fixture.OpenAsync(apart);
            left = (await separated.CompleteAsync()).Items.Single(item => item.Label == "left:");
            left.Edit.ShouldBe(new CompletionEdit(TextRange.FromBounds(separated.Caret - 2, separated.Caret), "left"));
            left.CommitCharacters.ShouldNotContain(':');
        }
    }

    [Fact]
    public async Task A_colon_opens_a_list_only_in_a_format()
    {
        var colon = new CompletionTrigger(CompletionTriggerKind.TriggerCharacter, ':');
        using var format = await _fixture.OpenAsync("var now = $\"{DateTime.Now:|}\";");
        format.Document.Features.ShouldNotBeNull().Completion.ShouldNotBeNull().TriggerCharacters.ShouldContain(':');
        (await format.CompleteAsync(colon)).Items.ShouldContain(item => item.Label == "d");

        using var argument = await _fixture.OpenAsync("var sum = Add(left:|");
        (await argument.CompleteAsync(colon)).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_documentation_comment_completes_its_tags()
    {
        using var script = await _fixture.OpenAsync("/// <|\nvoid Report() {}");
        script.Document.Features.ShouldNotBeNull().Completion.ShouldNotBeNull().TriggerCharacters.ShouldContain('<');
        CompletionList list = await script.CompleteAsync(
            new CompletionTrigger(CompletionTriggerKind.TriggerCharacter, '<')
        );

        CompletionItem summary = list.Items.Single(item => item.Label == "summary");
        summary.Edit.NewText.ShouldBe("summary");
        // Roslyn describes a tag with nothing: it resolves without a detail to show.
        CompletionItem resolved = (
            await list.ResolveAsync(summary, TestContext.Current.CancellationToken)
        ).ShouldNotBeNull();
        resolved.Detail.ShouldBeNull();
        resolved.Documentation.ShouldBeNull();
        // An element without content goes in whole, over the typed "<", with the caret between its quotes.
        CompletionItem see = list.Items.Single(item => item.Label == "see");
        see.Edit.ShouldBe(new CompletionEdit(new TextRange(4, 1), "<see cref=\"$0\"/>"));
        see.Snippet.ShouldNotBeNull();
        see.FilterText.ShouldBe("<see");
    }

    [Fact]
    public async Task A_member_list_completes_the_type_of_the_receiver()
    {
        using var script = await _fixture.OpenAsync("Greeting.|");
        CompletionList list = await script.CompleteAsync();
        list.Items.ShouldContain(item => item.Label == "Length");
        list.Items.ShouldNotContain(item => item.Label == "await");
    }

    [Fact]
    public async Task A_member_completes_on_the_scripts_top_level_above_a_call()
    {
        // Roslyn reads a dotted name before a call on the next line as a method's return type there, and offers types
        // only: https://github.com/dotnet/roslyn/issues/86862. The server works around it until Roslyn fixes it; this
        // test stays when the workaround goes, and shows whether it can.
        using var script = await _fixture.OpenAsync("global::System.Console.W|\n\nglobal::System.Console.WriteLine();");
        CompletionList list = await script.CompleteAsync();
        CompletionItem writeLine = list.Items.Single(item => item.Label == "WriteLine");
        writeLine.Edit.ShouldBe(
            new CompletionEdit(TextRange.FromBounds(script.Caret - 1, script.Caret), "WriteLine($0)")
        );
        CompletionItem resolved = (
            await list.ResolveAsync(writeLine, TestContext.Current.CancellationToken)
        ).ShouldNotBeNull();
        resolved.Detail.ShouldNotBeNull().ShouldContain("Console.WriteLine(");

        using var member = await _fixture.OpenAsync("Greeting.Le|\nAdd(1, 2);");
        (await member.CompleteAsync()).Items.ShouldContain(item => item.Label == "Length");

        // After a dot, Roslyn reads the next line's first word as a part of the return type too.
        using var awaited = await _fixture.OpenAsync(
            "global::System.Console.BackgroundColor.|\nawait global::System.Threading.Tasks.Task.Delay(100);"
        );
        CompletionItem hasFlag = (await awaited.CompleteAsync()).Items.Single(item => item.Label == "HasFlag");
        hasFlag.Edit.ShouldBe(new CompletionEdit(new TextRange(awaited.Caret, 0), "HasFlag($0)"));

        // The same goes for a method with a body, whose return type then starts on the caret's line.
        using var declaration = await _fixture.OpenAsync(
            "Greeting.|\nSystem.Collections.Generic.List<int> Create() => new();"
        );
        (await declaration.CompleteAsync()).Items.ShouldContain(item => item.Label == "Length");

        // Above a generic return type, Roslyn reads that type as the name of a method without parentheses.
        using var generic = await _fixture.OpenAsync(
            "Greeting.Le|\nSystem.Collections.Generic.List<int> Create() { return new(); }"
        );
        (await generic.CompleteAsync()).Items.ShouldContain(item => item.Label == "Length");

        // A method that the user declares across lines stays one, with its type parameters.
        using var method = await _fixture.OpenAsync(
            "System.Collections.Generic.List<TElem|>\nCreate<TElement>() => new();"
        );
        (await method.CompleteAsync()).Items.ShouldContain(item => item.Label == "TElement");
    }

    [Fact]
    public async Task An_item_resolves_after_the_text_changed()
    {
        using var script = await _fixture.OpenAsync("var text = Gre|");
        CompletionList list = await script.CompleteAsync();
        CompletionItem greeting = list.Items.Single(item => item.Label == "Greeting");
        script.Document.Replace(new TextRange(script.Caret, 0), "e");
        CompletionItem resolved = (
            await list.ResolveAsync(greeting, TestContext.Current.CancellationToken)
        ).ShouldNotBeNull();
        resolved.Documentation.ShouldNotBeNull().Text.ShouldContain("The greeting that scripts read.");
    }

    [Fact]
    public async Task An_escaped_identifier_completes_with_one_at_sign()
    {
        using var script = await _fixture.OpenAsync("var value = @ev|");
        CompletionList list = await script.CompleteAsync();
        TextRange typed = TextRange.FromBounds(script.Caret - 3, script.Caret);

        CompletionItem escaped = list.Items.Single(item => item.Edit.NewText == "@event");
        escaped.Edit.Range.ShouldBe(typed);
        escaped.FilterText.ShouldBe("@event");

        CompletionItem plain = list.Items.Single(item => item.Label == "Everything");
        plain.Edit.Range.ShouldBe(typed);
        plain.Edit.NewText.ShouldBe("Everything");
        plain.FilterText.ShouldBe("@Everything");
    }

    [Fact]
    public async Task An_escaped_word_matches_identifiers_and_no_keyword()
    {
        using var script = await _fixture.OpenAsync("@ev|");
        CompletionList list = await script.CompleteAsync();
        list.Items.Single(item => item.Edit.NewText == "@event").FilterText.ShouldBe("@event");
        list.Items.Single(item => item.Kind == KeywordKind && item.Label == "event").FilterText.ShouldBe("event");
    }

    [Fact]
    public async Task There_is_no_list_after_a_lone_at_sign()
    {
        using var script = await _fixture.OpenAsync("var value = @|");
        (await script.CompleteAsync()).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Hover_shows_an_escaped_identifier()
    {
        using var script = await _fixture.OpenAsync("var value = @class|;");
        HoverText((await script.HoverAsync(script.Caret - 2)).ShouldNotBeNull()).ShouldContain("An identifier");
    }

    [Fact]
    public async Task Semantic_tokens_cover_the_lines_asked_for()
    {
        using var script = await _fixture.OpenAsync(
            "int first = 1;\nvar sum = Add(first, Greeting.Length);\nint last = 2;"
        );
        TextSnapshot snapshot = script.Document.CurrentSnapshot;
        SemanticTokenLines tokens = (
            await script.Document.SemanticTokensAsync(
                new TextPosition(2, 1),
                new TextPosition(2, 38),
                3,
                TestContext.Current.CancellationToken
            )
        ).ShouldNotBeNull();
        tokens.FirstLine.ShouldBe(1);
        int[] line = tokens.Lines.ShouldHaveSingleItem();
        string[] types = [.. line.Chunk(SemanticTokenLines.Stride).Select(t => tokens.Legend.TokenTypes[t[2]])];
        string[] names =
        [
            .. line.Chunk(SemanticTokenLines.Stride)
                .Select(t => snapshot.GetText().Split('\n')[1].Substring(t[0], t[1])),
        ];
        names.ShouldBe(["sum", "Add", "first", "Greeting", "Length"]);
        types.ShouldBe(["variable", "method", "variable", "property", "property"]);
    }

    [Fact]
    public async Task Semantic_tokens_mark_static_members_and_readonly_fields()
    {
        using var script = await _fixture.OpenAsync(
            "class C { public static readonly int Field = 1; public readonly int Inst = 2; public static int M() => 1; }\n"
                + "const int K = 2;\n"
                + "var sum = C.M() + C.Field + new C().Inst + K;"
        );
        SemanticTokenLines tokens = (
            await script.Document.SemanticTokensAsync(
                new TextPosition(3, 1),
                new TextPosition(3, 46),
                3,
                TestContext.Current.CancellationToken
            )
        ).ShouldNotBeNull();
        string line = script.Document.CurrentSnapshot.GetText().Split('\n')[2];
        string[] described =
        [
            .. tokens
                .Lines.ShouldHaveSingleItem()
                .Chunk(SemanticTokenLines.Stride)
                .Select(t =>
                    string.Join(
                        ' ',
                        [
                            line.Substring(t[0], t[1]),
                            tokens.Legend.TokenTypes[t[2]],
                            .. tokens.Legend.TokenModifiers.Where((_, bit) => (t[3] & (1 << bit)) != 0),
                        ]
                    )
                ),
        ];
        described.ShouldBe([
            "sum variable",
            "C class",
            "M method static",
            "C class",
            "Field variable readonly static",
            "C class",
            "Inst variable readonly",
            "K variable readonly static",
        ]);
    }

    [Fact]
    public async Task Documents_of_two_kinds_of_script_see_their_own_globals()
    {
        using var other = await Script<OtherGlobals>.OpenAsync(
            _fixture.Server,
            new CSharpScriptEnvironment<OtherGlobals>(),
            "OtherValue|"
        );
        CompletionList list = await other.CompleteAsync();
        list.Items.ShouldContain(item => item.Label == "OtherValue");
        list.Items.ShouldNotContain(item => item.Label == "Greeting");
    }
}
