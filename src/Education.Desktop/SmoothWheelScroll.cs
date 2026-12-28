using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Education.Desktop;

internal sealed class SmoothWheelScroll : Animatable
{
    private readonly ScrollViewer viewer;
    private double target;
    private int direction;

    private static readonly DependencyProperty OffsetProperty = DependencyProperty.Register(
        "Offset", typeof(double), typeof(SmoothWheelScroll),
        new PropertyMetadata(0d, (owner, args) =>
        {
            var scroll = (SmoothWheelScroll)owner;
            scroll.viewer.ScrollToVerticalOffset(Math.Clamp((double)args.NewValue, 0, scroll.viewer.ScrollableHeight));
        }));

    private SmoothWheelScroll(ScrollViewer viewer) => this.viewer = viewer;
    protected override Freezable CreateInstanceCore() => new SmoothWheelScroll(viewer);

    public static void Enable(DataGrid grid)
    {
        VirtualizingPanel.SetScrollUnit(grid, ScrollUnit.Pixel);
        ScrollViewer.SetCanContentScroll(grid, true);
        SmoothWheelScroll? controller = null;
        grid.Loaded += (_, _) =>
        {
            grid.ApplyTemplate();
            var viewer = FindViewer(grid);
            if (viewer != null) controller = new SmoothWheelScroll(viewer);
        };
        grid.PreviewMouseWheel += (_, args) =>
        {
            if (controller == null || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
            controller.Scroll(args);
        };
        grid.PreviewMouseDown += (_, _) => controller?.Stop();
        grid.PreviewKeyDown += (_, _) => controller?.Stop();
        grid.Unloaded += (_, _) => { controller?.Stop(); controller = null; };
    }

    private void Scroll(MouseWheelEventArgs args)
    {
        if (args.Delta == 0 || viewer.ScrollableHeight <= 0) return;
        int nextDirection = Math.Sign(args.Delta);
        double current = viewer.VerticalOffset;
        if (!HasAnimatedProperties || direction != nextDirection) target = current;
        direction = nextDirection;
        target = Math.Clamp(target - args.Delta / 120d * 60, 0, viewer.ScrollableHeight);
        args.Handled = true;
        if (!SystemParameters.ClientAreaAnimation)
        {
            double destination = target;
            Stop();
            viewer.ScrollToVerticalOffset(destination);
            return;
        }
        BeginAnimation(OffsetProperty, new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void Stop()
    {
        double current = viewer.VerticalOffset;
        BeginAnimation(OffsetProperty, null);
        SetValue(OffsetProperty, current);
        target = current;
        direction = 0;
    }

    private static ScrollViewer? FindViewer(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollViewer viewer) return viewer;
            if (FindViewer(child) is ScrollViewer nested) return nested;
        }
        return null;
    }
}
