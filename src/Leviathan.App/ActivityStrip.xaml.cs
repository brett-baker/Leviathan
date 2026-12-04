using Leviathan.ViewModels.Hub;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Leviathan.App;

/// <summary>
/// The activity strip (spec §12.6): a band of thin progress lines directly under the address bar, one per running job in the job's
/// colour, as tall as its lines with room for one even when nothing runs, so the first job does not move the window. It only draws what <see cref="ActivityStripModel"/> says; click opens the Operations
/// panel (at the job, for a single line). Lines are kept and restyled rather than rebuilt, so a busy worker does not make the UI churn.
/// </summary>
public sealed partial class ActivityStrip : UserControl
{
    private readonly List<StripLineView> _views = [];

    /// <summary>Creates an empty strip.</summary>
    public ActivityStrip() => InitializeComponent();

    /// <summary>The line height in pixels, 1 or 2 (a setting in the spec).</summary>
    public double LineHeight { get; set; } = 2;

    /// <summary>Raised when a line (or the strip) is clicked; the id is the job of a single line, or null for the merged line.</summary>
    public event EventHandler<Guid?>? JobRequested;

    /// <summary>Raised when the cancel cross of a job is clicked.</summary>
    public event EventHandler<Guid>? CancelRequested;

    /// <summary>Raised when a rule is applied to the name clashes a job waits on (job id, rule), from the bar under its card.</summary>
    public event EventHandler<(Guid JobId, Leviathan.Contracts.ConflictPolicy Rule)>? ConflictAnswered;

    /// <summary>Raised when "Details" of a job's clash bar is clicked: the window opens the conflict dialog.</summary>
    public event EventHandler<Guid>? ConflictDetailsRequested;

    /// <summary>Open the expanded form as soon as the next job shows up (set when a copy starts and the user asked to be asked at the progress bar, so its graph is there from the start).</summary>
    public bool ExpandWhenJobAppears
    {
        get => _expandUntil > Environment.TickCount64;
        set => _expandUntil = value ? Environment.TickCount64 + 10_000 : 0;
    }

    private long _expandUntil;

    /// <summary>The rule the clash bar's list starts on (the user's default).</summary>
    public Func<Leviathan.Contracts.ConflictPolicy> ConflictDefault { get; set; } = () => Leviathan.Contracts.ConflictPolicy.KeepBoth;

    /// <summary>Raised when the Operations icon is clicked.</summary>
    public event EventHandler? OperationsRequested;

    private readonly Dictionary<Guid, CardHost> _cards = [];
    private bool _expanded;
    private long _cardsDrawnAt;

    // Was 250 ms; about 30 redraws a second makes the graph edge and the percent move smoothly.
    private const long CardRedrawMs = 30;
    private TextBlock? _more;

