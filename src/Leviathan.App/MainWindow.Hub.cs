using Leviathan.Core.Paths;
using Leviathan.ViewModels.Folders;
using Leviathan.ViewModels.Commands;
using Leviathan.ViewModels.Hub;
using Leviathan.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Leviathan.App;

/// <summary>A window of its own for the status hub when it is popped out (spec §16.1).</summary>
internal sealed class HubWindow : Window
{
    public HubWindow(StatusHubPanel panel, Action<HubWindow> closed)
    {
        AppIcon.Apply(this);
        Title = "Leviathan: status";
        Content = panel;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(760, 520));
        Closed += (_, _) =>
        {
            Content = null;
            closed(this);
        };
    }
}

/// <summary>
/// The status hub in the window (spec §16.1, D34): the chevron, the operations chip, Ctrl+Shift+O and the status-bar parts open it;
/// it flies up over the bottom of the file view, or is docked under or beside it, or lives in its own window. This file places the
/// panel and wires the entry points; the rules (what Esc does, the limits of the size) are in <see cref="StatusHubModel"/>.
/// </summary>
public sealed partial class MainWindow
{
    private StatusHubPanel? _hubPanel;
    private HubWindow? _hubWindow;
    private int _operationsDirty;
    private int _activityDirty;
    private ActivityStripModel? _stripModel;

