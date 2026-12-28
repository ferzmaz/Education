using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace Education.Desktop;

// The top strip of the main window in the colours of the program, with its own three buttons.
// Everything else stays as Windows does it: moving, resizing, double click, the menu, snapping and the shadow.
internal sealed class TitleBar
{
    public const double Height=34;
    private const int HitClient=1,HitCaption=2,HitMaximize=9,HitRight=11,HitTop=12,HitTopRight=14;
    private readonly Window window;
    private nint handle;
    private bool pressed;

    [StructLayout(LayoutKind.Sequential)] private struct Area { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Area Monitor,Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct BarData { public int Size; public nint Window; public uint Message,Edge; public Area Bounds; public nint Param; }
    [StructLayout(LayoutKind.Sequential)] private struct Track { public int Size; public uint Flags; public nint Window; public uint Hover; }
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern nint MonitorFromRect(ref Area area,uint flags);
    [DllImport("user32.dll",EntryPoint="GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref Track track);
    [DllImport("shell32.dll")] private static extern nint SHAppBarMessage(uint message,ref BarData data);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window,int attribute,ref int value,int size);

    public TitleBar(Window window)
    {
        this.window=window;window.Template=Template();
        // One line of the system frame keeps the shadow and the rounded corners of Windows 11.
        WindowChrome.SetWindowChrome(window,new WindowChrome{CaptionHeight=Height,GlassFrameThickness=new Thickness(0,0,0,1),ResizeBorderThickness=new Thickness(6),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false});
        void Add(RoutedCommand command,Action action)=>window.CommandBindings.Add(new CommandBinding(command,(_,_)=>action()));
        Add(SystemCommands.MinimizeWindowCommand,()=>SystemCommands.MinimizeWindow(window));Add(SystemCommands.MaximizeWindowCommand,Toggle);Add(SystemCommands.CloseWindowCommand,window.Close);
        // Registered after the frame of WPF, so this one is asked first.
        window.SourceInitialized+=(_,_)=>{handle=new WindowInteropHelper(window).Handle;HwndSource.FromHwnd(handle)!.AddHook(Hook);Dress();};
    }
    public Button? Part(string name)=>window.Template?.FindName(name,window) as Button;
    // The thin line around the window follows the look too. Windows 10 does not know it and ignores the call.
    public void Dress()
    {
        if(handle==0)return;var c=((SolidColorBrush)Theme.Line).Color;int line=c.R|c.G<<8|c.B<<16,dark=Theme.Dark?1:0;
        _=DwmSetWindowAttribute(handle,34,ref line,4);_=DwmSetWindowAttribute(handle,20,ref dark,4);
    }
    private void Toggle(){if(window.WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(window);else SystemCommands.MaximizeWindow(window);}

    private nint Hook(nint hwnd,int message,nint w,nint l,ref bool handled)
    {
        switch(message)
        {
            case 0x0083 when w!=0&&IsZoomed(hwnd): // WM_NCCALCSIZE: a maximized window is larger than the screen, its content must not be.
                Marshal.StructureToPtr(Visible(Marshal.PtrToStructure<Area>(l)),l,false);handled=true;return 0;
            case 0x0084: // WM_NCHITTEST
                int hit=Hit(new Point((short)(l&0xFFFF),(short)(l>>16&0xFFFF)));Hover(hit==HitMaximize);
                if(hit!=0){handled=true;return hit;}
                break;
            case 0x02A2:Hover(false);break; // WM_NCMOUSELEAVE
            // Windows 11 shows its window layouts over this button, so the button belongs to the frame and its press arrives here.
            case 0x00A1 or 0x00A3 when w==HitMaximize:pressed=true;handled=true;break;
            case 0x00A2 when w==HitMaximize:handled=true;if(pressed){pressed=false;Toggle();}break;
        }
        return 0;
    }
    private void Hover(bool on)
    {
        if(!on)pressed=false;if(Part("TitleMaximize") is not { } button||Equals(button.Tag,"hover")==on)return;
        button.Tag=on?"hover":null;if(!on)return;
        var track=new Track{Size=Marshal.SizeOf<Track>(),Flags=0x12,Window=handle};TrackMouseEvent(ref track); // Tell when the mouse leaves the frame.
    }
    // Zero: nothing special here, WPF decides.
    private int Hit(Point screen)
    {
        foreach(string name in new[]{"TitleMinimize","TitleMaximize","TitleClose"})
        {
            if(Part(name) is not { IsVisible:true } button||PresentationSource.FromVisual(button)==null)continue;
            var from=button.PointToScreen(new Point());var to=button.PointToScreen(new Point(button.ActualWidth,button.ActualHeight));
            if(screen.X<from.X||screen.X>=to.X||screen.Y<from.Y||screen.Y>=to.Y)continue;
            if(window.WindowState==WindowState.Normal)
            {
                double edge=5*VisualTreeHelper.GetDpi(window).DpiScaleX;bool top=screen.Y<from.Y+edge,right=name=="TitleClose"&&screen.X>=to.X-edge;
                if(top||right)return top&&right?HitTopRight:top?HitTop:HitRight;
            }
            return name=="TitleMaximize"?HitMaximize:HitClient;
        }
        return 0;
    }
    private static Area Visible(Area proposed)
    {
        var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};if(!GetMonitorInfo(MonitorFromRect(ref proposed,2),ref info))return proposed;
        var area=info.Work;
        // A taskbar that hides itself needs one free line, or the mouse cannot bring it back.
        for(uint edge=0;edge<4;edge++)
        {
            var bar=new BarData{Size=Marshal.SizeOf<BarData>(),Edge=edge,Bounds=info.Monitor};if(SHAppBarMessage(11,ref bar)==0)continue;
            if(edge==0&&area.Left==info.Monitor.Left)area.Left++;else if(edge==1&&area.Top==info.Monitor.Top)area.Top++;else if(edge==2&&area.Right==info.Monitor.Right)area.Right--;else if(edge==3&&area.Bottom==info.Monitor.Bottom)area.Bottom--;
        }
        return area;
    }
    // Colours come from the resources of the look, so a change of the look needs no new template.
    private static ControlTemplate Template()=>(ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Window">
          <ControlTemplate.Resources>
            <Style x:Key="TitleButton" TargetType="Button">
              <Setter Property="Width" Value="46"/><Setter Property="Focusable" Value="False"/><Setter Property="WindowChrome.IsHitTestVisibleInChrome" Value="True"/>
              <Setter Property="Foreground" Value="{DynamicResource TitleInk}"/><Setter Property="Background" Value="{DynamicResource TitleHover}"/><Setter Property="BorderBrush" Value="{DynamicResource TitleAccent}"/>
              <Setter Property="ToolTipService.InitialShowDelay" Value="700"/>
              <Setter Property="Template"><Setter.Value>
                <ControlTemplate TargetType="Button">
                  <Grid Background="Transparent">
                    <Border x:Name="Plate" Margin="3,4" CornerRadius="{DynamicResource TitleCorner}" Background="{TemplateBinding Background}" Opacity="0"/>
                    <Path x:Name="Sign" Data="{Binding Content,RelativeSource={RelativeSource TemplatedParent}}" Stroke="{TemplateBinding Foreground}" StrokeThickness="1.3" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round" HorizontalAlignment="Center" VerticalAlignment="Center"/>
                  </Grid>
                  <ControlTemplate.Triggers>
                    <DataTrigger Binding="{Binding IsActive,RelativeSource={RelativeSource AncestorType=Window}}" Value="False"><Setter TargetName="Sign" Property="Opacity" Value="0.55"/></DataTrigger>
                    <Trigger Property="IsMouseOver" Value="True">
                      <Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Plate" Storyboard.TargetProperty="Opacity" To="1" Duration="0:0:0.14"/></Storyboard></BeginStoryboard></Trigger.EnterActions>
                      <Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Plate" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.12"/></Storyboard></BeginStoryboard></Trigger.ExitActions>
                      <Setter TargetName="Sign" Property="Stroke" Value="{Binding BorderBrush,RelativeSource={RelativeSource TemplatedParent}}"/><Setter TargetName="Sign" Property="Opacity" Value="1"/>
                    </Trigger>
                    <Trigger Property="Tag" Value="hover">
                      <Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Plate" Storyboard.TargetProperty="Opacity" To="1" Duration="0:0:0.14"/></Storyboard></BeginStoryboard></Trigger.EnterActions>
                      <Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Plate" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.12"/></Storyboard></BeginStoryboard></Trigger.ExitActions>
                      <Setter TargetName="Sign" Property="Stroke" Value="{Binding BorderBrush,RelativeSource={RelativeSource TemplatedParent}}"/><Setter TargetName="Sign" Property="Opacity" Value="1"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value></Setter>
            </Style>
          </ControlTemplate.Resources>
          <Border Background="{TemplateBinding Background}">
            <DockPanel LastChildFill="True">
              <Border x:Name="TitleStrip" DockPanel.Dock="Top" Height="34" Background="{DynamicResource TitleFill}">
                <StackPanel Orientation="Horizontal" HorizontalAlignment="Right">
                  <Button x:Name="TitleMinimize" Style="{StaticResource TitleButton}" Content="M 0,0 L 11,0" Command="{x:Static SystemCommands.MinimizeWindowCommand}" ToolTip="{DynamicResource TitleMinimizeName}" AutomationProperties.Name="{DynamicResource TitleMinimizeName}"/>
                  <Button x:Name="TitleMaximize" Style="{StaticResource TitleButton}" Content="M 2,0 L 9,0 A 2,2 0 0 1 11,2 L 11,9 A 2,2 0 0 1 9,11 L 2,11 A 2,2 0 0 1 0,9 L 0,2 A 2,2 0 0 1 2,0 Z" Command="{x:Static SystemCommands.MaximizeWindowCommand}" AutomationProperties.Name="{DynamicResource TitleMaximizeName}"/>
                  <Button x:Name="TitleClose" Style="{StaticResource TitleButton}" Content="M 0,0 L 10,10 M 10,0 L 0,10" Background="{DynamicResource TitleAccent}" BorderBrush="{DynamicResource TitleOnAccent}" Command="{x:Static SystemCommands.CloseWindowCommand}" ToolTip="{DynamicResource DialogClose}" AutomationProperties.Name="{DynamicResource DialogClose}"/>
                </StackPanel>
              </Border>
              <AdornerDecorator><ContentPresenter/></AdornerDecorator>
            </DockPanel>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="WindowState" Value="Maximized">
              <Setter TargetName="TitleMaximize" Property="Content" Value="M 1.5,3 L 7,3 A 1.5,1.5 0 0 1 8.5,4.5 L 8.5,9.5 A 1.5,1.5 0 0 1 7,11 L 1.5,11 A 1.5,1.5 0 0 1 0,9.5 L 0,4.5 A 1.5,1.5 0 0 1 1.5,3 Z M 3,0 L 9,0 A 2,2 0 0 1 11,2 L 11,8"/>
              <Setter TargetName="TitleMaximize" Property="AutomationProperties.Name" Value="{DynamicResource TitleRestoreName}"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);
}