    /// <summary>The expanded form: a card with a speed graph for each of the first jobs. It ends by itself when no job is left.</summary>
    public bool IsExpanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value)
            {
                return;
            }

            _expanded = value;
            Expanded.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            Compact.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            _cardsDrawnAt = 0;
        }
    }

    private Guid? _singleJob;

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_singleJob is { } id)
        {
            CancelRequested?.Invoke(this, id);
        }
    }

    private void OnCollapseClick(object sender, RoutedEventArgs e) => IsExpanded = false;

    private void OnExpandClick(object sender, RoutedEventArgs e) => IsExpanded = true;

    private void OnCompactTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        // A tap on one of the buttons is theirs (cancel, expand); a tap on the lines or the free space expands.
        for (var node = e.OriginalSource as DependencyObject; node is not null && !ReferenceEquals(node, Compact); node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
        {
            if (node is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase)
            {
                return;
            }
        }

        if (Lines.Children.Count > 0)
        {
            IsExpanded = true;
        }
    }

    private void OnOperationsClick(object sender, RoutedEventArgs e) => OperationsRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Draws these lines, and when expanded the cards (at most about 30 times a second).</summary>
    public void Update(IReadOnlyList<StripLine> lines, IReadOnlyList<StripCard> cards, int more)
    {
        ArgumentNullException.ThrowIfNull(cards);
        UpdateLines(lines);
        ExpandButton.IsEnabled = lines.Count > 0;

        // One job and it can be cancelled: the cross cancels it, red while it can. With several jobs it is off, and says why.
        _singleJob = lines.Count == 1 && lines[0].JobId is { } only && cards.Count == 1 && cards[0].CanCancel ? only : null;
        CancelButton.IsEnabled = _singleJob is not null;
        if (_singleJob is not null)
        {
            CancelGlyph.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0xE8, 0x4B, 0x4B));
            ToolTipService.SetToolTip(CancelButton, "Cancel this job");
        }
        else
        {
            CancelGlyph.ClearValue(Microsoft.UI.Xaml.Controls.IconElement.ForegroundProperty);
            ToolTipService.SetToolTip(CancelButton, lines.Count > 1 ? "Several jobs are running: click the ^ to cancel one" : "Nothing to cancel");
        }
        if (lines.Count == 0)
        {
            IsExpanded = false;
        }
        else if (_expandUntil > Environment.TickCount64)
        {
            _expandUntil = 0;
            IsExpanded = true;
        }

        if (!_expanded)
        {
            return;
        }

        var now = Environment.TickCount64;
        var sameJobs = cards.Count == _cards.Count && cards.All(c => _cards.ContainsKey(c.JobId));
        if (sameJobs && now - _cardsDrawnAt < CardRedrawMs)
        {
            return;
        }

        _cardsDrawnAt = now;
        foreach (var gone in _cards.Keys.Where(id => cards.All(c => c.JobId != id)).ToList())
        {
            Cards.Children.Remove(_cards[gone]);
            _cards.Remove(gone);
        }

        for (var i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            if (!_cards.TryGetValue(card.JobId, out var view))
            {
                view = new CardHost(ConflictDefault);
                view.CancelRequested += (_, id) => CancelRequested?.Invoke(this, id);
                view.ConflictAnswered += (_, answer) => ConflictAnswered?.Invoke(this, answer);
                view.ConflictDetailsRequested += (_, id) => ConflictDetailsRequested?.Invoke(this, id);
                _cards[card.JobId] = view;
                Cards.Children.Insert(Math.Min(Cards.Children.Count, i), view);
            }

            view.Show(card);
        }

        if (more > 0)
        {
            if (_more is null)
            {
                _more = new TextBlock { FontSize = 12, Opacity = 0.7, Margin = new Thickness(2, 0, 0, 2), Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] };
                _more.Tapped += (_, _) => OperationsRequested?.Invoke(this, EventArgs.Empty);
            }

            _more.Text = more == 1 ? "+1 more job" : $"+{more} more jobs";
            if (!Cards.Children.Contains(_more))
            {
                Cards.Children.Add(_more);
            }
        }
        else if (_more is not null)
        {
            Cards.Children.Remove(_more);
        }
    }

    private void UpdateLines(IReadOnlyList<StripLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        while (_views.Count > lines.Count)
        {
            var last = _views[^1];
            last.Stop();
            Lines.Children.Remove(last);
            _views.RemoveAt(_views.Count - 1);
        }

        while (_views.Count < lines.Count)
        {
            var view = new StripLineView(LineHeight);
            view.Tapped += (_, _) => JobRequested?.Invoke(this, view.JobId);
            _views.Add(view);
            Lines.Children.Add(view);
        }

        for (var i = 0; i < lines.Count; i++)
        {
            _views[i].Show(lines[i]);
        }
    }

    /// <summary>One job in the expanded strip: its card, and under it the bar that answers its name clashes while it waits for that.</summary>
    private sealed class CardHost : StackPanel
    {
        private readonly CardView _card = new();
        private readonly Border _bar = new();
        private readonly TextBlock _summary = new() { FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        private readonly ComboBox _rules = new() { MinWidth = 190, MinHeight = 0, Padding = new Thickness(8, 3, 8, 3) };
        private Guid _id;

        public CardHost(Func<Leviathan.Contracts.ConflictPolicy> defaultRule)
        {
            Spacing = 4;
            foreach (var option in Leviathan.ViewModels.Hub.ConflictRuleOption.All)
            {
                _rules.Items.Add(option.Label);
            }

            _rules.SelectedIndex = Math.Max(0, Leviathan.ViewModels.Hub.ConflictRuleOption.All.ToList().FindIndex(o => o.Policy == defaultRule()));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_rules, "What to do with the files that already exist");
            var apply = new Button { Content = "Apply", Padding = new Thickness(12, 3, 12, 3), MinHeight = 0 };
            var details = new HyperlinkButton { Content = "Details…", Padding = new Thickness(6, 2, 6, 2), MinHeight = 0 };
            ToolTipService.SetToolTip(details, "See each file and choose for single files");
            apply.Click += (_, _) =>
            {
                var index = _rules.SelectedIndex;
                if (index >= 0)
                {
                    ConflictAnswered?.Invoke(this, (_id, Leviathan.ViewModels.Hub.ConflictRuleOption.All[index].Policy));
                }
            };
            details.Click += (_, _) => ConflictDetailsRequested?.Invoke(this, _id);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new FontIcon { Glyph = "\uE7BA", FontSize = 14, Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0xE8, 0xA0, 0x20)), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(_summary);
            row.Children.Add(_rules);
            row.Children.Add(apply);
            row.Children.Add(details);
            _bar.Child = row;
            _bar.Padding = new Thickness(10, 4, 8, 4);
            _bar.CornerRadius = new CornerRadius(5);
            _bar.Background = (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"];
            _bar.Visibility = Visibility.Collapsed;
            Children.Add(_card);
            Children.Add(_bar);
            _card.CancelRequested += (_, id) => CancelRequested?.Invoke(this, id);
        }

        public event EventHandler<Guid>? CancelRequested;

        public event EventHandler<(Guid JobId, Leviathan.Contracts.ConflictPolicy Rule)>? ConflictAnswered;

        public event EventHandler<Guid>? ConflictDetailsRequested;

        public void Show(StripCard card)
        {
            _id = card.JobId;
            _card.Show(card);
            _bar.Visibility = card.ConflictCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            _summary.Text = card.ConflictCount == 1 ? "1 conflict: file already exists" : $"{card.ConflictCount:N0} conflicts: files already exist";
        }
    }

    /// <summary>
    /// One job in the expanded strip: a card whose whole background is the speed graph, filled in along the bar as the job goes, with the
    /// words laid over it: title and file at the left, items left, percent and time left at the right, and the cancel cross. The graph is
    /// drawn faint so the words stay readable on it in either theme.
    /// </summary>
    private sealed class CardView : Grid
    {
        private const double CardHeight = 58;
        private static readonly Windows.UI.Color Red = Windows.UI.Color.FromArgb(0xFF, 0xE8, 0x4B, 0x4B);
        private readonly TextBlock _title = new() { FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _current = new() { FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] };
        private readonly TextBlock _stats = new() { FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.Bold, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        private readonly Button _cancel = new()
        {
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(12),
            Background = (Brush)Application.Current.Resources["ControlFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            BorderThickness = new Thickness(1),
            Content = new FontIcon { Glyph = "\uE711", FontSize = 11 },
        };
        private readonly Grid _graph = new() { IsHitTestVisible = false };
        private readonly Border _track = new();
        private readonly Polygon _area = new();
        private readonly Polyline _line = new() { StrokeThickness = 1, StrokeLineJoin = PenLineJoin.Round };
        private readonly Rectangle _now = new() { Height = 1, VerticalAlignment = VerticalAlignment.Top, Opacity = 0.35, Fill = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"] };
        private readonly TextBlock _speed = new() { FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Opacity = 0.85, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 8, 4) };
        private StripCard? _card;
        private Guid _id;

        public CardView()
        {
            Height = CardHeight;
            CornerRadius = new CornerRadius(5);
            _graph.Children.Add(_track);
            _graph.Children.Add(_area);
            _graph.Children.Add(_line);
            _graph.Children.Add(_now);
            _graph.Children.Add(_speed);
            Children.Add(_graph);

            // Over the graph: title and file at the left, the numbers and the cancel cross at the right. The speed is in the graph.
            var words = new Grid { Margin = new Thickness(10, 6, 8, 6), ColumnSpacing = 10 };
            words.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            words.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            words.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Top };
            left.Children.Add(_title);
            left.Children.Add(_current);
            SetColumn(_stats, 1);
            SetColumn(_cancel, 2);
            words.Children.Add(left);
            words.Children.Add(_stats);
            words.Children.Add(_cancel);
            Children.Add(words);

            ToolTipService.SetToolTip(_cancel, "Cancel");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_cancel, "Cancel this job");
            _cancel.Click += (_, _) => CancelRequested?.Invoke(this, _id);
            // Neutral so it never clashes with a green or blue graph; it turns red only when the pointer is on it.
            _cancel.PointerEntered += (_, _) => Highlight(true);
            _cancel.PointerExited += (_, _) => Highlight(false);
            _graph.SizeChanged += (_, _) => Draw();
        }

        public event EventHandler<Guid>? CancelRequested;

        private void Highlight(bool on)
        {
            _cancel.Background = on ? new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0xC4, 0x2B, 0x1C)) : (Brush)Application.Current.Resources["ControlFillColorDefaultBrush"];
            _cancel.BorderBrush = on ? new SolidColorBrush(Red) : (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
            ((FontIcon)_cancel.Content).Foreground = on ? new SolidColorBrush(Microsoft.UI.Colors.White) : (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
        }

        public void Show(StripCard card)
        {
            _card = card;
            _id = card.JobId;
            var argb = JobPalette.Argb(card.ColorIndex);
            var color = Windows.UI.Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
            _title.Text = card.Title;
            _current.Text = card.Current;
            _current.Visibility = card.Current.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            _stats.Text = card.Stats;
            _speed.Text = card.Speed.Length == 0 ? string.Empty : "Speed: " + card.Speed;
            _cancel.Visibility = card.CanCancel ? Visibility.Visible : Visibility.Collapsed;
            _track.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x0C, color.R, color.G, color.B));
            _area.Fill = new SolidColorBrush(Windows.UI.Color.FromArgb(0x26, color.R, color.G, color.B));
            _line.Stroke = new SolidColorBrush(Windows.UI.Color.FromArgb(0x70, color.R, color.G, color.B));
            _graph.Opacity = card.Style == StripLineStyle.Dashed ? 0.5 : 1;
            Draw();
        }

        // The graph runs along the bar: a sample sits as far right as the job had got when it was taken, so the filled part ends where
        // the progress is. A job that does not know its size yet (nothing to measure against) spreads its samples over the width instead.
        // The graph is the card's full height.
        private void Draw()
        {
            var width = _graph.ActualWidth;
            var height = _graph.ActualHeight;
            if (_card is not { } card || width <= 0 || height <= 0)
            {
                return;
            }

            var trace = card.Trace;
            var spread = trace.Count > 1 && trace[^1].X < 0.01;
            double X(int i) => spread ? width * i / (trace.Count - 1) : width * trace[i].X;
            double Y(double speed) => height - ((height - 3) * Math.Clamp(speed / card.Ceiling, 0, 1));

            var line = new PointCollection();
            var area = new PointCollection();
            if (trace.Count > 0)
            {
                area.Add(new Point(0, height));
                area.Add(new Point(0, Y(trace[0].Speed)));
                for (var i = 0; i < trace.Count; i++)
                {
                    var point = new Point(X(i), Y(trace[i].Speed));
                    line.Add(point);
                    area.Add(point);
                }

                area.Add(new Point(X(trace.Count - 1), height));
            }

            _line.Points = line;
            _area.Points = area;
            var nowY = card.Speed.Length == 0 ? height : Y(trace.Count > 0 ? trace[^1].Speed : 0);
            _now.Margin = new Thickness(0, nowY, 0, 0);
            _now.Visibility = card.Speed.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>One line: a faint track, the filled part, and (when needed) the red tip.</summary>
    private sealed class StripLineView : Grid
    {
        private const double ShimmerWidth = 80;
        private readonly Border _track = new() { Opacity = 0.18 };
        private readonly Border _fill = new() { HorizontalAlignment = HorizontalAlignment.Left };
        private readonly Border _tip = new() { HorizontalAlignment = HorizontalAlignment.Left, Width = 12, Visibility = Visibility.Collapsed };
        private readonly Border _shimmer = new() { HorizontalAlignment = HorizontalAlignment.Left, Width = ShimmerWidth, Visibility = Visibility.Collapsed, RenderTransform = new TranslateTransform() };
        private readonly Line _dashes = new() { StrokeDashArray = [3, 2], Visibility = Visibility.Collapsed };
        private StripLine? _line;
        private Storyboard? _animation;
        private StripLineStyle? _animatedStyle;

        public StripLineView(double height)
        {
            Height = height;
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            _dashes.Y1 = height / 2;
            _dashes.Y2 = height / 2;
            _dashes.StrokeThickness = height;
            Children.Add(_track);
            Children.Add(_fill);
            Children.Add(_shimmer);
            Children.Add(_dashes);
            Children.Add(_tip);
            SizeChanged += (_, _) =>
            {
                Clip = new RectangleGeometry { Rect = new Rect(0, 0, ActualWidth, ActualHeight) };
                Layout();
                if (_animatedStyle == StripLineStyle.Shimmer)
                {
                    StartAnimation(StripLineStyle.Shimmer, force: true);
                }
            };
        }

        public Guid? JobId => _line?.JobId;

        public void Show(StripLine line)
        {
            _line = line;
            var color = ColorOf(JobPalette.Argb(line.ColorIndex));
            var brush = new SolidColorBrush(color);
            _track.Background = brush;
            _fill.Background = brush;
            _shimmer.Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 0),
                GradientStops =
                {
                    new GradientStop { Color = Windows.UI.Color.FromArgb(0, color.R, color.G, color.B), Offset = 0 },
                    new GradientStop { Color = color, Offset = 0.5 },
                    new GradientStop { Color = Windows.UI.Color.FromArgb(0, color.R, color.G, color.B), Offset = 1 },
                },
            };
            _dashes.Stroke = brush;
            _tip.Background = new SolidColorBrush(ColorOf(JobPalette.Failure));
            _tip.Visibility = line.RedTip ? Visibility.Visible : Visibility.Collapsed;
            _shimmer.Visibility = line.Style == StripLineStyle.Shimmer ? Visibility.Visible : Visibility.Collapsed;
            _dashes.Visibility = line.Style == StripLineStyle.Dashed ? Visibility.Visible : Visibility.Collapsed;
            _fill.Visibility = line.Style is StripLineStyle.Solid or StripLineStyle.Pulse ? Visibility.Visible : Visibility.Collapsed;
            ToolTipService.SetToolTip(this, line.MergedCount > 0 ? $"+{line.MergedCount}{Environment.NewLine}{line.Tooltip}" : line.Tooltip);
            Layout();
            StartAnimation(line.Style, force: false);
        }

        public void Stop()
        {
            _animation?.Stop();
            _animation = null;
            _animatedStyle = null;
        }

        private void Layout()
        {
            if (_line is not { } line || ActualWidth <= 0)
            {
                return;
            }

            var width = ActualWidth * line.Fraction;
            _fill.Width = width;
            _dashes.X1 = 0;
            _dashes.X2 = width;
            _tip.Margin = new Thickness(Math.Max(0, width - _tip.Width), 0, 0, 0);
        }

        // Starts the animation a style needs, unless it is already running (so a progress update does not restart the shimmer).
        private void StartAnimation(StripLineStyle style, bool force)
        {
            if (!force && _animatedStyle == style)
            {
                return;
            }

            Stop();
            _animatedStyle = style;
            Storyboard? storyboard = null;
            if (style == StripLineStyle.Pulse)
            {
                storyboard = new Storyboard();
                var pulse = new DoubleAnimation { From = 1, To = 0.3, Duration = TimeSpan.FromMilliseconds(900), AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
                Storyboard.SetTarget(pulse, _fill);
                Storyboard.SetTargetProperty(pulse, "Opacity");
                storyboard.Children.Add(pulse);
            }
            else if (style == StripLineStyle.Shimmer && ActualWidth > 0)
            {
                storyboard = new Storyboard();
                var slide = new DoubleAnimation { From = -ShimmerWidth, To = ActualWidth, Duration = TimeSpan.FromMilliseconds(1400), RepeatBehavior = RepeatBehavior.Forever };
                Storyboard.SetTarget(slide, _shimmer.RenderTransform);
                Storyboard.SetTargetProperty(slide, "X");
                storyboard.Children.Add(slide);
            }

            if (storyboard is not null)
            {
                _animation = storyboard;
                storyboard.Begin();
            }
            else
            {
                _fill.Opacity = 1;
            }
        }

        private static Windows.UI.Color ColorOf(uint argb) =>
            Windows.UI.Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    }
}
