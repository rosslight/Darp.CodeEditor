using CommunityToolkit.Mvvm.ComponentModel;
using Darp.CodeEditor;

namespace Sample.Shell;

/// <summary>A line of a sample's Output: what a session printed, or what the app says about a run.</summary>
/// <param name="Script">The script the line is about, as a tag before it; null for what a session printed.</param>
/// <param name="Text">The line.</param>
/// <param name="Kind">How the line looks.</param>
public sealed record OutputLine(string? Script, string Text, OutputKind Kind)
{
    /// <summary>A place in a script that the line points to, such as where it failed; null for none.</summary>
    public SourceLink? Link { get; init; }
}

/// <summary>How an <see cref="OutputLine"/> looks.</summary>
public enum OutputKind
{
    /// <summary>What a script printed.</summary>
    Printed,

    /// <summary>What the app says about a run, such as that it started.</summary>
    Info,

    /// <summary>A failure.</summary>
    Error,
}

/// <summary>A range in a document's text that a link selects, such as a compile error or the line that threw.</summary>
/// <param name="Text">The link's text.</param>
/// <param name="Document">The tab with the document.</param>
/// <param name="Snapshot">The text that <paramref name="Range"/> refers to: the compiled text, which may be older.</param>
/// <param name="Range">The range to select.</param>
public sealed record SourceLink(string Text, SampleDocument Document, TextSnapshot Snapshot, TextRange Range);

/// <summary>A call from a script to the app, for the sample's Bridge tab. The UI thread owns it.</summary>
/// <param name="Time">When the app received the call.</param>
/// <param name="Form">A call, which the script waits for, a notification, or a stream.</param>
/// <param name="Text">The call, as the script wrote it.</param>
public sealed partial class BridgeCall(DateTime time, string form, string text) : ObservableObject
{
    public string Time { get; } = time.ToString("HH:mm:ss.f", System.Globalization.CultureInfo.InvariantCulture);

    public string Form { get; } = form;

    public string Text { get; } = text;

    /// <summary>The app's answer, once it has one; null for a notification and while the app answers.</summary>
    [ObservableProperty]
    public partial string? Answer { get; set; }
}
