using Avalonia.Controls;
using Avalonia.Controls.Templates;
using FluentAvalonia.UI.Controls;

namespace Sample.Shell;

/// <summary>
/// Builds the navigation pane's items for the samples. The pane's other items, the groups and Settings, are items
/// already, and stay as they are: with a plain item template, the navigation view would build them from the samples'
/// template too.
/// </summary>
public sealed class NavigationItemSelector : FADataTemplateSelector
{
    private static readonly IDataTemplate s_itself = new FuncDataTemplate<Control>((control, _) => control);

    public IDataTemplate? Sample { get; set; }

    protected override IDataTemplate SelectTemplateCore(object item) =>
        item is SampleBase ? Sample ?? throw new InvalidOperationException("Sample has no template.") : s_itself;
}
