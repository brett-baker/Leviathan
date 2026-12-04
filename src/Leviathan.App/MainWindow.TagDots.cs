using Leviathan.ViewModels.Tags;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace Leviathan.App;

/// <summary>
/// The colour tags as dots in the action row (spec §11.1): click one to tag the selection with it, or to take it off when every selected
/// file has it, exactly as the keys 1 to 9 do. The dots follow the user's tag list (name, colour, order) and are enabled with a selection.
/// </summary>
public sealed partial class MainWindow
{
    private void InitializeTagDots()
    {
        BuildTagDots();
        App.Host.Settings.Changed += (_, _) => OnUi(BuildTagDots);
    }

    private void BuildTagDots()
    {
        TagDots.Children.Clear();
        TagsMenu.Items.Clear();
        var tags = App.Host.Settings.Current.Tags.Catalog().Tags;
        for (var i = 0; i < Math.Min(tags.Count, TagCatalog.KeyedTags); i++)
        {
            var number = i + 1;
            var tag = tags[i];
            var button = new Button
            {
                Padding = new Thickness(5),
                MinWidth = 0,
                MinHeight = 0,
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Content = new Ellipse { Width = 14, Height = 14, Fill = SidebarFormat.IconBrush(tag.Colour) },
            };
            ToolTipService.SetToolTip(button, $"{tag.Name} ({number}): tag or untag the selection");
            AutomationProperties.SetName(button, "Tag " + tag.Name);
            button.IsEnabled = _bound?.Selection.Count > 0;
            button.Click += (_, _) => OnTagKey(this, number);
            TagDots.Children.Add(button);

            var item = new MenuFlyoutItem
            {
                Text = $"{tag.Name} ({number})",
                Icon = new FontIcon { Glyph = "●", FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe UI"), FontSize = 16, Foreground = SidebarFormat.IconBrush(tag.Colour) },
            };
            item.Click += (_, _) => OnTagKey(this, number);
            TagsMenu.Items.Add(item);
        }

        TagsMenuButton.IsEnabled = _bound?.Selection.Count > 0;
        ScheduleCommandRowLayout();
    }

    private bool _commandRowPending;
    private bool _placingTags;

    private void OnCommandRowSizeChanged(object sender, SizeChangedEventArgs e) => ScheduleCommandRowLayout();

    // Run after the layout pass, and only once for a burst of changes.
    private void ScheduleCommandRowLayout()
    {
        if (_commandRowPending || _closed)
        {
            return;
        }

        _commandRowPending = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _commandRowPending = false;
            PlaceTags();
        });
    }

    /// <summary>
    /// The tags give way first (spec §6): when the action buttons and the dots no longer fit, the dots fold into one Tags button, and only
    /// when the buttons do not fit even then do they go to the "…" menu. The bar is measured at its full width to know what it needs.
    /// </summary>
    private void PlaceTags()
    {
        if (_placingTags || _closed || CommandRow.ActualWidth <= 0)
        {
            return;
        }

        _placingTags = true;
        try
        {
            var infinite = new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity);
            Bar.Measure(infinite);
            TagDots.Visibility = Visibility.Visible;
            TagDots.Measure(infinite);
            var dots = TagDots.DesiredSize.Width;
            var available = CommandRow.ActualWidth - CommandRow.Padding.Left - CommandRow.Padding.Right - CommandRight.ActualWidth - (CommandRow.ColumnSpacing * 2);
            var hasTags = TagDots.Children.Count > 0;
            var fits = Bar.DesiredSize.Width + dots <= available;
            TagDots.Visibility = hasTags && fits ? Visibility.Visible : Visibility.Collapsed;
            TagsMenuButton.Visibility = hasTags && !fits ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _placingTags = false;
        }
    }
}
