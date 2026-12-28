using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    private void SmoothScrollSmoke(Action<string,FrameworkElement?> snapshot)
    {
        static IEnumerable<DependencyObject> Walk(DependencyObject parent)
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            {
                var child=VisualTreeHelper.GetChild(parent,i);
                yield return child;
                foreach(var descendant in Walk(child))yield return descendant;
            }
        }
        static void Wait(int milliseconds)
        {
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(milliseconds)};
            timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
        var folder=E.WorkspaceFolders.First(f=>!f.Deleted);
        ShowFolder(folder.Id);
        UpdateLayout();
        var grid=Walk(page).OfType<DataGrid>().Single();
        grid.ItemsSource=Enumerable.Range(0,2000).Select(i=>new CardRow(new Card
        {
            FolderId=folder.Id,
            Text=CardFormat.Parse($"expression number {i} — перевод выражения номер {i}")
        })).ToList();
        UpdateLayout();
        Wait(50);
        var viewer=Walk(grid).OfType<ScrollViewer>().First();
        viewer.ScrollToTop();UpdateLayout();
        if(VirtualizingPanel.GetScrollUnit(grid)!=ScrollUnit.Pixel)throw new InvalidOperationException("Card list must scroll in pixels");
        grid.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=Mouse.PreviewMouseWheelEvent});
        Wait(70);
        double intermediate=viewer.VerticalOffset;
        Wait(220);
        if(Math.Abs(viewer.VerticalOffset-60)>2)throw new InvalidOperationException($"One wheel notch must move 60 pixels, got {viewer.VerticalOffset}");
        if(SystemParameters.ClientAreaAnimation&&(intermediate<=0||intermediate>=60))throw new InvalidOperationException("Wheel scroll did not animate through an intermediate offset");
        snapshot("smooth-scroll-partial-row",null);
        grid.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,120){RoutedEvent=Mouse.PreviewMouseWheelEvent});
        Wait(220);
        if(viewer.VerticalOffset>2)throw new InvalidOperationException("Reverse wheel should return to top");
        if(Walk(grid).OfType<DataGridRow>().Count()>100)throw new InvalidOperationException("Pixel scrolling disabled virtualization");
        ShowFolder(folder.Id);
    }
}
