using Leviathan.Core.Paths;
using Leviathan.SpaceMap;
using Leviathan.ViewModels.Commands;
using Leviathan.ViewModels.Folders;
using Leviathan.ViewModels.Hub;
using Leviathan.ViewModels.SpaceMap;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Leviathan.App;

/// <summary>What the Space tab needs to know about the file view: the folder shown and the item selected in it.</summary>
/// <param name="Folder">The folder the active pane shows.</param>
/// <param name="SelectedPath">The one item selected there, or null when none or several are.</param>
/// <param name="SelectedPaths">Every item selected there.</param>
internal sealed record SpaceTabSource(LocationPath Folder, string? SelectedPath, IReadOnlyList<string> SelectedPaths);

/// <summary>A rectangle of the map was clicked.</summary>
/// <param name="Path">The file, or the folder whose small items the rectangle stands for.</param>
/// <param name="IsFolder">True for a folder.</param>
internal sealed record SpaceChoice(string Path, bool IsFolder);

/// <summary>
/// The Space tab of the status hub (spec §14, §16.1): the whole panel is a WinDirStat-style map of every file under the folder the active pane shows, one colour
/// per file type with a legend underneath. There is no list of its own: the file list is the way to move about, so the map follows it (the folder shown is
/// the zoom, the item selected is outlined), and a click on a rectangle selects that file in the list. The scan is the same cached, resumable scan the old
/// window used, started when the tab is open and stopped when it is not; navigating inside the scanned folder zooms without scanning again.
/// </summary>
internal sealed partial class StatusHubPanel
{
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _spaceTimer;
    private SpaceScanSession? _spaceSession;
    private string _spaceRoot = string.Empty;
    private SpaceMapFrame? _spaceFrame;
    private string _spaceStamp = string.Empty;
    private string _spaceTip = string.Empty;
    private int _spaceBuilding;
    private bool _spaceDirty;
    private int? _spaceHighlight;

    /// <summary>Where the tab reads the folder shown and the selection; set by the window.</summary>
    internal Func<SpaceTabSource?>? SpaceSource { get; set; }

    /// <summary>A rectangle of the map was clicked: select that item in the file view.</summary>
    internal event EventHandler<SpaceChoice>? SpaceItemChosen;

    private bool _spaceShutDown;

    /// <summary>The window is closing: stop the timer and the scan, and ignore anything still queued (a tick after teardown throws on <c>ActualWidth</c>).</summary>
    internal void ShutDownSpace()
    {
        _spaceShutDown = true;
        _spaceTimer?.Stop();
        StopSpaceScan();
    }

    private void SyncSpaceTimer()
    {
        var visible = _model.IsOpen && _model.Tab == HubTab.Space;
        if (visible)
        {
            _spaceTimer ??= CreateSpaceTimer();
            if (!_spaceTimer.IsRunning)
            {
                _spaceTimer.Start();
            }

            _spaceStamp = string.Empty;
            RefreshSpace();
        }
        else
        {
            _spaceTimer?.Stop();
            StopSpaceScan();
        }
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer CreateSpaceTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(900);
        timer.Tick += (_, _) => RefreshSpace();
        return timer;
    }

    // A stopped scan is saved, so opening the tab again continues it instead of starting over.
    private void StopSpaceScan()
    {
        _spaceSession?.Cancel();
        _spaceSession = null;
        _spaceFrame = null;
        _spaceRoot = string.Empty;
    }

    private void ShowSpaceMessage(string text)
    {
        SpaceMessage.Text = text;
        SpaceMessage.Visibility = Visibility.Visible;
        SpaceMapImage.Source = null;
        SpaceSummary.Text = string.Empty;
        SpaceLegend.Children.Clear();
        SpaceRescan.IsEnabled = false;
        _spaceFrame = null;
    }

    private static bool IsInside(string root, string path)
    {
        var rootPath = root.TrimEnd('\\');
        var wanted = path.TrimEnd('\\');
        return string.Equals(rootPath, wanted, StringComparison.OrdinalIgnoreCase) || wanted.StartsWith(rootPath + "\\", StringComparison.OrdinalIgnoreCase);
    }

    private void StartSpaceScan(LocationPath folder, bool fresh)
    {
        StopSpaceScan();
        var scanner = App.Host.SpaceScanner;
        var session = scanner.Start(folder, fresh ? null : scanner.Saved(folder));
        _spaceSession = session;
        _spaceRoot = folder.ToString();
        _spaceStamp = string.Empty;
        _ = session.Completion.ContinueWith(_ => DispatcherQueue.TryEnqueue(() =>
        {
            _spaceStamp = string.Empty;
            RefreshSpace();
        }), TaskScheduler.Default);
    }

