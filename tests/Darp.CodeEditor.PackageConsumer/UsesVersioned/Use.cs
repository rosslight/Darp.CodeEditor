namespace ConsumerUsesVersioned;

/// <summary>Calls the package, in whichever version the script API has.</summary>
public static class Use
{
    /// <summary>The package's text.</summary>
    public static string Text() => ConsumerVersioned.Text.Value();
}
