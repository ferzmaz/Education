using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)] private struct SmokeRect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll",EntryPoint="SendMessageW")] private static extern nint SmokeSend(nint window,int message,nint w,nint l);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window,out SmokeRect rect);
    // Asks the window the same questions Windows asks it: what is under this point, and what happens after a press.
    private void TitleBarSmoke(Action<string,FrameworkElement?> snapshot)
    {
        void Check(bool condition,string message){if(!condition)throw new InvalidOperationException("Title bar: "+message);}
        void Idle(){UpdateLayout();Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);UpdateLayout();}
        nint handle=new WindowInteropHelper(this).Handle;
        nint Pack(Point p)=>(nint)(((int)p.Y&0xFFFF)<<16|(int)p.X&0xFFFF);
        Point At(FrameworkElement e,double x,double y)=>e.PointToScreen(new Point(e.ActualWidth*x,e.ActualHeight*y));
        int Hit(Point p)=>(int)SmokeSend(handle,0x0084,0,Pack(p));
        void Invoke(Button b){((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)!).Invoke();Idle();}
        Button Part(string name)=>titleBar.Part(name)??throw new InvalidOperationException("Title bar: no "+name);
        var original=WindowPlacement.Bounds(this);var state=WindowState;WindowState=WindowState.Normal;EnterWorkspace(E.CurrentWorkspaceId);
        foreach(var preset in Theme.Presets)
        {
            E.UpdateSettings(s=>{s.Theme=preset.Mode;s.Look=preset.Look;});Theme.Apply(preset.Mode);
            foreach(bool lobby in new[]{false,true})
            {
                if(lobby)ShowSpaces();else ShowHome();Idle();var strip=(Border)Template.FindName("TitleStrip",this);
                Check(((SolidColorBrush)strip.Background).Color==((SolidColorBrush)Theme.Surface).Color&&((SolidColorBrush)layout.Children.OfType<Border>().First().Background).Color==((SolidColorBrush)Theme.Surface).Color,"the strip and the header differ in "+preset.En);
                Check(((SolidColorBrush)Part("TitleClose").Foreground).Color==((SolidColorBrush)Theme.Text).Color,"the signs do not follow the look");
            }
            snapshot("title-"+preset.En.ToLowerInvariant(),null);
        }
        foreach(var monitor in System.Windows.Forms.Screen.AllScreens)
        {
            var a=monitor.WorkingArea;WindowState=WindowState.Normal;WindowPlacement.MoveForSmoke(this,new Rect(a.X+40,a.Y+40,Math.Min(1100,a.Width-80),Math.Min(780,a.Height-80)));Idle();
            var close=Part("TitleClose");var maximize=Part("TitleMaximize");var bar=(FrameworkElement)Template.FindName("TitleStrip",this);
            Check(Hit(At(bar,.3,.5))==2,"the strip does not move the window");Check(Hit(At(maximize,.5,.5))==9&&Equals(maximize.Tag,"hover"),"no layouts of Windows over the button");
            Check(Hit(At(close,.5,.5))==1&&maximize.Tag==null,"the close button cannot be pressed");Check(Hit(At(Part("TitleMinimize"),.5,.5))==1,"the minimize button cannot be pressed");
            Check(Hit(At(close,.98,.05))==14&&Hit(At(close,.5,.05))==12&&Hit(At(bar,.3,.05))==12,"the window cannot be resized at the top");Check(Hit(PointToScreen(new Point(ActualWidth/2,ActualHeight/2)))==1,"the content became a frame");
            var normal=WindowPlacement.Bounds(this);var middle=At(maximize,.5,.5);Hit(middle);SmokeSend(handle,0x00A1,9,Pack(middle));SmokeSend(handle,0x00A2,9,Pack(middle));Idle();
            Check(WindowState==WindowState.Maximized,"the button did not maximize");GetClientRect(handle,out var client);
            var work=WindowPlacement.WorkArea(this);var from=PointToScreen(new Point());Check(Math.Abs(from.X-work.X)<=1&&Math.Abs(from.Y-work.Y)<=1&&Math.Abs(client.Right-work.Width)<=1&&Math.Abs(client.Bottom-work.Height)<=1,$"maximized content {from} {client.Right}x{client.Bottom} does not fit {work}");
            var root=(FrameworkElement)VisualTreeHelper.GetChild(this,0);var end=root.PointToScreen(new Point(root.ActualWidth,root.ActualHeight));Check(Math.Abs(end.X-work.Right)<=2&&Math.Abs(end.Y-work.Bottom)<=2,$"maximized layout ends at {end}, the screen at {work}");
            Check(Hit(new Point(work.Right-1,work.Y+1))==1,"the corner of the screen does not close");snapshot("title-maximized-"+Array.IndexOf(System.Windows.Forms.Screen.AllScreens,monitor),null);
            // A press that leaves the button does nothing.
            middle=At(maximize,.5,.5);Hit(middle);SmokeSend(handle,0x00A1,9,Pack(middle));Hit(At(bar,.3,.5));SmokeSend(handle,0x00A2,9,Pack(middle));Idle();Check(WindowState==WindowState.Maximized,"a cancelled press worked");
            Invoke(maximize);Check(WindowState==WindowState.Normal&&WindowPlacement.Bounds(this)==normal,"the button did not restore the size");
        }
        Invoke(Part("TitleMinimize"));Check(WindowState==WindowState.Minimized,"the button did not minimize");WindowState=WindowState.Normal;Idle();
        E.UpdateSettings(s=>s.TrayExplained=true);Invoke(Part("TitleClose"));Check(!IsVisible&&!app.Exiting,"the button must leave the program in the tray");Show();Idle();Check(IsVisible,"the window did not come back");
        WindowPlacement.MoveForSmoke(this,original);WindowState=state;Activate();
        E.UpdateSettings(s=>{s.Theme="dark";s.Language="ru";s.Look=null;});Theme.Apply("dark");ShowHome();Idle();
    }
}
