using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;

namespace Education.Desktop;

public static class Dialogs
{
    public static Window Shell(Window owner,string title,double width=540,double height=300)
    {
        var window=new Window{Owner=owner,Title=title,Width=width*Theme.Scale,Height=height*Theme.Scale,Background=Theme.Background,Foreground=Theme.Text,ShowInTaskbar=false,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.CanResizeWithGrip};
        WindowChrome.SetWindowChrome(window,new WindowChrome{CaptionHeight=0,CornerRadius=new CornerRadius(Theme.Corner("dialog")*Theme.Scale),GlassFrameThickness=new Thickness(0),ResizeBorderThickness=new Thickness(6),UseAeroCaptionButtons=false});
        window.Template=(ControlTemplate)Theme.ParseMarkup("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Window">
              <Border Background="{TemplateBinding Background}" BorderBrush="{DynamicResource DialogLine}" BorderThickness="1" CornerRadius="@dialog" Padding="1" LayoutTransform="{DynamicResource DialogScale}">
                <Grid><Grid.RowDefinitions><RowDefinition Height="48"/><RowDefinition Height="*"/></Grid.RowDefinitions>
                  <Border x:Name="DialogTitleBar" Padding="24,0,10,0" BorderBrush="{DynamicResource DialogLine}" BorderThickness="0,0,0,1" Background="Transparent">
                    <DockPanel LastChildFill="True"><Button DockPanel.Dock="Right" Content="×" Width="34" Height="32" Margin="8,6,2,6" Padding="0" FontSize="23" Background="Transparent" BorderThickness="0" Command="{x:Static SystemCommands.CloseWindowCommand}" CommandTarget="{Binding RelativeSource={RelativeSource TemplatedParent}}" ToolTip="{DynamicResource DialogClose}"/>
                      <TextBlock Text="{TemplateBinding Title}" VerticalAlignment="Center" Foreground="{DynamicResource DialogMuted}" FontSize="13" TextTrimming="CharacterEllipsis"/>
                    </DockPanel>
                  </Border>
                  <AdornerDecorator Grid.Row="1"><ContentPresenter x:Name="DialogContent" Content="{TemplateBinding Content}"/></AdornerDecorator>
                  <ResizeGrip Grid.Row="1" Width="14" Height="14" HorizontalAlignment="Right" VerticalAlignment="Bottom" Margin="0,0,5,5"/>
                </Grid>
              </Border>
            </ControlTemplate>
            """);
        window.Resources["DialogScale"]=new ScaleTransform(Theme.Scale,Theme.Scale);
        window.CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand,(_,_)=>window.Close()));
        window.Loaded+=(_,_)=>
        {
            if(window.Template.FindName("DialogTitleBar",window) is Border titleBar)titleBar.MouseLeftButtonDown+=(_,e)=>{if(e.ClickCount==1&&e.LeftButton==MouseButtonState.Pressed)window.DragMove();};
            if(SystemParameters.ClientAreaAnimation&&!Environment.GetCommandLineArgs().Contains("--smoke")&&window.Template.FindName("DialogContent",window) is FrameworkElement body)
            {
                body.RenderTransform=new TranslateTransform(0,8);body.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(170)));((TranslateTransform)body.RenderTransform).BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(8,0,TimeSpan.FromMilliseconds(190)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
            }
        };
        WindowPlacement.Attach(window,owner,width*Theme.Scale,height*Theme.Scale);return window;
    }
    internal static TextBlock Label(string text,double size=14,Brush? brush=null)=>new(){Text=text,FontSize=Theme.Size(size),Foreground=brush??Theme.Text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
    internal static StackPanel Heading(string title,string subtitle)
    {
        var p=new StackPanel{Margin=new Thickness(0,0,0,14)};var h=Label(title,27);h.FontWeight=FontWeights.Bold;h.FontFamily=Theme.Display;p.Children.Add(h);p.Children.Add(Label(subtitle,13,Theme.Muted));return p;
    }
    public static void Info(Window owner,string title,string message)=>Ask(owner,title,message,false);
    public static bool Ask(Window owner,string title,string message,bool cancel=true)
    {
        var app=(App)Application.Current;var w=Shell(owner,title,580,330);var p=new DockPanel{Margin=new Thickness(24)};w.Content=p;
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};DockPanel.SetDock(buttons,Dock.Bottom);p.Children.Add(buttons);
        var ok=new Button{Content=cancel?app.T("Продолжить","Continue"):"OK",IsDefault=true};ok.Click+=(_,_)=>w.DialogResult=true;buttons.Children.Add(ok);
        if(cancel)buttons.Children.Add(new Button{Content=app.T("Отмена","Cancel"),IsCancel=true});
        p.Children.Add(new ScrollViewer{Content=new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,FontSize=Theme.Size(16),Margin=new Thickness(0,0,0,20)}});
        return w.ShowDialog()==true;
    }
    public static string? Prompt(Window owner,string title,string initial="")
    {
        var app=(App)Application.Current;var w=Shell(owner,title,540,280);var p=new StackPanel{Margin=new Thickness(24)};w.Content=p;
        p.Children.Add(new TextBlock{Text=title,Margin=new Thickness(0,0,0,14)});var input=new TextBox{Text=initial};p.Children.Add(input);
        var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,20,0,0)};p.Children.Add(row);
        var ok=new Button{Content=app.T("Сохранить","Save"),IsDefault=true};ok.Click+=(_,_)=>{if(!string.IsNullOrWhiteSpace(input.Text))w.DialogResult=true;};row.Children.Add(ok);row.Children.Add(new Button{Content=app.T("Отмена","Cancel"),IsCancel=true});
        w.Loaded+=(_,_)=>{input.Focus();input.SelectAll();};return w.ShowDialog()==true?input.Text:null;
    }
}
