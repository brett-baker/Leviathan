using Leviathan.ViewModels.Triage.Learning;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Leviathan.App;

/// <summary>
/// The reject-reason chips under the video: the user's own short titles, always visible, one click to discard with that reason (or
/// the key with the chip's number: 1 to 9, and 0 for the tenth). Right-click removes a reason, holding one and sliding reorders them, and they wrap onto more
/// rows rather than scroll. The description a reason carries is for the learning and is never shown here. The list starts empty.
/// </summary>
internal sealed partial class TriageWindow
{
    private static readonly SolidColorBrush ChipBackground = new(ColorHelper.FromArgb(0xFF, 0x3A, 0x1F, 0x22));
    private static readonly SolidColorBrush ChipBorder = new(ColorHelper.FromArgb(0xFF, 0x7A, 0x3B, 0x41));
    private static readonly SolidColorBrush ChipText = new(ColorHelper.FromArgb(0xFF, 0xFF, 0xB3, 0xB7));
    private static readonly SolidColorBrush ChipHint = new(ColorHelper.FromArgb(0xFF, 0xA8, 0xA8, 0xA8));

    private bool _reasonsHooked;

    // Whether learning was on when this triage began (Settings, Triage, Learning). Off, there is no chip bar, no number-key discard
    // and no history; a change in Settings applies from the next triage.
    private bool _learning;

    // The list is read once off the UI thread (it comes from a file), so the keys and the chips never wait for the disk.
    private async Task LoadReasonsAsync()
    {
        ReasonBar.Visibility = _learning ? Visibility.Visible : Visibility.Collapsed;
        if (!_learning)
        {
            return;
        }

        await Task.Run(() => App.Host.RejectReasons.Reasons.Count);
        if (!_reasonsHooked)
        {
            _reasonsHooked = true;
            App.Host.RejectReasons.Changed += OnReasonsChanged;
        }

        ShowReasonChips();
    }

    private void OnReasonsChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(ShowReasonChips);

    private void UnhookReasons()
    {
        UnhookLearning();
        if (_reasonsHooked)
        {
            _reasonsHooked = false;
            App.Host.RejectReasons.Changed -= OnReasonsChanged;
        }
    }

    // The id of the reason in position n (1 to 10) of the list, for the keys 1 to 9 and 0.
    private string? ReasonAt(int number) => _learning ? App.Host.RejectReasons.Reasons.ElementAtOrDefault(number - 1)?.Id : null;

    private void ShowReasonChips()
    {
        ReasonChips.Children.Clear();
        var reasons = App.Host.RejectReasons.Reasons;
        for (var i = 0; i < reasons.Count; i++)
        {
            ReasonChips.Children.Add(NewChip(reasons[i], i + 1));
        }

        var add = new Button
        {
            Content = reasons.Count == 0 ? "+ Add a reject reason" : "+",
            Height = 32,
            Padding = new Thickness(10, 0, 10, 0),
            CornerRadius = new CornerRadius(6),
            IsTabStop = false,
            Background = new SolidColorBrush(Colors.Transparent),
        };
        ToolTipService.SetToolTip(add, "Add a reason for discarding. Only its title shows here.");
        add.Click += async (_, _) =>
        {
            await EditReasonAsync(null);
            Root.Focus(FocusState.Programmatic);
        };
        ReasonChips.Children.Add(add);
    }

    private Button NewChip(RejectReason reason, int position)
    {
        var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        label.Children.Add(new TextBlock { Text = reason.Title, Foreground = ChipText, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        if (position <= 10)
        {
            // The first nine are the keys 1 to 9, the tenth is the key 0.
            label.Children.Add(new TextBlock { Text = (position % 10).ToString(System.Globalization.CultureInfo.InvariantCulture), Foreground = ChipHint, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        }

        var chip = new Button
        {
            Content = label,
            Height = 32,
            Padding = new Thickness(10, 0, 10, 0),
            CornerRadius = new CornerRadius(6),
            IsTabStop = false,
            Background = ChipBackground,
            BorderBrush = ChipBorder,
            Tag = reason.Id,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(chip, $"Discard because: {reason.Title}");
        ToolTipService.SetToolTip(chip, "Click: discard with this reason\nRight-click: remove it\nCtrl+click: edit it\nHold, then slide: change the order");

        // Click discards; Ctrl+click edits (the description lives there); right-click removes at once; hold and slide puts it somewhere else in the list.
        chip.Click += async (_, _) =>
        {
            if (Environment.TickCount64 < _ignoreClicksUntil)
            {
                return;
            }

            if (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
            {
                await EditReasonAsync(reason);
                Root.Focus(FocusState.Programmatic);
            }
            else
            {
                await DiscardBecauseAsync(reason.Id);
            }
        };
        chip.RightTapped += async (_, e) =>
        {
            e.Handled = true;
            await Task.Run(() => App.Host.RejectReasons.Remove(reason.Id));
            Root.Focus(FocusState.Programmatic);
        };
        chip.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnChipPressed), true);
        chip.AddHandler(UIElement.PointerMovedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnChipMoved), true);
        chip.AddHandler(UIElement.PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnChipReleased), true);
        chip.AddHandler(UIElement.PointerCaptureLostEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnChipCaptureLost), true);
        return chip;
    }

    // Reordering: press and hold a chip for a moment (it dims), slide to the place you want (that chip lights up), let go. A quick click
    // still discards. This is done with the pointer events directly because a button in a drag-and-drop never reliably starts one.
    private static readonly TimeSpan HoldToDrag = TimeSpan.FromMilliseconds(350);
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _holdTimer;
    private Button? _heldChip;
    private Microsoft.UI.Xaml.Input.Pointer? _heldPointer;
    private Windows.Foundation.Point _pressedAt;
    private bool _reordering;
    private int _dropIndex = -1;
    private long _ignoreClicksUntil;

    private void OnChipPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var chip = (Button)sender;
        if (!e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed)
        {
            return;
        }

        CancelHold();
        _heldChip = chip;
        _heldPointer = e.Pointer;
        _pressedAt = e.GetCurrentPoint(ReasonChips).Position;
        _holdTimer = DispatcherQueue.CreateTimer();
        _holdTimer.Interval = HoldToDrag;
        _holdTimer.IsRepeating = false;
        _holdTimer.Tick += (_, _) =>
        {
            if (_heldChip is { } held && _heldPointer is { } pointer && held.CapturePointer(pointer))
            {
                _reordering = true;
                held.Opacity = 0.55;
            }
        };
        _holdTimer.Start();
    }

