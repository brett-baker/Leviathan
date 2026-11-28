using Leviathan.ViewModels.Triage;
using Leviathan.ViewModels.Triage.Learning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Leviathan.App;

/// <summary>
/// The "Learning" bar at the right of the chip bar (triage learning plan, slice 4): how far the examples are from being enough to
/// suggest Keep or Discard. It changes when the collector finishes a file, never per key, and the counting runs off the UI thread.
/// </summary>
internal sealed partial class TriageWindow
{
    private bool _learningHooked;
    private int _progressBusy;
    private volatile bool _progressAgain;

    private void StartLearningProgress()
    {
        if (!_learning || _learningHooked)
        {
            return;
        }

        _learningHooked = true;
        LearningBox.Visibility = Visibility.Visible;
        App.Host.FeatureCollector.Changed += OnCollectorChanged;
        RequestProgress();
    }

    private void UnhookLearning()
    {
        if (_learningHooked)
        {
            _learningHooked = false;
            _hintCancel?.Cancel();
            App.Host.FeatureCollector.Changed -= OnCollectorChanged;
        }
    }

    // Raised on a pool thread each time a file's facts are done.
    private void OnCollectorChanged(object? sender, EventArgs e) => RequestProgress();

    // One count at a time; a request that arrives during a count asks for one more, so a burst of files is a few counts, not one each.
    private void RequestProgress()
    {
        if (Interlocked.Exchange(ref _progressBusy, 1) == 1)
        {
            _progressAgain = true;
            return;
        }

        _ = RefreshProgressAsync();
    }

    private async Task RefreshProgressAsync()
    {
        try
        {
            do
            {
                _progressAgain = false;
                try
                {
                    var progress = await App.Host.Learning.ProgressAsync(_closing.Token);
                    DispatcherQueue.TryEnqueue(() => ShowProgress(progress));
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException)
                {
                    return;
                }

                await Task.Delay(500);
            }
            while (_progressAgain && !_closing.IsCancellationRequested);
        }
        finally
        {
            Interlocked.Exchange(ref _progressBusy, 0);
        }
    }

    private string _hintFor = string.Empty;
    private CancellationTokenSource? _hintCancel;

    // The suggestion for the file on screen: worked out off the UI thread, dropped if the user has moved on, and never an error on screen.
    private void ShowHintFor(TriageItem item)
    {
        var path = item.Original.Location.Value;
        if (path == _hintFor)
        {
            return;
        }

        _hintFor = path;
        _hintCancel?.Cancel();
        HintText.Visibility = Visibility.Collapsed;
        if (!_learning || !App.Host.Settings.Current.Learning.ShowHint)
        {
            return;
        }

        var cancel = _hintCancel = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        var size = item.Original.Size;
        var ticks = item.Original.Modified.UtcTicks;
        _ = Task.Run(async () =>
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var hint = await App.Host.Advisor.HintAsync(path, size, ticks, timeout.Token);
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (hint is null || _hintFor != path)
                    {
                        return;
                    }

                    HintText.Text = hint.Label;
                    HintText.Foreground = HintBrush(hint);
                    Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(HintText, hint.Detail);
                    HintText.Visibility = Visibility.Visible;
                });
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException or UnauthorizedAccessException)
            {
                // No hint this time: the triage goes on.
            }
        });
    }

    // Green for keep, red for discard; grey when it is a coin toss, richer the surer it is (50% to 100%).
    private static SolidColorBrush HintBrush(TriageHint hint)
    {
        var sure = Math.Clamp((hint.Confidence - 0.5) / 0.5, 0, 1);
        var (r, g, b) = hint.Keep ? ((byte)0x2E, (byte)0xE0, (byte)0x6A) : ((byte)0xFF, (byte)0x3B, (byte)0x3B);
        byte Mix(byte from, byte to) => (byte)Math.Round(from + ((to - from) * sure));
        return new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xFF, Mix(0x9A, r), Mix(0x9A, g), Mix(0x9A, b)));
    }

    private void ShowProgress(LearningProgress progress)
    {
        LearningBar.Value = progress.Fraction;
        LearningText.Text = progress.Label;
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(LearningBox, progress.Detail);
    }
}
