namespace ConsumerVersioned;

/// <summary>The same text in both versions; the second takes it from its dependency.</summary>
public static class Text
{
    /// <summary>The text.</summary>
#if WITH_DEPENDENCY
    public static string Value() => ConsumerVersionedDependency.Source.Text;
#else
    public static string Value() => "versioned";
#endif
}