    private void OnChipMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_heldChip is null)
        {
            return;
        }

        var point = e.GetCurrentPoint(ReasonChips).Position;
        if (!_reordering)
        {
            // Moving before the hold is up means it is a click or a scrub, not a reorder.
            if (Math.Abs(point.X - _pressedAt.X) > 8 || Math.Abs(point.Y - _pressedAt.Y) > 8)
            {
                CancelHold();
            }

            return;
        }

        _dropIndex = NearestChipIndex(point);
        foreach (var (child, index) in ReasonChips.Children.OfType<Button>().Where(b => b.Tag is string).Select((b, i) => (b, i)))
        {
            child.BorderThickness = new Thickness(index == _dropIndex && child != _heldChip ? 3 : 1);
            child.BorderBrush = index == _dropIndex && child != _heldChip ? ChipText : ChipBorder;
        }
    }

    private void OnChipReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_reordering && _heldChip?.Tag is string id && _dropIndex >= 0)
        {
            _ignoreClicksUntil = Environment.TickCount64 + 400; // the button would otherwise click as the finger lifts
            var target = _dropIndex;
            CancelHold();
            _ = Task.Run(() => App.Host.RejectReasons.Move(id, target)).ContinueWith(
                _ => DispatcherQueue.TryEnqueue(() => Root.Focus(FocusState.Programmatic)),
                TaskScheduler.Default);
            return;
        }

        if (_reordering)
        {
            _ignoreClicksUntil = Environment.TickCount64 + 400;
        }

        CancelHold();
    }

    private void OnChipCaptureLost(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) => CancelHold();

    private void CancelHold()
    {
        _holdTimer?.Stop();
        _holdTimer = null;
        if (_heldChip is { } chip)
        {
            chip.Opacity = 1;
            chip.ReleasePointerCaptures();
        }

        foreach (var child in ReasonChips.Children.OfType<Button>().Where(b => b.Tag is string))
        {
            child.BorderThickness = new Thickness(1);
            child.BorderBrush = ChipBorder;
        }

        _heldChip = null;
        _heldPointer = null;
        _reordering = false;
        _dropIndex = -1;
    }

    // The chip nearest the pointer, counting chips in the same row as much closer than ones a row away.
    private int NearestChipIndex(Windows.Foundation.Point point)
    {
        var best = -1;
        var bestDistance = double.MaxValue;
        var index = 0;
        foreach (var child in ReasonChips.Children.OfType<Button>().Where(b => b.Tag is string))
        {
            var origin = child.TransformToVisual(ReasonChips).TransformPoint(new Windows.Foundation.Point(0, 0));
            var dx = origin.X + (child.ActualWidth / 2) - point.X;
            var dy = origin.Y + (child.ActualHeight / 2) - point.Y;
            var distance = (dx * dx) + (dy * dy * 4);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = index;
            }

            index++;
        }

        return best;
    }

    private async Task DiscardBecauseAsync(string reasonId)
    {
        if (_session is { } session)
        {
            await session.DiscardAsync(reasonId);
            Refresh();
        }

        Root.Focus(FocusState.Programmatic); // the keys must keep working after a click
    }

    // A reason is a title and, only for the learning, what the title means.
    private async Task EditReasonAsync(RejectReason? existing)
    {
        var title = new TextBox { Text = existing?.Title ?? string.Empty, PlaceholderText = "Title, as it shows on the chip (e.g. Too short)", MaxLength = 40 };
        var description = new TextBox
        {
            Text = existing?.Description ?? string.Empty,
            PlaceholderText = "What it means, so the learning can use it. Never shown here.",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 90,
        };
        var content = new StackPanel { Spacing = 10, MinWidth = 380 };
        content.Children.Add(title);
        content.Children.Add(description);
        var dialog = new ContentDialog
        {
            Title = existing is null ? "Add a reject reason" : "Edit reject reason",
            Content = content,
            PrimaryButtonText = existing is null ? "Add" : "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Root.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            var text = title.Text;
            var meaning = description.Text;
            await Task.Run(() =>
            {
                if (existing is null)
                {
                    App.Host.RejectReasons.Add(text, meaning);
                }
                else
                {
                    App.Host.RejectReasons.Update(existing.Id, text, meaning);
                }
            });
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            ErrorText.Text = ex.Message;
            ErrorBox.Visibility = Visibility.Visible;
        }
    }
}
