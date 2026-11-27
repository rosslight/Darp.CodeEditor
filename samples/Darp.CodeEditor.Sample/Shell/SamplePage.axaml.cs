using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Darp.CodeEditor;
using Sample.Localization;

namespace Sample.Shell;

/// <summary>
/// The sample page: the sample's tabs, one editor for all of them, and the panel below it. Its public members are what
/// the title bar and the status bar need from the editor.
/// </summary>
public sealed partial class SamplePage : UserControl
{
    /// <summary>Defines the <see cref="CaretPosition"/> property.</summary>
    public static readonly DirectProperty<SamplePage, TextPosition> CaretPositionProperty =
        AvaloniaProperty.RegisterDirect<SamplePage, TextPosition>(nameof(CaretPosition), page => page.CaretPosition);

    private MainViewModel? _viewModel;

    /// <summary>The document the editor shows.</summary>
    private SampleDocument? _shown;

    /// <summary>The sample whose Output and Bridge the panel follows.</summary>
    private SampleBase? _sample;

    public SamplePage()
    {
        InitializeComponent();
        Editor.PropertyChanged += (_, e) =>
        {
            if (e.Property == CodeEditor.CaretPositionProperty)
                RaisePropertyChanged(CaretPositionProperty, default, CaretPosition);
        };
    }

    /// <summary>Whether a tab shows the dot of unsaved changes: saving would write its file.</summary>
    public static FuncValueConverter<DocumentState, bool> HasChangesToSave { get; } =
        new(state => state is DocumentState.Unsaved or DocumentState.DeletedOnDisk);

    public static FuncValueConverter<int, bool> IsPositive { get; } = new(count => count > 0);

    /// <summary>The caret's line and column, for the status bar.</summary>
    public TextPosition CaretPosition => Editor.CaretPosition;

    public void Undo()
    {
        Editor.Document?.Undo();
        Editor.Focus();
    }

    public void Redo()
    {
        Editor.Document?.Redo();
        Editor.Focus();
    }

    public void Find() => Editor.OpenSearch();

    public void InsertDateTime()
    {
        // Replaces the selection, as typing does, in one step that the user can undo.
        Editor.Document?.Replace(Editor.Selection.Range, DateTime.Now.ToString("g", Strings.Default.Culture));
        Editor.Focus();
    }

    /// <summary>Puts the caret at the start of <paramref name="line"/>, counted from 1, and scrolls it into view.</summary>
    public void GoToLine(int line)
    {
        if (Editor.Document is not { } document)
            return;
        int offset = document.CurrentSnapshot.GetOffset(new TextPosition(line, 1));
        Editor.Selection = new TextSelection(offset);
        Editor.ScrollTo(new TextRange(offset, 0));
        Editor.Focus();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
            _viewModel.PropertyChanged -= OnViewModelChanged;
        _viewModel = DataContext as MainViewModel;
        _viewModel?.Settings.Hotkeys.Use(Editor.KeyBindings);
        if (_viewModel is not null)
            _viewModel.PropertyChanged += OnViewModelChanged;
        Follow(_viewModel?.Selected);
        Show(_viewModel?.PageDocument);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Selected))
            Follow(_viewModel?.Selected);
        else if (e.PropertyName == nameof(MainViewModel.PageDocument))
            Show(_viewModel?.PageDocument);
    }

    /// <summary>
    /// Shows <paramref name="document"/> where the user left it. The caret, the selection and the scroll position
    /// belong to the editor, so the page saves them for the document it leaves and restores them for the one it shows.
    /// </summary>
    private void Show(SampleDocument? document)
    {
        if (document == _shown)
            return;
        if (_shown is not null)
            _shown.ViewState = Editor.SaveViewState();
        _shown = document;
        Editor.Document = document?.Document;
        if (document?.ViewState is { } state)
            Editor.RestoreViewState(state);
        Editor.Focus();
    }

    /// <summary>Keeps the newest lines of the sample's Output and Bridge in view.</summary>
    private void Follow(SampleBase? sample)
    {
        if (_sample is not null)
        {
            _sample.Output.CollectionChanged -= OnOutputChanged;
            _sample.Bridge.CollectionChanged -= OnBridgeChanged;
        }
        _sample = sample;
        if (_sample is not null)
        {
            _sample.Output.CollectionChanged += OnOutputChanged;
            _sample.Bridge.CollectionChanged += OnBridgeChanged;
        }
        ScrollToEnd(OutputScroll);
        ScrollToEnd(BridgeScroll);
    }

    private void OnOutputChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScrollToEnd(OutputScroll);

    private void OnBridgeChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScrollToEnd(BridgeScroll);

    /// <summary>Scrolls to the end once the new lines are laid out.</summary>
    private static void ScrollToEnd(ScrollViewer scroll) =>
        Dispatcher.UIThread.Post(scroll.ScrollToEnd, DispatcherPriority.Background);

    /// <summary>
    /// Shows <paramref name="document"/> and selects <paramref name="range"/> in it. The range refers to
    /// <paramref name="snapshot"/>, such as the text a server analyzed or a script was compiled from; the user may
    /// have typed since, so it is mapped to the current text.
    /// </summary>
    private void Select(SampleDocument document, TextSnapshot snapshot, TextRange range)
    {
        if (_viewModel is null)
            return;
        _viewModel.Selected.Current = document;
        TextRange current = document.Document.MapToCurrent(snapshot, range);
        Editor.Selection = new TextSelection(current.Start, current.End);
        Editor.ScrollTo(current);
        Editor.Focus();
    }

    private void OnTab(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && (sender as Control)?.DataContext is SampleDocument tab)
            _viewModel.Selected.Current = tab;
    }

    private void OnBarAction(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is SampleCommand command)
            command.Run();
    }

    private void OnPanelTab(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is null || sender is not Control { Tag: SamplePanels tab })
            return;
        _viewModel.Selected.PanelTab = tab;
        _viewModel.IsPanelOpen = true;
    }

    private void OnClear(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Selected is not { } sample)
            return;
        if (sample.PanelTab == SamplePanels.Output)
            sample.Output.Clear();
        else if (sample.PanelTab == SamplePanels.Bridge)
            sample.Bridge.Clear();
    }

    private void OnTogglePanel(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
            _viewModel.IsPanelOpen = !_viewModel.IsPanelOpen;
    }

    private void OnLink(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is OutputLine { Link: { } link })
            Select(link.Document, link.Snapshot, link.Range);
    }

    /// <summary>Selects the tapped problem in the editor, wherever in its row the tap was.</summary>
    private void OnProblem(object? sender, TappedEventArgs e)
    {
        if ((e.Source as StyledElement)?.DataContext is Diagnostic problem && _shown is { } document)
            Select(document, problem.Snapshot, problem.Range);
    }

    private void OnCut(object? sender, RoutedEventArgs e) => Editor.Cut();

    private void OnCopy(object? sender, RoutedEventArgs e) => Editor.Copy();

    private void OnPaste(object? sender, RoutedEventArgs e) => Editor.Paste();

    private void OnSelectAll(object? sender, RoutedEventArgs e) => Editor.SelectAll();
}
