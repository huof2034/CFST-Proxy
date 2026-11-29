using Avalonia;

namespace v2rayN.Desktop.Views.Cfst;

/// <summary>Displays pairs of cards side by side when both fit, or in one column otherwise.</summary>
public sealed class AdaptiveColumnsPanel : Panel
{
    public static readonly StyledProperty<double> MinimumColumnWidthProperty =
        AvaloniaProperty.Register<AdaptiveColumnsPanel, double>(nameof(MinimumColumnWidth), 270);

    public static readonly StyledProperty<double> GapProperty =
        AvaloniaProperty.Register<AdaptiveColumnsPanel, double>(nameof(Gap), 12);

    static AdaptiveColumnsPanel()
    {
        AffectsMeasure<AdaptiveColumnsPanel>(MinimumColumnWidthProperty, GapProperty);
    }

    public double MinimumColumnWidth
    {
        get => GetValue(MinimumColumnWidthProperty);
        set => SetValue(MinimumColumnWidthProperty, value);
    }

    public double Gap
    {
        get => GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = Children.Where(child => child.IsVisible).ToArray();
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : MinimumColumnWidth * 2 + Gap;
        var columns = GetColumns(width, children.Length);
        var cellWidth = GetCellWidth(width, columns);
        var height = 0d;

        for (var row = 0; row < children.Length; row += columns)
        {
            if (row > 0)
                height += Gap;

            var rowHeight = 0d;
            for (var index = row; index < Math.Min(row + columns, children.Length); index++)
            {
                children[index].Measure(new Size(cellWidth, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, children[index].DesiredSize.Height);
            }
            height += rowHeight;
        }

        return children.Length == 0 ? default : new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = Children.Where(child => child.IsVisible).ToArray();
        var columns = GetColumns(finalSize.Width, children.Length);
        var cellWidth = GetCellWidth(finalSize.Width, columns);
        var top = 0d;

        for (var row = 0; row < children.Length; row += columns)
        {
            var count = Math.Min(columns, children.Length - row);
            var height = 0d;
            for (var index = 0; index < count; index++)
            {
                var child = children[row + index];
                child.Measure(new Size(cellWidth, double.PositiveInfinity));
                height = Math.Max(height, child.DesiredSize.Height);
            }
            for (var index = 0; index < count; index++)
            {
                children[row + index].Arrange(new Rect(index * (cellWidth + Gap), top, cellWidth, height));
            }
            top += height + Gap;
        }

        return finalSize;
    }

    private int GetColumns(double width, int count) => count >= 2 && width >= MinimumColumnWidth * 2 + Gap ? 2 : 1;

    private double GetCellWidth(double width, int columns) => Math.Max(0, (width - (columns - 1) * Gap) / columns);
}
