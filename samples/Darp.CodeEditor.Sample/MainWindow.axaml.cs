using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Darp.CodeEditor;
using FluentAvalonia.UI.Controls;
using FluentAvalonia.UI.Windowing;
using Sample.Localization;
using Sample.Samples;
using Sample.Settings;
using Sample.Shell;

namespace Sample;

/// <summary>
/// The shell: the title bar with the commands and the run button, the samples in the pane, the page, and the status
/// bar. The page shows a sample, with one editor for all its tabs, or the settings. The window does what involves
/// dialogs and menus; the page does what involves the editor.
/// </summary>
public sealed partial class MainWindow : FAAppWindow
{
    private static readonly Indentation[] s_indentations =
    [
        Indentation.Spaces(2),
        Indentation.Spaces(4),
        Indentation.Tabs(4),
    ];

    private MainViewModel? _viewModel;

    /// <summary>
    /// Keeps the pane's selected item from being invoked: by a tap, or by Enter or Space. FluentAvalonia 3.1.0 keeps
    /// such an invoke for the next selection, which then looks for that item's control, and the item of a sample in a
    /// closed group has none: it throws. The selected item has nothing to invoke, so it only closes the pane, as
    /// FluentAvalonia would. Class handlers run before FluentAvalonia's own, for every item: samples and settings.
    /// </summary>
    static MainWindow()
    {
        TappedEvent.AddClassHandler<FANavigationViewItem>(KeepSelectedFromInvoking);
        KeyDownEvent.AddClassHandler<FANavigationViewItem>(
            (item, e) =>
            {
                if (e.Key is Key.Enter or Key.Space)
                    KeepSelectedFromInvoking(item, e);
            }
        );
    }

    private static void KeepSelectedFromInvoking(FANavigationViewItem item, RoutedEventArgs e)
    {
        if (!item.IsSelected || item.FindAncestorOfType<FANavigationView>() is not { } navigation)
            return;
        e.Handled = true;
        if (navigation.DisplayMode != FANavigationViewDisplayMode.Expanded)
            navigation.IsPaneOpen = false;
    }

    public MainWindow()
    {
        InitializeComponent();
        TitleBar.ExtendsContentIntoTitleBar = true;
        TitleBar.Height = 44;
        // The number box handles Enter itself, to commit its value.
        LineNumber.AddHandler(KeyUpEvent, OnLineNumberKeyUp, handledEventsToo: true);
        // The app's shortcuts. The editor handles its own keys, such as Ctrl+F, and leaves these to the app.
        AddShortcut("Ctrl+S", SaveAsync);
        AddShortcut("Ctrl+G", OpenGoToLine);
        AddShortcut("Alt+Z", ToggleWordWrap);
        AddShortcut("Ctrl+OemComma", ShowSettings);
        AddShortcut("Shift+F10", Run);
        AddShortcut("Ctrl+F2", StopAsync);
    }

    /// <summary>
    /// The title bar's text after a document's name for its state. Its values are the state and the app's language,
    /// so that it changes with the language.
    /// </summary>
    public static FuncMultiValueConverter<object?, string> StateText { get; } =
        new(values =>
        {
            Strings strings = Strings.Default;
            return values.FirstOrDefault() switch
            {
                DocumentState.ReadOnly => $"· {strings.StateReadOnly}",
                DocumentState.NoFile => $"· {strings.StateNoFile}",
                DocumentState.Unsaved => $"· {strings.StateUnsaved}",
                DocumentState.Saved => $"· {strings.StateSaved}",
                DocumentState.DeletedOnDisk => $"· {strings.StateDeletedOnDisk}",
                _ => "",
            };
        });

    /// <summary>The run button's tooltip. Its values are the shown script's run state and the app's language.</summary>
    public static FuncMultiValueConverter<object?, string> RunTip { get; } =
        new(values =>
            values.FirstOrDefault() switch
            {
                RunState.Running => Strings.Default.StopTip,
                RunState.Stopping => Strings.Default.ForceStopTip,
                _ => Strings.Default.RunTip,
            }
        );

    /// <summary>The status bar's text for a document's indentation. Its values are the indentation and the app's language.</summary>
    public static FuncMultiValueConverter<object?, string?> IndentationText { get; } =
        new(values => values.FirstOrDefault() is Indentation indentation ? Describe(indentation) : null);

    private AppSettings? Settings => _viewModel?.Settings;

