namespace Sample.Shell;

/// <summary>Samples under one name in the pane, such as the C# scripts.</summary>
/// <param name="Title">The group's name in the pane.</param>
/// <param name="Samples">The group's samples, in the pane's order.</param>
public sealed record SampleGroup(string Title, IReadOnlyList<SampleBase> Samples);