    private void InitHub()
    {
        var hub = _viewModel.Hub;
        hub.Apply(App.Host.HubLayout);
        hub.LayoutChanged += (_, layout) => App.Host.SaveHubLayout(layout);
        App.Host.Activity.Changed += OnActivityChanged;
        App.Host.Background.Changed += OnBackgroundChanged;
        hub.PropertyChanged += (_, _) => OnHubChanged();
        BodyArea.SizeChanged += (_, _) => ApplyHubPlacement();
        App.Host.Operations.Changed += OnOperationsChanged;
        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPointerPressedForHub), true);
        Icons.Bind(HubChevron, static (b, i) => b.Content = i, "chevron-up", 12);
        UpdateOperationsPart();
        _stripModel = new ActivityStripModel(App.Host.Operations);

        // The strip runs from where the address bar starts to where it ends (not edge to edge).
        Address.SizeChanged += (_, _) => AlignStrip();
        Root.SizeChanged += (_, _) => AlignStrip();
        // A click on the lines expands the strip into a card per job (speed along the whole bar, a cancel cross); the icon there opens the Operations panel.
        Strip.JobRequested += (_, _) => Strip.IsExpanded = true;
        Strip.CancelRequested += async (_, id) => await App.Host.Transfers.CancelAsync(id);
        Strip.ConflictDefault = () => App.Host.Settings.Current.Performance.ConflictDefault;
        Strip.ConflictAnswered += async (_, answer) =>
        {
            if (App.Host.Operations.Entries.FirstOrDefault(e => e.Id == answer.JobId) is { } entry)
            {
                await App.Host.JobActions.AnswerConflictsAsync(entry, new Leviathan.Contracts.ConflictAnswer(answer.Rule));
            }
        };
        Strip.ConflictDetailsRequested += (_, id) =>
        {
            if (Content?.XamlRoot is { } root && App.Host.Operations.Entries.FirstOrDefault(e => e.Id == id) is { } entry)
            {
                _ = ConflictPrompt.ShowAsync(root, entry, App.Host.Settings.Current.Performance.ConflictDefault);
            }
        };
        Strip.OperationsRequested += (_, _) => Run(CommandIds.HubToggle, parameter: HubTab.Operations); // opens the list, or closes it when it is showing

        // The panel (four tabs of XAML) is not part of cold start (spec 3.1): it is built a moment after the window is up, while
        // nothing is happening, or at once if the hub was left open or is opened before that.
        Root.Loaded += async (_, _) =>
        {
            if (!_viewModel.Hub.IsOpen)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(900));
            }

            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                EnsureHubPanel();
                WarmHubPages(0);
            });
        };
    }

    // The pages are laid out one per idle step, so none of them is a stall of its own and none is left for the first click (spec §3.2).
    private void WarmHubPages(int index)
    {
        if (_closed || _hubPanel is not { } panel || index >= StatusHubPanel.WarmPageCount)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            panel.WarmPage(index);
            WarmHubPages(index + 1);
        });
    }

    private StatusHubPanel? EnsureHubPanel()
    {
        if (_hubPanel is null && !_closed)
        {
            var hub = _viewModel.Hub;
            var panel = new StatusHubPanel(hub, App.Host.Operations, App.Host.Activity, App.Host.Background, App.Host.Bin) { CanUndo = () => App.Host.Undo.CanUndo };
            _hubPanel = panel;
            BodyArea.Children.Add(panel);
            panel.HeightRequested += (_, height) => hub.SetHeight(height, BodyArea.ActualHeight);
            panel.ExpandRequested += (_, expand) =>
            {
                // As tall as the All settings sheet, so a long list of settings or logs can be read without scrolling; the next click puts the old height back.
                if (expand)
                {
                    _hubHeightBefore = hub.HeightFraction;
                    hub.SetHeight(Root.ActualHeight * Leviathan.ViewModels.Settings.SettingsSheetModel.HeightFraction, BodyArea.ActualHeight);
                }
                else
                {
                    hub.HeightFraction = _hubHeightBefore ?? StatusHubModel.DefaultHeightFraction;
                }
            };
            panel.WidthRequested += (_, width) => hub.SetWidth(width, BodyArea.ActualWidth);
            panel.PlaceRequested += (_, placement) => hub.Place(placement);
            panel.GoToRequested += (_, where) => Run(CommandIds.NavGo, where);
            panel.CancelJobRequested += async (_, id) => await App.Host.Transfers.CancelAsync(id);
            panel.UndoRequested += (_, _) => Run(CommandIds.EditUndo);
            panel.ExportRequested += async (_, export) => await ExportActivityAsync(export.Text, export.Extension);
            panel.ImportRequested += async (_, _) => await ImportActivityAsync();
            panel.SpaceSource = () => _bound is { } shown
                ? new SpaceTabSource(shown.History.Current, shown.Selection.SelectedEntries is { Count: 1 } one ? one[0].Location.ToString() : null, [.. shown.Selection.SelectedEntries.Select(e => e.Location.ToString())])
                : null;
            panel.SpaceItemChosen += (_, choice) => OnSpaceItemChosen(choice);
            ApplyHubPlacement();
            panel.RefreshOperations();
            panel.RefreshActivity();
            panel.RefreshBackground();
        }

        return _hubPanel;
    }

    // The map was clicked (spec §14): show the file in the file list and select it, going to its folder first when that is not the one shown.
    private double? _hubHeightBefore;
    private LocationPath? _pendingSpaceFolder;
    private LocationPath? _pendingSpaceSelect;

    private void OnSpaceItemChosen(SpaceChoice choice)
    {
        if (_bound is not { } tab || !LocationPath.TryParse(choice.Path, out var location))
        {
            return;
        }

        var folder = choice.IsFolder ? location : location.Parent;
        if (folder is not { } target)
        {
            return;
        }

        _pendingSpaceFolder = target;
        _pendingSpaceSelect = choice.IsFolder ? null : location;
        if (!string.Equals(tab.History.Current.ToString(), target.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            Run(CommandIds.NavGo, target.Value);
        }

        TrySelectPendingSpace();
    }

    // Called as the listing fills in: selects the clicked file once its row exists, and gives up when the folder is loaded and does not hold it.
    private void TrySelectPendingSpace()
    {
        if (_pendingSpaceFolder is not { } folder || _bound is not { } tab)
        {
            return;
        }

        if (_pendingSpaceSelect is { } wanted && tab.Items.Rows.FirstOrDefault(r => string.Equals(r.Location.ToString(), wanted.ToString(), StringComparison.OrdinalIgnoreCase)) is { } row)
        {
            _pendingSpaceFolder = _pendingSpaceSelect = null;
            tab.Selection.Click(row);
            FocusFiles();
            RevealSelection();
            return;
        }

        var arrived = string.Equals(tab.History.Current.ToString(), folder.ToString(), StringComparison.OrdinalIgnoreCase);
        if (arrived && (_pendingSpaceSelect is null || tab.Folder.State is not (FolderLoadState.Idle or FolderLoadState.Loading)))
        {
            _pendingSpaceFolder = _pendingSpaceSelect = null;
        }
    }

    // The grid only scrolls to the selection while it has focus, and focus arrives just after the click, so ask it to scroll once the layout is done.
    private void RevealSelection() => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
    {
        var second = _viewModel.Tabs.Selected is { FocusedPane: 1, IsSplit: true };
        var (list, flow) = second ? (FileList2, FlowList2) : (FileList, FlowList);
        if (flow.Visibility == Visibility.Visible)
        {
            flow.RevealNearTop(RowsAboveClickedFile);
        }
        else
        {
            list.RevealNearTop(RowsAboveClickedFile);
        }
    });

    // A file picked on the map is scrolled to this many rows below the top, so it is clear of the hub covering the bottom.
    private const int RowsAboveClickedFile = 3;

    private void OnHubChevronClick(object sender, RoutedEventArgs e) => Run(CommandIds.HubToggle);

    private void OnHubOperationsClick(object sender, RoutedEventArgs e) => Run(CommandIds.HubToggle, parameter: HubTab.Operations);

    // Options > Operations queue: show the Operations tab, never close the hub because it already shows it.
    private void OnHubOperationsMenuClick(object sender, RoutedEventArgs e)
    {
        if (!(_viewModel.Hub.IsOpen && _viewModel.Hub.Tab == HubTab.Operations))
        {
            Run(CommandIds.HubToggle, parameter: HubTab.Operations);
        }
    }

    // Options > Trash (spec 12.5). Toggle would close the hub when the bin tab is already showing, which is not what a menu item means.
    private void OnHubBinClick(object sender, RoutedEventArgs e)
    {
        var hub = _viewModel.Hub;
        if (hub.IsOpen && hub.Tab == HubTab.Deleted)
        {
            return;
        }

        Run(CommandIds.HubToggle, parameter: HubTab.Deleted);
    }

    // Settings > Advanced > Logs: the sheet closes and the hub shows the Logs page (it has no tab of its own any more).
    private void ShowLogs()
    {
        _viewModel.SettingsSheet.Close();
        if (!(_viewModel.Hub.IsOpen && _viewModel.Hub.Tab == HubTab.Activity))
        {
            Run(CommandIds.HubToggle, parameter: HubTab.Activity);
        }
    }

    internal void OnFreeSpaceTapped(object sender, TappedRoutedEventArgs e) => Run(CommandIds.HubToggle, parameter: HubTab.Space);

    private void OnHubChanged()
    {
        var hub = _viewModel.Hub;
        if (hub.IsOpen)
        {
            EnsureHubPanel();
        }

        ApplyHubPlacement();
        if (hub.IsOpen && hub.Tab == HubTab.Operations && App.Host.Operations.UnseenFailures > 0)
        {
            App.Host.Operations.MarkFailuresSeen();
        }

        ToolTipService.SetToolTip(HubChevron, hub.IsOpen ? "Close the status hub (Esc, Ctrl+Shift+O)" : "Operations, activity, background tasks and quick settings (Ctrl+Shift+O)");
        UpdateOperationsPart();
    }

    // Puts the panel where the model says: over the bottom of the file view, under it, beside it, or in its own window.
    private void ApplyHubPlacement()
    {
        if (_hubPanel is not { } panel || _closed)
        {
            return;
        }

        var hub = _viewModel.Hub;
        if (hub.Placement == HubPlacement.PoppedOut && hub.IsOpen)
        {
            OpenHubWindow(panel);
            return;
        }

        if (_hubWindow is not null)
        {
            CloseHubWindow();
        }

        panel.ShowGripFor(hub.Placement);
        panel.Visibility = hub.IsOpen && hub.Placement != HubPlacement.PoppedOut ? Visibility.Visible : Visibility.Collapsed;
        switch (hub.Placement)
        {
            case HubPlacement.DockRight:
                Grid.SetRow(panel, 0);
                Grid.SetRowSpan(panel, 2);
                Grid.SetColumn(panel, 1);
                Grid.SetColumnSpan(panel, 1);
                panel.VerticalAlignment = VerticalAlignment.Stretch;
                panel.HorizontalAlignment = HorizontalAlignment.Right;
                panel.Height = double.NaN;
                panel.Width = hub.Width;
                break;
            case HubPlacement.DockBottom:
                Grid.SetRow(panel, 1);
                Grid.SetRowSpan(panel, 1);
                Grid.SetColumn(panel, 0);
                Grid.SetColumnSpan(panel, 2);
                panel.VerticalAlignment = VerticalAlignment.Stretch;
                panel.HorizontalAlignment = HorizontalAlignment.Stretch;
                panel.Width = double.NaN;
                panel.Height = HeightFor(hub);
                break;
            default:
                Grid.SetRow(panel, 0);
                Grid.SetRowSpan(panel, 2);
                Grid.SetColumn(panel, 0);
                Grid.SetColumnSpan(panel, 2);
                panel.VerticalAlignment = VerticalAlignment.Bottom;
                panel.HorizontalAlignment = HorizontalAlignment.Stretch;
                panel.Width = double.NaN;
                panel.Height = HeightFor(hub);
                break;
        }

        SetListBottomInset(hub.IsOpen && hub.Placement == HubPlacement.Flyout ? HeightFor(hub) : 0);
    }

    // A flyout hub covers the bottom of the file lists; the extra room lets the last rows scroll up clear of it.
    private void SetListBottomInset(double inset)
    {
        FileList.BottomInset = inset;
        FileList2.BottomInset = inset;
        FlowList.BottomInset = inset;
        FlowList2.BottomInset = inset;
    }

    private double HeightFor(StatusHubModel hub) => Math.Max(120, BodyArea.ActualHeight * hub.HeightFraction);

    private void OpenHubWindow(StatusHubPanel panel)
    {
        if (_hubWindow is not null)
        {
            return;
        }

        BodyArea.Children.Remove(panel);
        panel.Width = double.NaN;
        panel.Height = double.NaN;
        panel.ShowGripFor(HubPlacement.PoppedOut);
        panel.Visibility = Visibility.Visible;
        _hubWindow = new HubWindow(panel, OnHubWindowClosed);
        _hubWindow.Activate();
    }

    private void CloseHubWindow()
    {
        var window = _hubWindow;
        _hubWindow = null;
        window?.Close();
        if (_hubPanel is { } panel && !BodyArea.Children.Contains(panel))
        {
            BodyArea.Children.Add(panel);
        }
    }

    // The user closed the pop-out window: the hub goes back to being a closed fly-up.
    private void OnHubWindowClosed(HubWindow window)
    {
        if (!ReferenceEquals(window, _hubWindow))
        {
            return;
        }

        _hubWindow = null;
        if (_hubPanel is { } panel && !BodyArea.Children.Contains(panel))
        {
            BodyArea.Children.Add(panel);
        }

        if (!_closed)
        {
            _viewModel.Hub.Placement = HubPlacement.Flyout;
            _viewModel.Hub.Close();
        }
    }

    // A click anywhere outside an unpinned fly-up closes it (the bar under the sidebar excepted: its parts open and close the hub themselves).
    private void OnPointerPressedForHub(object sender, PointerRoutedEventArgs e)
    {
        var hub = _viewModel.Hub;
        if (_hubPanel is not { } panel || !hub.IsOpen || hub.IsPinned || hub.Placement != HubPlacement.Flyout)
        {
            return;
        }

        if (Inside(panel, e) || Inside(SidebarBar, e) || Inside(Strip, e)) // the strip's own icon toggles the list
        {
            return;
        }

        hub.Dismiss();
    }

    private static bool Inside(FrameworkElement element, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(element).Position;
        return point.X >= 0 && point.Y >= 0 && point.X <= element.ActualWidth && point.Y <= element.ActualHeight;
    }

    // The log grows on whatever thread ran a command; one pass on the UI thread covers a burst.
    private void OnActivityChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _activityDirty, 1) == 0)
        {
            OnUi(() =>
            {
                Interlocked.Exchange(ref _activityDirty, 0);
                _hubPanel?.RefreshActivity();
            });
        }
    }

    /// <summary>"Tab 2, pane 1" for the tab and pane the user is in (the Activity log adds it to navigation lines); null when there is no tab.</summary>
    private string? DescribePlace()
    {
        if (_viewModel.Tabs.Selected is not { } tab)
        {
            return null;
        }

        var number = _viewModel.Tabs.Tabs.IndexOf(tab) + 1;
        return tab.IsSplit ? $"Tab {number}, pane {tab.FocusedPane + 1}" : $"Tab {number}";
    }

    private async Task ImportActivityAsync()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.FileTypeFilter.Add(".json");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            if (await picker.PickSingleFileAsync() is { } file)
            {
                var added = App.Host.Activity.ImportJson(await File.ReadAllTextAsync(file.Path));
                MessageText.Text = added > 0 ? $"Loaded {added:N0} lines from {file.Name}; tick Earlier sessions to see them" : $"{file.Name} is not a Leviathan activity log";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            MessageText.Text = $"Could not open the log: {ex.Message}";
        }
    }

    private async Task ExportActivityAsync(string text, string extension)
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = "leviathan-activity" };
            picker.FileTypeChoices.Add(extension == "json" ? "JSON" : "Text", [$".{extension}"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            if (await picker.PickSaveFileAsync() is { } file)
            {
                await File.WriteAllTextAsync(file.Path, text);
                MessageText.Text = $"Saved the activity log to {file.Name}";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            MessageText.Text = $"Could not save the log: {ex.Message}";
        }
    }

    private void OnBackgroundChanged(object? sender, EventArgs e) => OnUi(() => _hubPanel?.RefreshBackground());

    private void OnOperationsChanged(object? sender, EventArgs e)
    {
        // The worker reports from its own threads, often many times a second: one pass on the UI thread covers them all.
        if (Interlocked.Exchange(ref _operationsDirty, 1) == 0)
        {
            OnUi(() =>
            {
                Interlocked.Exchange(ref _operationsDirty, 0);

                // Progress now arrives about 40 times a second: the strip (cheap) follows every update, the rest (status bar chip,
                // Operations list, prompts) at most four times a second, and at once when the number of jobs changes.
                _stripModel!.Sample();
                var (cards, more) = _stripModel.Cards();
                var lines = _stripModel.Lines;
                Strip.Update(lines, cards, more);
                KeepStripMoving(lines.Count > 0);
                var operations = App.Host.Operations;
                var signature = HashCode.Combine(operations.Entries.Count, operations.ActiveCount, operations.UnseenFailures, operations.OpenPrompts.Count);
                if (Environment.TickCount64 - _slowPassAt < SlowPassMs && signature == _slowPassSignature)
                {
                    // Not yet: one last pass is always made once the updates stop, so the final state is never left out.
                    if (_slowPassTimer is null)
                    {
                        _slowPassTimer = DispatcherQueue.CreateTimer();
                        _slowPassTimer.Interval = TimeSpan.FromMilliseconds(SlowPassMs + 10);
                        _slowPassTimer.IsRepeating = false;
                        _slowPassTimer.Tick += (_, _) => SlowOperationsPass();
                    }

                    _slowPassTimer.Stop();
                    _slowPassTimer.Start();
                    return;
                }

                SlowOperationsPass();
            });
        }
    }

    // Between the worker's reports the bar and the graph edge go on at the average speed (the model predicts, see JobSpeedTrace), so the
    // strip is redrawn about 30 times a second while any job runs, and not at all when none does.
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _stripTimer;

    private void KeepStripMoving(bool running)
    {
        if (!running)
        {
            _stripTimer?.Stop();
            return;
        }

        if (_stripTimer is null)
        {
            _stripTimer = DispatcherQueue.CreateTimer();
            _stripTimer.Interval = TimeSpan.FromMilliseconds(33);
            _stripTimer.Tick += (_, _) =>
            {
                var (cards, more) = _stripModel!.Cards();
                var lines = _stripModel.Lines;
                Strip.Update(lines, cards, more);
                if (lines.Count == 0)
                {
                    _stripTimer!.Stop();
                }
            };
        }

        if (!_stripTimer.IsRunning)
        {
            _stripTimer.Start();
        }
    }

    private const long SlowPassMs = 250;
    private long _slowPassAt;
    private int _slowPassSignature;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _slowPassTimer;

    // The parts of an operations update that are not the strip: the status bar chip, the Operations list, the failure badge and new questions.
    private void SlowOperationsPass()
    {
        var operations = App.Host.Operations;
        _slowPassAt = Environment.TickCount64;
        _slowPassSignature = HashCode.Combine(operations.Entries.Count, operations.ActiveCount, operations.UnseenFailures, operations.OpenPrompts.Count);
        UpdateOperationsPart();
        _hubPanel?.RefreshOperations();
        var hub = _viewModel.Hub;
        if (hub.IsOpen && hub.Tab == HubTab.Operations && operations.UnseenFailures > 0)
        {
            operations.MarkFailuresSeen();
        }

        ShowNewPrompts(hub);
    }

    private readonly HashSet<Guid> _promptsShown = [];

    // A job stopped on "Skip / Retry / Skip all like this" waits for the user; bring the Operations tab up once for each new question
    // so it is not missed (the strip's red tip says the same, but is easy to overlook).
    private void ShowNewPrompts(StatusHubModel hub)
    {
        var fresh = App.Host.Operations.OpenPrompts.Where(_promptsShown.Add).ToList();
        if (fresh.Count == 0)
        {
            return;
        }

        // A name clash is shown the ways the user ticked (spec §12.4): the dialog opens, and/or the progress strip opens with the clash bar under
        // the job's card. With neither ticked, or for any other question, the Operations tab comes up, where the clash has its choices.
        var performance = App.Host.Settings.Current.Performance;
        var clash = App.Host.Operations.Entries.FirstOrDefault(e => e.Conflicts is { } c && fresh.Contains(c.Id));
        if (clash is not null && (performance.ConflictAskDialog || performance.ConflictAskInProgress))
        {
            if (performance.ConflictAskDialog && Content?.XamlRoot is { } root)
            {
                _ = ConflictPrompt.ShowAsync(root, clash, performance.ConflictDefault);
            }

            if (performance.ConflictAskInProgress)
            {
                Strip.IsExpanded = true;
            }

            fresh.RemoveAll(id => clash.Conflicts?.Id == id);
            if (fresh.Count == 0)
            {
                return;
            }
        }

        if (!hub.IsOpen)
        {
            Run(CommandIds.HubToggle, parameter: HubTab.Operations);
        }
        else
        {
            hub.Tab = HubTab.Operations;
        }
    }

    // The chip in the status bar ("2 jobs · 1 queued · 112 MB/s · 2 min left") and the badge for failures nobody has seen.
    private void UpdateOperationsPart()
    {
        var operations = App.Host.Operations;
        var summary = operations.Summary;
        OperationsPart.Visibility = summary.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        OperationsText.Text = summary;
        ToolTipService.SetToolTip(OperationsPart, summary.Length == 0 ? "Show the operations (Ctrl+Shift+O)" : summary + "  (Ctrl+Shift+O)");
        OperationsSparkline.Values = operations.TotalSpeedHistory;
        var failures = operations.UnseenFailures;
        FailurePart.Visibility = failures > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (failures > 0)
        {
            ToolTipService.SetToolTip(FailurePart, operations.LatestUnseenFailure() ?? "A job failed");
        }

        HubBadge.Value = failures;
        HubBadge.Visibility = failures > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AlignStrip()
    {
        if (Root.ActualWidth <= 0)
        {
            return;
        }

        // While the tab is split there is no window-level address bar to line up with: the strip spans the window.
        if (NavRow.Visibility == Visibility.Collapsed)
        {
            Strip.Margin = new Thickness(8, 0, 8, 0);
            return;
        }

        if (Address.ActualWidth <= 0)
        {
            return;
        }

        var left = Address.TransformToVisual(Root).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
        var right = Math.Max(0, Root.ActualWidth - left - Address.ActualWidth);
        Strip.Margin = new Thickness(left, 0, right, 0);
    }

    private bool HandleHubEscape()
    {
        var hub = _viewModel.Hub;
        if (hub.IsOpen && !IsEditingText() && hub.Dismiss())
        {
            return true;
        }

        return false;
    }
}