    private SampleDocument? ShownDocument => _viewModel?.ShownDocument;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _viewModel = DataContext as MainViewModel;
        // The app opens on its first sample.
        if (_viewModel is not null)
            Navigation.SelectedItem = _viewModel.Selected;
    }

    private void OnNavigationSelectionChanged(object? sender, FANavigationViewSelectionChangedEventArgs e)
    {
        if (_viewModel is not { } viewModel)
            return;
        viewModel.ShowsSettings = e.SelectedItem == SettingsItem;
        if (e.SelectedItem is SampleBase sample)
            viewModel.Selected = sample;
    }

    private void OnDisplayModeChanged(object? sender, FANavigationViewDisplayModeChangedEventArgs e)
    {
        bool expanded = e.DisplayMode == FANavigationViewDisplayMode.Expanded;
        PaneButton.IsVisible = !expanded;
        // FluentAvalonia keeps a pane that the app closed, with ☰ or a tap on the selected sample, closed once the
        // window is wide again. Wide windows have no ☰ to open it, so they open it themselves.
        if (expanded)
            Navigation.IsPaneOpen = true;
    }

    private void OnPaneButtonClick(object? sender, RoutedEventArgs e) => Navigation.IsPaneOpen = !Navigation.IsPaneOpen;

    private void ShowSettings() => Navigation.SelectedItem = SettingsItem;

    private void OnServerClick(object? sender, RoutedEventArgs e) => ShowSettings();

    // The run button: runs the shown script, stops it, and forces the stop.

    private async void OnRun(object? sender, RoutedEventArgs e)
    {
        if (ShownDocument is not { } script || _viewModel?.Selected is not ScriptSample sample)
            return;
        if (script.RunState == RunState.Idle)
            await sample.RunAsync(script);
        else
            await StopAsync();
    }

    /// <summary>Runs the shown script, without waiting for the run: the shortcut works for other scripts meanwhile.</summary>
    private async void Run()
    {
        if (ShownDocument is { RunState: RunState.Idle } script && _viewModel?.Selected is ScriptSample sample)
            await sample.RunAsync(script);
    }

    /// <summary>Stops the shown script's run; once stopping, kills its session.</summary>
    private Task StopAsync()
    {
        if (ShownDocument is not { } script || _viewModel?.Selected is not ScriptSample sample)
            return Task.CompletedTask;
        if (script.RunState == RunState.Stopping)
            return sample.ForceStopAsync();
        sample.Stop(script);
        return Task.CompletedTask;
    }

    // The title bar's commands.

    private async void OnSave(object? sender, RoutedEventArgs e) => await SaveAsync();

    private void OnUndo(object? sender, RoutedEventArgs e) => Page.Undo();

    private void OnRedo(object? sender, RoutedEventArgs e) => Page.Redo();

    private void OnFind(object? sender, RoutedEventArgs e) => Page.Find();

    private void OnMore(object? sender, RoutedEventArgs e) => ShowAttachedFlyout(sender);

    private void OnView(object? sender, RoutedEventArgs e) => ShowAttachedFlyout(sender);

    private static void ShowAttachedFlyout(object? sender)
    {
        if (sender is Control button)
            FlyoutBase.ShowAttachedFlyout(button);
    }

    /// <summary>Saves the shown document, if it has a file.</summary>
    private async Task SaveAsync()
    {
        if (ShownDocument is not { File: not null } document || _viewModel is not { } viewModel)
            return;
        try
        {
            await viewModel.Selected.SaveAsync(document);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await ShowErrorAsync(Strings.Default.FormatSaveFailed(document.Name), exception.Message);
        }
    }

    /// <summary>
    /// Fills the ⋯ menu: in narrow windows the commands whose buttons are hidden, then the sample's own commands, and
    /// the commands that have no button.
    /// </summary>
    private void OnMoreMenuOpening(object? sender, EventArgs e)
    {
        if (sender is not FAMenuFlyout menu || _viewModel is not { } viewModel)
            return;
        Strings strings = Strings.Default;
        SampleDocument? shown = ShownDocument;
        menu.Items.Clear();
        if (!UndoButton.IsVisible)
        {
            menu.Items.Add(MenuItem(strings.Undo, FASymbol.Undo, Page.Undo, shown?.Document.CanUndo == true));
            menu.Items.Add(MenuItem(strings.Redo, FASymbol.Redo, Page.Redo, shown?.Document.CanRedo == true));
            menu.Items.Add(MenuItem(strings.Find, FASymbol.Find, Page.Find, shown is not null));
            if (shown?.File is not null)
                menu.Items.Add(MenuItem(strings.Save, FASymbol.Save, async () => await SaveAsync()));
            var viewItem = new FAMenuFlyoutSubItem
            {
                Text = strings.View,
                IconSource = new FASymbolIconSource { Symbol = FASymbol.View },
            };
            FillViewMenu(viewItem.Items);
            menu.Items.Add(viewItem);
            menu.Items.Add(new FAMenuFlyoutSeparator());
        }
        if (!viewModel.ShowsSettings && viewModel.Selected.Commands is { Count: > 0 } commands)
        {
            menu.Items.Add(new FAMenuFlyoutItem { Text = viewModel.Selected.CommandsCaption, IsEnabled = false });
            foreach (SampleCommand command in commands)
                menu.Items.Add(MenuItem(command.Text, icon: null, () => RunCommand(command)));
            menu.Items.Add(new FAMenuFlyoutSeparator());
        }
        bool canEdit = shown is { IsReadOnly: false };
        menu.Items.Add(MenuItem(strings.InsertDateTime, FASymbol.Calendar, Page.InsertDateTime, canEdit));
        FAMenuFlyoutItem goToLine = MenuItem(strings.GoToLineMenu, FASymbol.Go, OpenGoToLine, shown is not null);
        goToLine.InputGesture = KeyGesture.Parse("Ctrl+G");
        menu.Items.Add(goToLine);
    }

    /// <summary>Runs a sample's command, and shows what keeps it from working with a file.</summary>
    private async void RunCommand(SampleCommand command)
    {
        try
        {
            command.Run();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await ShowErrorAsync(Strings.Default.FormatCommandFailed(command.Text), exception.Message);
        }
    }

    private void ToggleWordWrap()
    {
        if (Settings is { } settings)
            settings.WordWrap = !settings.WordWrap;
    }

    private void OnViewMenuOpening(object? sender, EventArgs e)
    {
        if (sender is FAMenuFlyout menu)
            FillViewMenu(menu.Items);
    }

    /// <summary>The view's options: how the editor shows its text. They last as long as the app runs.</summary>
    private void FillViewMenu(System.Collections.IList items)
    {
        items.Clear();
        if (Settings is not { } settings)
            return;
        var wordWrap = new FAToggleMenuFlyoutItem
        {
            Text = Strings.Default.WordWrap,
            IsChecked = settings.WordWrap,
            InputGesture = KeyGesture.Parse("Alt+Z"),
        };
        wordWrap.Click += (_, _) => ToggleWordWrap();
        var lineNumbers = new FAToggleMenuFlyoutItem
        {
            Text = Strings.Default.LineNumbers,
            IsChecked = settings.ShowLineNumbers,
        };
        lineNumbers.Click += (_, _) => settings.ShowLineNumbers = !settings.ShowLineNumbers;
        var fontSize = new FAMenuFlyoutSubItem { Text = Strings.Default.FontSize };
        foreach (double size in settings.FontSizes)
        {
            var item = new FARadioMenuFlyoutItem
            {
                Text = size.ToString(Strings.Default.Culture),
                IsChecked = settings.FontSize == size,
            };
            item.Click += (_, _) => settings.FontSize = size;
            fontSize.Items.Add(item);
        }
        items.Add(wordWrap);
        items.Add(lineNumbers);
        items.Add(new FAMenuFlyoutSeparator());
        items.Add(fontSize);
    }

    private static FAMenuFlyoutItem MenuItem(string text, FASymbol? icon, Action action, bool isEnabled = true)
    {
        var item = new FAMenuFlyoutItem
        {
            Text = text,
            IconSource = icon is { } symbol ? new FASymbolIconSource { Symbol = symbol } : null,
            IsEnabled = isEnabled,
        };
        item.Click += (_, _) => action();
        return item;
    }

    private Task ShowErrorAsync(string title, string message) =>
        new FAContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = Strings.Default.Ok,
        }.ShowAsync(this);

    // The status bar.

    private void OpenGoToLine()
    {
        if (ShownDocument is not null)
            CaretButton.Flyout?.ShowAt(CaretButton);
    }

    private void OnGoToLineOpened(object? sender, EventArgs e)
    {
        if (ShownDocument is not { } document)
            return;
        TextSnapshot snapshot = document.Document.CurrentSnapshot;
        LineNumber.Maximum = snapshot.GetPosition(snapshot.Length).Line;
        LineNumber.Value = Page.CaretPosition.Line;
        // Once the flyout shows, which is after it opened.
        Dispatcher.Post(() => LineNumber.Focus());
    }

    private void OnLineNumberKeyUp(object? sender, KeyEventArgs e)
    {
        // The key going down committed the value.
        if (e.Key != Key.Enter || double.IsNaN(LineNumber.Value))
            return;
        CaretButton.Flyout?.Hide();
        Page.GoToLine((int)LineNumber.Value);
    }

    private void OnIndentationMenuOpening(object? sender, EventArgs e)
    {
        if (sender is not FAMenuFlyout menu || ShownDocument?.Document is not { } document)
            return;
        menu.Items.Clear();
        foreach (Indentation indentation in s_indentations)
        {
            var item = new FARadioMenuFlyoutItem
            {
                Text = Describe(indentation),
                IsChecked = document.Indentation == indentation,
            };
            // Every editor that shows the document indents so from now on. The text stays as it is.
            item.Click += (_, _) => document.Indentation = indentation;
            menu.Items.Add(item);
        }
    }

    private static string Describe(Indentation indentation) =>
        indentation.UseTabs
            ? Strings.Default.FormatIndentTabs(indentation.Size)
            : Strings.Default.FormatIndentSpaces(indentation.Size);

    private void AddShortcut(string gesture, Action action) =>
        KeyBindings.Add(
            new KeyBinding
            {
                Gesture = KeyGesture.Parse(gesture),
                Command = new RelayCommand(action, IsNotRecordingKey),
            }
        );

    private void AddShortcut(string gesture, Func<Task> action) =>
        KeyBindings.Add(
            new KeyBinding
            {
                Gesture = KeyGesture.Parse(gesture),
                Command = new AsyncRelayCommand(action, IsNotRecordingKey),
            }
        );

    /// <summary>Key bindings run before key events, so a key being recorded on the settings page must pass them.</summary>
    private bool IsNotRecordingKey() => Settings?.Hotkeys.Recording is null;
}
