using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Education.Desktop;

internal static class WindowPlacement
{
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window,out NativeRect rect);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,uint flags);

    internal static Rect Fit(Rect work,Rect owner,Size desired)
    {
        double gap=Math.Min(20,Math.Min(work.Width,work.Height)/20);
        var safe=new Rect(work.Left+gap,work.Top+gap,Math.Max(1,work.Width-gap*2),Math.Max(1,work.Height-gap*2));
        double width=Math.Clamp(desired.Width,1,safe.Width),height=Math.Clamp(desired.Height,1,safe.Height);
        var visible=Rect.Intersect(owner,work);if(visible.IsEmpty||visible.Width<1||visible.Height<1)visible=work;
        return new Rect(Math.Clamp(visible.Left+(visible.Width-width)/2,safe.Left,safe.Right-width),Math.Clamp(visible.Top+(visible.Height-height)/2,safe.Top,safe.Bottom-height),width,height);
    }
    internal static Rect Bounds(Window window)
    {
        if(!GetWindowRect(new WindowInteropHelper(window).Handle,out var r))throw new InvalidOperationException("Window bounds unavailable");
        return new Rect(r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top);
    }
    internal static Rect WorkArea(Window owner)
    {
        var area=System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(owner).Handle).WorkingArea;
        return new Rect(area.X,area.Y,area.Width,area.Height);
    }
    internal static void MoveForSmoke(Window window,Rect bounds)=>SetWindowPos(new WindowInteropHelper(window).Handle,0,(int)bounds.X,(int)bounds.Y,(int)bounds.Width,(int)bounds.Height,0x0014);
    internal static void Attach(Window window,Window owner,double desiredWidth,double desiredHeight)
    {
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        void Place()
        {
            var ownerHandle=new WindowInteropHelper(owner).Handle;double scale=Math.Max(96,GetDpiForWindow(ownerHandle))/96d;
            Rect fit=Fit(WorkArea(owner),Bounds(owner),new Size(desiredWidth*scale,desiredHeight*scale));
            window.MinWidth=Math.Min(380,fit.Width/scale);window.MinHeight=Math.Min(230,fit.Height/scale);
            window.Width=fit.Width/scale;window.Height=fit.Height/scale;
            SetWindowPos(new WindowInteropHelper(window).Handle,0,(int)Math.Round(fit.X),(int)Math.Round(fit.Y),(int)Math.Round(fit.Width),(int)Math.Round(fit.Height),0x0014);
        }
        // Use the native visible owner rectangle, never WPF Left/Top restore coordinates.
        window.SourceInitialized+=(_,_)=>Place();window.Loaded+=(_,_)=>Place();
    }
}
