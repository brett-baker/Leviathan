using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Leviathan.App;

/// <summary>
/// Lays children out left to right and starts a new row when the next one does not fit, so a row of buttons never needs a scroll bar
/// (the reject-reason chips in the triage window). Rows are as tall as their tallest child.
/// </summary>
internal sealed partial class WrapRowsPanel : Panel
{
    /// <summary>The gap between children, across and down.</summary>
    public double Spacing { get; set; } = 6;

    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size availableSize)
    {
        double x = 0, rowHeight = 0, width = 0, height = 0;
        foreach (var child in Children)
        {
            child.Measure(new Windows.Foundation.Size(availableSize.Width, availableSize.Height));
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > availableSize.Width)
            {
                height += rowHeight + Spacing;
                x = 0;
                rowHeight = 0;
            }

            x += size.Width + Spacing;
            rowHeight = Math.Max(rowHeight, size.Height);
            width = Math.Max(width, Math.Min(x - Spacing, availableSize.Width));
        }

        return new Windows.Foundation.Size(width, height + rowHeight);
    }

    protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size finalSize)
    {
        double x = 0, y = 0, rowHeight = 0;
        foreach (var child in Children)
        {
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > finalSize.Width)
            {
                y += rowHeight + Spacing;
                x = 0;
                rowHeight = 0;
            }

            child.Arrange(new Windows.Foundation.Rect(x, y, size.Width, size.Height));
            x += size.Width + Spacing;
            rowHeight = Math.Max(rowHeight, size.Height);
        }

        return finalSize;
    }
}