    /// <summary>Redraws the tab if the folder, the selection, the scan or the size changed since it was last drawn. Cheap when nothing did.</summary>
    internal void RefreshSpace()
    {
        if (_spaceShutDown || !_ready || !_model.IsOpen || _model.Tab != HubTab.Space)
        {
            return;
        }

        var source = SpaceSource?.Invoke();
        if (source is null || !LocationKinds.IsFolderOnDriveOrShare(source.Folder))
        {
            StopSpaceScan();
            ShowSpaceMessage("Open a folder, a drive or a share to see where its space goes.");
            return;
        }

        int width, height;
        try
        {
            width = (int)SpaceMapHost.ActualWidth;
            height = (int)SpaceMapHost.ActualHeight;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // The window is being torn down.
            ShutDownSpace();
            return;
        }

        if (width < 40 || height < 40)
        {
            return;
        }

        var folderPath = source.Folder.ToString();
        if (_spaceSession is null || !IsInside(_spaceRoot, folderPath))
        {
            StartSpaceScan(source.Folder, fresh: false);
        }

        var session = _spaceSession!;
        var progress = session.Progress;
        var dark = ActualTheme == ElementTheme.Dark;
        var stamp = $"{folderPath}|{string.Join('|', source.SelectedPaths)}|{width}x{height}|{progress.Files}|{progress.FoldersListed}|{progress.IsComplete}|{_spaceHighlight}|{dark}";
        if (stamp == _spaceStamp)
        {
            return;
        }

        if (Interlocked.Exchange(ref _spaceBuilding, 1) == 1)
        {
            _spaceDirty = true;
            return;
        }

        _spaceStamp = stamp;
        var state = new SpaceMapState(session.Root, ColorMode.Extension, 0, null, new HashSet<SpaceNode>(), false, folderPath, source.SelectedPath, source.SelectedPaths);
        _ = Task.Run(() => SpaceMapFrames.Build(session, state, width, height, DateTimeOffset.UtcNow)).ContinueWith(task =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                Volatile.Write(ref _spaceBuilding, 0);
                if (!_spaceShutDown && !task.IsFaulted && session == _spaceSession)
                {
                    ApplySpaceFrame(task.Result, width, height, dark);
                }

                if (_spaceDirty)
                {
                    _spaceDirty = false;
                    RefreshSpace();
                }
            });
        }, TaskScheduler.Default);
    }

    private void ApplySpaceFrame(SpaceMapFrame frame, int width, int height, bool dark)
    {
        _spaceFrame = frame;
        SpaceMessage.Visibility = Visibility.Collapsed;
        SpaceRescan.IsEnabled = true;
        SpaceSummary.Text = frame.Status;
        using (UiTrace.Begin("SpaceTab.Render"))
        {
            SpaceMapImage.Source = TreemapBitmap.Render(frame.Tiles, ColorMode.Extension, width, height, dark, frame.Marked, _spaceHighlight);
        }

        BuildSpaceLegend(frame.Legend);
    }

    private void BuildSpaceLegend(IReadOnlyList<LegendEntry> legend)
    {
        SpaceLegend.Children.Clear();
        var total = Math.Max(1, legend.Sum(e => e.Bytes));
        foreach (var entry in legend)
        {
            var (r, g, b) = TreemapBitmap.ColourOf(ColorMode.Extension, entry.Category);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            row.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(ColorHelper.FromArgb(255, r, g, b)), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = $"{entry.Label}  {DisplayFormat.Size(entry.Bytes)}  {(double)entry.Bytes / total:0%}", FontSize = 12 });
            var picked = _spaceHighlight == entry.Category;
            var button = new Button
            {
                Content = row,
                Tag = entry.Category,
                Padding = new Thickness(6, 2, 6, 2),
                MinHeight = 0,
                BorderThickness = new Thickness(picked ? 1 : 0),
            };
            ToolTipService.SetToolTip(button, $"{entry.Files:N0} files. Click to show only these on the map.");
            button.Click += OnSpaceLegendClick;
            SpaceLegend.Children.Add(button);
        }
    }

    private void OnSpaceLegendClick(object sender, RoutedEventArgs e)
    {
        var category = (int)((Button)sender).Tag;
        _spaceHighlight = _spaceHighlight == category ? null : category;
        _spaceStamp = string.Empty;
        RefreshSpace();
    }

    private void OnSpaceRescanClick(object sender, RoutedEventArgs e)
    {
        if (SpaceSource?.Invoke() is { } source && LocationKinds.IsFolderOnDriveOrShare(source.Folder))
        {
            StartSpaceScan(source.Folder, fresh: true);
            RefreshSpace();
        }
    }

    private void OnSpaceMapSizeChanged(object sender, SizeChangedEventArgs e)
    {
        _spaceStamp = string.Empty;
        RefreshSpace();
    }

    private void OnSpaceMapPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(SpaceMapImage);
        if (_spaceFrame is not null && point.Properties.IsLeftButtonPressed && SpaceMapFrames.NodeAt(_spaceFrame, point.Position.X, point.Position.Y) is { } node)
        {
            SpaceItemChosen?.Invoke(this, new SpaceChoice(node.FullPath, node.IsFolder));
        }
    }

    private void OnSpaceMapMoved(object sender, PointerRoutedEventArgs e)
    {
        var position = e.GetCurrentPoint(SpaceMapImage).Position;
        var node = _spaceFrame is null ? null : SpaceMapFrames.NodeAt(_spaceFrame, position.X, position.Y);
        var tip = node is null ? string.Empty : $"{node.FullPath}{(node.IsFolder ? " (folder)" : string.Empty)}\n{DisplayFormat.Size(node.Size)}";
        if (tip != _spaceTip)
        {
            _spaceTip = tip;
            ToolTipService.SetToolTip(SpaceMapImage, tip.Length == 0 ? null : tip);
        }
    }
}
