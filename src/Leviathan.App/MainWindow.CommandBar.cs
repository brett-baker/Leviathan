using Leviathan.Core.Model;
using Leviathan.Core.Paths;
using Leviathan.Core.Platform;
using Leviathan.ViewModels.CommandBar;
using Leviathan.ViewModels.Commands;
using Leviathan.ViewModels.Folders;
using Leviathan.ViewModels.NewMenu;
using Leviathan.ViewModels.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Leviathan.App;

/// <summary>
/// The command bar (spec §6): the fixed buttons, the context zone that follows the selection, and the New, View, Sort and
/// Group menus. Everything here only decides what to show; clicking runs a command, so the bar, the keys and the action trail
/// share one path. A button whose command is not registered yet (the clipboard group before slice E5) stays disabled.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly TimeSpan FilterDelay = TimeSpan.FromMilliseconds(150);

    private readonly List<AppBarButton> _contextButtons = [];
    private readonly Dictionary<AppBarButton, BarButton> _barButtons = [];
    private string _contextKey = string.Empty;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _filterTimer;
    private bool _syncingFilter;

    /// <inheritdoc />
    public void FocusFilterBox() => FocusSearchBox();

    private void InitializeCommandBar()
    {
        foreach (var (button, model) in new (AppBarButton, BarButton)[]
        {
            (CutButton, new BarButton(CommandIds.EditCut, "Cut", string.Empty, "Ctrl+X")),
            (CopyButton, new BarButton(CommandIds.EditCopy, "Copy", string.Empty, "Ctrl+C")),
            (RenameButton, new BarButton(CommandIds.EditRename, "Rename", string.Empty, "F2")),
            (DeleteButton, new BarButton(CommandIds.EditDelete, "Delete", string.Empty, "Del")),
            (UndoButton, new BarButton(CommandIds.EditUndo, "Undo", string.Empty, "Ctrl+Z")),
            (RedoButton, new BarButton(CommandIds.EditRedo, "Redo", string.Empty, "Ctrl+Y")),
        })
        {
            _barButtons[button] = model;
            ToolTipService.SetToolTip(button, model.Tooltip);
        }

        ToolTipService.SetToolTip(PasteButton, "Paste (Ctrl+V)");
        _viewModel.PropertyChanged += OnWindowPropertyChanged;
        ApplyPreviewPane();
        RefreshCommandBar();
        OnUndoChanged(null, EventArgs.Empty);
    }

    /// <summary>The history changed (from any window): the buttons enable and their tooltips say what they would undo or redo (spec §12.5).</summary>
    private void OnUndoChanged(object? sender, EventArgs e) => OnUi(() =>
    {
        var undo = App.Host.Undo;
        ToolTipService.SetToolTip(UndoButton, undo.UndoTitle is { } u ? $"Undo {u} (Ctrl+Z)" : "Undo (Ctrl+Z)");
        ToolTipService.SetToolTip(RedoButton, undo.RedoTitle is { } r ? $"Redo {r} (Ctrl+Y)" : "Redo (Ctrl+Y)");
        RefreshCommandBar();
    });

    private void OnWindowPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewModels.Windows.WindowViewModel.ShowPreview)
            or nameof(ViewModels.Windows.WindowViewModel.PreviewWidth)
            or nameof(ViewModels.Windows.WindowViewModel.CurrentVideoHeight)
            or nameof(ViewModels.Windows.WindowViewModel.VideoSize)
            or nameof(ViewModels.Windows.WindowViewModel.PreviewCollapsed)
            or nameof(ViewModels.Windows.WindowViewModel.DetailsCollapsed))
        {
            OnUi(ApplyPreviewPane);
        }
    }

    private void OnPreviewToggleClick(object sender, RoutedEventArgs e) => Run(CommandIds.PreviewPane);

    private void OnPaneSingleClick(object sender, RoutedEventArgs e) => RunPaneCommand(CommandIds.PaneSingle);

    // The split button works on the orientation it shows: the tab's own while split, else side by side.
    private void OnPaneSideClick(object sender, RoutedEventArgs e) =>
        RunPaneCommand(_viewModel.Tabs.Selected is { IsSplit: true, Panes: ViewModels.Tabs.PaneLayout.TopBottom } ? CommandIds.PaneTopBottom : CommandIds.PaneSideBySide);

    // Choosing the layout the tab already has leaves it alone (the toggle command would close the split).
    private void OnPaneSideItemClick(object sender, RoutedEventArgs e) => ChoosePaneLayout(ViewModels.Tabs.PaneLayout.SideBySide, CommandIds.PaneSideBySide);

    private void OnPaneStackedItemClick(object sender, RoutedEventArgs e) => ChoosePaneLayout(ViewModels.Tabs.PaneLayout.TopBottom, CommandIds.PaneTopBottom);

    private void ChoosePaneLayout(ViewModels.Tabs.PaneLayout wanted, CommandId command)
    {
        var current = _viewModel.Tabs.Selected is { IsSplit: true } tab ? tab.Panes : ViewModels.Tabs.PaneLayout.Single;
        if (current != wanted)
        {
            RunPaneCommand(command);
        }
    }

    // Enabled state ----------------------------------------------------------------------------------------------------

    /// <summary>Brings the enabled state of every bar control, and the context zone, in line with the tab and its selection.</summary>
    private void RefreshCommandBar()
    {
        foreach (var (button, model) in _barButtons)
        {
            button.IsEnabled = _commands.CanExecute(model.Command);
        }

        PasteButton.IsEnabled = _commands.CanExecute(CommandIds.EditPaste);
        PasteIntoNewFolderItem.IsEnabled = _commands.CanExecute(CommandIds.EditPasteIntoNewFolder);

        // A disabled Paste says why (spec §6.1).
        ToolTipService.SetToolTip(PasteButton, PasteButton.IsEnabled ? "Paste (Ctrl+V)"
            : !App.Host.FileClipboard.HasFiles ? "Nothing to paste: copy or cut files first"
            : "Files cannot be pasted into this location");
        NewButton.IsEnabled = _commands.CanExecute(CommandIds.NewFolder);
        var hasTab = _bound is not null;
        ViewButton.IsEnabled = SortButton.IsEnabled = GroupButton.IsEnabled = SearchBox.IsEnabled = hasTab;
        foreach (var dot in TagDots.Children.OfType<Button>())
        {
            dot.IsEnabled = _bound?.Selection.Count > 0;
        }

        TagsMenuButton.IsEnabled = _bound?.Selection.Count > 0;
        RefreshContextZone();
    }

    private void RefreshContextZone()
    {
        if (_bound is not { } tab)
        {
            ReplaceContextButtons([]);
            _contextKey = string.Empty;
            return;
        }

        var selected = tab.Selection.SelectedEntries;
        var selection = ContextActions.Classify(selected);
        var wanted = ContextActions.For(selection, _commands);
        var key = $"{selection}:{string.Join(',', wanted.Select(w => w.Command.Value))}";
        if (key != _contextKey)
        {
            _contextKey = key;
            ReplaceContextButtons(wanted);
        }

        foreach (var button in _contextButtons)
        {
            var model = _barButtons[button];
            button.IsEnabled = _commands.CanExecute(model.Command, ContextActions.ContextOf(model, selected, tab.History.Current));
        }
    }

    private void ReplaceContextButtons(IReadOnlyList<BarButton> wanted)
    {
        foreach (var old in _contextButtons)
        {
            Bar.PrimaryCommands.Remove(old);
            _barButtons.Remove(old);
        }

        _contextButtons.Clear();
        foreach (var model in wanted)
        {
            var button = new AppBarButton { Label = model.Title, Icon = Icons.OfGlyph(model.Glyph, 20) };
            ToolTipService.SetToolTip(button, model.Tooltip);
            AutomationProperties.SetName(button, model.Title);
            button.Click += OnBarButtonClick;
            _barButtons[button] = model;
            _contextButtons.Add(button);
            Bar.PrimaryCommands.Add(button);
        }

        ScheduleCommandRowLayout();
    }

    private void OnBarButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is not AppBarButton button || !_barButtons.TryGetValue(button, out var model) || _bound is not { } tab)
        {
            return;
        }

        if (model.Command == CommandIds.SelectByPattern)
        {
            AskForPattern(button);
            return;
        }

        if (_contextButtons.Contains(button))
        {
            var context = ContextActions.ContextOf(model, tab.Selection.SelectedEntries, tab.History.Current);
            Run(model.Command, context.Target, context.Parameter);
        }
        else
        {
            Run(model.Command);
        }
    }

    private void OnPasteClick(SplitButton sender, SplitButtonClickEventArgs args) => Run(CommandIds.EditPaste);

    private void OnPasteIntoNewFolderClick(object sender, RoutedEventArgs e) => Run(CommandIds.EditPasteIntoNewFolder);

    /// <summary>The clipboard changed (here or in another application): Paste enables or disables itself.</summary>
    private Leviathan.ViewModels.Transfers.CutMarks _shownCut = Leviathan.ViewModels.Transfers.CutMarks.None;

    private void OnClipboardChanged(object? sender, EventArgs e) => OnUi(() =>
    {
        RefreshCommandBar();

        // Cut files are drawn faded (spec §6.1): the rows in view are drawn again when the cut changes, and only then.
        var cut = App.Host.FileClipboard.Cut;
        if (!ReferenceEquals(cut, _shownCut))
        {
            _shownCut = cut;
            FileList.RefreshIcons();
            FlowList.RefreshIcons();
            FileList2.RefreshIcons();
            FlowList2.RefreshIcons();
        }
    });

    /// <summary>"Select by pattern": asks for a wildcard such as <c>*.mkv</c> in a small flyout and selects what matches.</summary>
    private void AskForPattern(FrameworkElement anchor)
    {
        var box = new TextBox { PlaceholderText = "*.mkv", Width = 200, AcceptsReturn = false };
        var flyout = new Flyout { Content = new StackPanel { Spacing = 8, Children = { new TextBlock { Text = "Select items matching" }, box } } };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                flyout.Hide();
                Run(CommandIds.SelectByPattern, box.Text);
            }
        };
        flyout.Opened += (_, _) => box.Focus(FocusState.Programmatic);
        flyout.ShowAt(anchor);
    }

    // New menu ---------------------------------------------------------------------------------------------------------

    private async void OnNewMenuOpening(object? sender, object e) => await FillNewItemsAsync(NewMenu.Items);

    /// <summary>Fills a New menu (the command bar's, or the submenu of the right-click menu on empty space) from the catalog of spec §6.1.</summary>
    private async Task FillNewItemsAsync(IList<MenuFlyoutItemBase> items)
    {
        items.Clear();
        var pending = App.Host.NewItems.TemplatesAsync();
        if (!pending.IsCompleted)
        {
            // The registry scan is still running (a cold start). The Folder item works without it.
            items.Add(NewItemFor(NewItemService.FolderTemplate));
            items.Add(new MenuFlyoutItem { Text = "Loading more…", IsEnabled = false });
        }

        IReadOnlyList<NewItemTemplate> templates;
        try
        {
            templates = await pending;
        }
        catch (OperationCanceledException)
        {
            return;
        }

        items.Clear();
        NewItemSource? previous = null;
        foreach (var template in templates)
        {
            if (previous is { } source && source != template.Source)
            {
                items.Add(new MenuFlyoutSeparator());
            }

            previous = template.Source;
            items.Add(NewItemFor(template));
        }

        items.Add(new MenuFlyoutSeparator());
        var manage = new MenuFlyoutItem { Text = "Manage templates…", Icon = Icons.OfGlyph("") };
        manage.Click += OnManageTemplatesClick;
        items.Add(manage);
    }

    /// <summary>The icon of a New menu entry: the folder, or a picture, sound, video, archive, code or plain file icon by the kind of file it makes.</summary>
    private static string NewItemIconKey(NewItemTemplate template)
    {
        if (template.Content is FolderContent)
        {
            return "folder";
        }

        var ext = template.Extension.TrimStart('.').ToLowerInvariant();
        if (Leviathan.Search.FileTypes.IsKind(ext, Leviathan.Search.FileTypeKind.Image))
        {
            return "photo";
        }

        if (Leviathan.Search.FileTypes.IsKind(ext, Leviathan.Search.FileTypeKind.Audio))
        {
            return "music";
        }

        if (Leviathan.Search.FileTypes.IsKind(ext, Leviathan.Search.FileTypeKind.Video))
        {
            return "video";
        }

        if (Leviathan.Search.FileTypes.IsKind(ext, Leviathan.Search.FileTypeKind.Archive))
        {
            return "archive";
        }

        return Leviathan.Search.FileTypes.IsKind(ext, Leviathan.Search.FileTypeKind.Code) ? "code" : "file";
    }

    private MenuFlyoutItem NewItemFor(NewItemTemplate template)
    {
        var item = new MenuFlyoutItem
        {
            Text = template.DisplayName,
            Icon = Icons.Of(NewItemIconKey(template)),
            IsEnabled = _commands.CanExecute(CommandIds.NewItem, new CommandContext(template.Id)),
        };
        if (template.Content is FolderContent)
        {
            item.KeyboardAcceleratorTextOverride = "Ctrl+Shift+N";
        }

        item.Click += (_, _) => Run(CommandIds.NewItem, template.Id);
        return item;
    }

    private async void OnManageTemplatesClick(object sender, RoutedEventArgs e)
    {
        // Open the templates folder (created on first use) so the user can drop files in; the next menu reads it again.
        var folder = NewMenuOptions.ForThisMachine().UserTemplatesFolder;
        try
        {
            await Task.Run(() => Directory.CreateDirectory(folder));
            App.Host.NewItems.Refresh();
            Run(CommandIds.TabOpenInNewTab, folder, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageText.Text = $"The templates folder could not be opened: {ex.Message}";
        }
    }

    // View, Sort and Group menus ---------------------------------------------------------------------------------------

    private void OnViewMenuOpening(object? sender, object e)
    {
        ViewMenu.Items.Clear();
        if (_bound is not { } tab)
        {
            return;
        }

        foreach (var (layout, title, glyph, available) in new (ViewLayout, string, string, bool)[]
        {
            (ViewLayout.Details, "Details", "", true),
            (ViewLayout.List, "List", "", true),
            (ViewLayout.Tiles, "Tiles", "", true),
            (ViewLayout.Thumbnails, "Thumbnails", "", true),
            (ViewLayout.Gallery, "Gallery", "", true),
        })
        {
            var item = new RadioMenuFlyoutItem { Text = title, GroupName = "layout", IsChecked = tab.Layout == layout, IsEnabled = available, Icon = Icons.OfGlyph(glyph) };
            item.Click += (_, _) => Run(CommandIds.ViewLayout, parameter: layout);
            ViewMenu.Items.Add(item);
        }

        var bigger = new MenuFlyoutItem { Text = "Larger thumbnails", Icon = Icons.OfGlyph(""), IsEnabled = _commands.CanExecute(CommandIds.ViewZoom, new CommandContext(null, 1)) };
        bigger.Click += (_, _) => Run(CommandIds.ViewZoom, parameter: 1);
        var smaller = new MenuFlyoutItem { Text = "Smaller thumbnails", Icon = Icons.OfGlyph(""), IsEnabled = _commands.CanExecute(CommandIds.ViewZoom, new CommandContext(null, -1)) };
        smaller.Click += (_, _) => Run(CommandIds.ViewZoom, parameter: -1);
        ViewMenu.Items.Add(new MenuFlyoutSeparator());
        var columns = new MenuFlyoutItem { Text = "Columns…", Icon = Icons.OfGlyph("\uE9D5"), IsEnabled = tab.Layout == ViewLayout.Details };
        columns.Click += async (_, _) => await ShowColumnChooserAsync();
        ViewMenu.Items.Add(columns);
        ViewMenu.Items.Add(new MenuFlyoutSeparator());
        ViewMenu.Items.Add(bigger);
        ViewMenu.Items.Add(smaller);
        ViewMenu.Items.Add(new MenuFlyoutSeparator());

        var hidden = new ToggleMenuFlyoutItem { Text = "Show hidden items", IsChecked = App.Host.ViewOptions.ShowHidden };
        hidden.Click += (_, _) => Run(CommandIds.ViewHidden);
        var sidebar = new ToggleMenuFlyoutItem { Text = "Sidebar", IsChecked = !_viewModel.SidebarCollapsed, KeyboardAcceleratorTextOverride = "Ctrl+B" };
        sidebar.Click += (_, _) => Run(CommandIds.ViewSidebar);
        ViewMenu.Items.Add(sidebar);
        var preview = new ToggleMenuFlyoutItem { Text = "Preview pane", IsChecked = _viewModel.ShowPreview, KeyboardAcceleratorTextOverride = "Alt+P" };
        preview.Click += (_, _) => Run(CommandIds.PreviewPane);
        ViewMenu.Items.Add(hidden);
        ViewMenu.Items.Add(preview);
        var card = new ToggleMenuFlyoutItem { Text = "Drive and folder summary", IsChecked = !App.Host.DriveCards.IsCollapsed };
        card.Click += (_, _) => Run(CommandIds.DriveCardToggle);
        ViewMenu.Items.Add(card);

        ViewMenu.Items.Add(new MenuFlyoutSeparator());
        foreach (var (text, command, keys) in new[]
        {
            ("One pane", CommandIds.PaneSingle, string.Empty),
            ("Split side by side", CommandIds.PaneSideBySide, @"Ctrl+\"),
            ("Split top and bottom", CommandIds.PaneTopBottom, @"Ctrl+Shift+\"),
        })
        {
            var item = new MenuFlyoutItem { Text = text, KeyboardAcceleratorTextOverride = keys };
            item.Click += (_, _) => RunPaneCommand(command);
            ViewMenu.Items.Add(item);
        }

        // What two panes can do together; each is greyed out unless the tab is split (and, for copy and move, something is selected).
        ViewMenu.Items.Add(new MenuFlyoutSeparator());
        foreach (var (text, command, keys) in new[]
        {
            ("Copy to the other pane", CommandIds.PaneCopyToOther, "F5"),
            ("Move to the other pane", CommandIds.PaneMoveToOther, "F6"),
            ("Swap the panes", CommandIds.PaneSwap, "Ctrl+Shift+S"),
            ("Same folder in the other pane", CommandIds.PaneSameFolder, "Alt+="),
        })
        {
            var item = new MenuFlyoutItem { Text = text, KeyboardAcceleratorTextOverride = keys, IsEnabled = _commands.CanExecute(command, new CommandContext(null)) };
            item.Click += (_, _) => Run(command);
            ViewMenu.Items.Add(item);
        }
    }

    private void OnSortMenuOpening(object? sender, object e)
    {
        SortMenu.Items.Clear();
        if (_bound is not { } tab)
        {
            return;
        }

        var primary = tab.Items.Sort.Count > 0 ? tab.Items.Sort[0] : new SortKey("name");
        foreach (var column in FileColumns.All.Where(c => c.Id != FileColumns.Tags.Id))
        {
            var item = new RadioMenuFlyoutItem { Text = column.Title, GroupName = "sort", IsChecked = primary.Column.Equals(column.Id, StringComparison.OrdinalIgnoreCase) };
            item.Click += (_, _) => Run(CommandIds.SortBy, column.Id);
            SortMenu.Items.Add(item);
        }

        SortMenu.Items.Add(new MenuFlyoutSeparator());
        AddRadio(SortMenu, "Ascending", "direction", primary.Direction == SortDirection.Ascending, CommandIds.SortDirection, "asc");
        AddRadio(SortMenu, "Descending", "direction", primary.Direction == SortDirection.Descending, CommandIds.SortDirection, "desc");
        SortMenu.Items.Add(new MenuFlyoutSeparator());
        AddRadio(SortMenu, "Folders first", "folders", tab.Items.Folders == FolderPlacement.First, CommandIds.FolderPlacement, nameof(FolderPlacement.First));
        AddRadio(SortMenu, "Folders mixed with files", "folders", tab.Items.Folders == FolderPlacement.Mixed, CommandIds.FolderPlacement, nameof(FolderPlacement.Mixed));
        AddRadio(SortMenu, "Folders last", "folders", tab.Items.Folders == FolderPlacement.Last, CommandIds.FolderPlacement, nameof(FolderPlacement.Last));
    }

    private void OnGroupMenuOpening(object? sender, object e)
    {
        GroupMenu.Items.Clear();
        if (_bound is not { } tab)
        {
            return;
        }

        AddRadio(GroupMenu, "None", "group", tab.Items.GroupBy is null, CommandIds.GroupBy, string.Empty);
        foreach (var column in FileColumns.All.Where(c => c.Group is not null))
        {
            AddRadio(GroupMenu, column.Title, "group", string.Equals(tab.Items.GroupBy, column.Id, StringComparison.OrdinalIgnoreCase), CommandIds.GroupBy, column.Id);
        }
    }

    private void AddRadio(MenuFlyout menu, string text, string group, bool isChecked, CommandId command, string target)
    {
        var item = new RadioMenuFlyoutItem { Text = text, GroupName = group, IsChecked = isChecked };
        item.Click += (_, _) => Run(command, target);
        menu.Items.Add(item);
    }

    // Filter half of the search box ------------------------------------------------------------------------------------

    private Microsoft.UI.Dispatching.DispatcherQueueTimer CreateFilterTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = FilterDelay;
        timer.IsRepeating = false;
        timer.Tick += (_, _) => Run(CommandIds.FilterSet, SearchBox.Text);
        return timer;
    }

    /// <summary>True while a text box has the keyboard, so Ctrl+A and the clipboard keys edit text instead of selecting rows.</summary>
    private bool IsEditingText() => FocusManager.GetFocusedElement(Content.XamlRoot) is TextBox or PasswordBox or RichEditBox;
}
