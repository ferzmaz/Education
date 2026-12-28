using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Education.Desktop;

public static partial class Theme
{
    private static void ApplyChrome(ResourceDictionary resources,bool dark)
    {
        resources["DialogLine"]=Line;resources["DialogMuted"]=Muted;resources["DialogClose"]=((App)Application.Current).T("Закрыть","Close");
        var words=(App)Application.Current;resources["TitleFill"]=Surface;resources["TitleInk"]=Text;resources["TitleHover"]=Wash;resources["TitleAccent"]=Accent;resources["TitleOnAccent"]=OnAccent;resources["TitleCorner"]=new CornerRadius(Corner("item"));
        resources["TitleMinimizeName"]=words.T("Свернуть","Minimize");resources["TitleMaximizeName"]=words.T("Развернуть","Maximize");resources["TitleRestoreName"]=words.T("Восстановить размер","Restore");
        resources["ScrollThumb"]=Solid(Hex((dark?Pick(DarkBoards,Current.DarkBoard):Pick(LightBoards,Current.LightBoard)).Thumb));resources["ScrollAccent"]=Accent;
        var template=(ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ScrollBar">
              <ControlTemplate.Resources>
                <Style x:Key="Page" TargetType="RepeatButton"><Setter Property="Focusable" Value="False"/><Setter Property="IsTabStop" Value="False"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></Setter.Value></Setter></Style>
                <Style x:Key="Grip" TargetType="Thumb"><Setter Property="MinHeight" Value="24"/><Setter Property="Template"><Setter.Value>
                  <ControlTemplate TargetType="Thumb"><Border x:Name="GripBody" Background="{DynamicResource ScrollThumb}" CornerRadius="4" Margin="3" Opacity="0.7"/>
                    <ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="GripBody" Property="Background" Value="{DynamicResource ScrollAccent}"/><Setter TargetName="GripBody" Property="Opacity" Value="1"/></Trigger><Trigger Property="IsDragging" Value="True"><Setter TargetName="GripBody" Property="Background" Value="{DynamicResource ScrollAccent}"/><Setter TargetName="GripBody" Property="Opacity" Value="1"/></Trigger></ControlTemplate.Triggers>
                  </ControlTemplate>
                </Setter.Value></Setter></Style>
              </ControlTemplate.Resources>
              <Grid Background="Transparent"><Track x:Name="PART_Track" IsDirectionReversed="True" Orientation="{TemplateBinding Orientation}" Minimum="{TemplateBinding Minimum}" Maximum="{TemplateBinding Maximum}" Value="{TemplateBinding Value}" ViewportSize="{TemplateBinding ViewportSize}">
                <Track.DecreaseRepeatButton><RepeatButton x:Name="Before" Style="{StaticResource Page}" Command="{x:Static ScrollBar.PageUpCommand}"/></Track.DecreaseRepeatButton>
                <Track.Thumb><Thumb x:Name="Grip" Style="{StaticResource Grip}"/></Track.Thumb>
                <Track.IncreaseRepeatButton><RepeatButton x:Name="After" Style="{StaticResource Page}" Command="{x:Static ScrollBar.PageDownCommand}"/></Track.IncreaseRepeatButton>
              </Track></Grid>
              <ControlTemplate.Triggers><Trigger Property="Orientation" Value="Horizontal"><Setter TargetName="PART_Track" Property="IsDirectionReversed" Value="False"/><Setter TargetName="Before" Property="Command" Value="{x:Static ScrollBar.PageLeftCommand}"/><Setter TargetName="After" Property="Command" Value="{x:Static ScrollBar.PageRightCommand}"/><Setter TargetName="Grip" Property="MinHeight" Value="6"/><Setter TargetName="Grip" Property="MinWidth" Value="24"/></Trigger></ControlTemplate.Triggers>
            </ControlTemplate>
            """);
        var scroll=new Style(typeof(ScrollBar));scroll.Setters.Add(new Setter(Control.TemplateProperty,template));scroll.Setters.Add(new Setter(FrameworkElement.WidthProperty,14d));scroll.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.Transparent));scroll.Setters.Add(new Setter(UIElement.FocusableProperty,false));
        var horizontal=new Trigger{Property=ScrollBar.OrientationProperty,Value=Orientation.Horizontal};horizontal.Setters.Add(new Setter(FrameworkElement.WidthProperty,double.NaN));horizontal.Setters.Add(new Setter(FrameworkElement.HeightProperty,14d));scroll.Triggers.Add(horizontal);resources[typeof(ScrollBar)]=scroll;
        var tip=new Style(typeof(ToolTip));tip.Setters.Add(new Setter(Control.BackgroundProperty,Surface));tip.Setters.Add(new Setter(Control.ForegroundProperty,Text));tip.Setters.Add(new Setter(Control.BorderBrushProperty,Line));tip.Setters.Add(new Setter(Control.FontFamilyProperty,Font));tip.Setters.Add(new Setter(Control.FontSizeProperty,Size(13)));tip.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty,480d));tip.Setters.Add(new Setter(Control.TemplateProperty,(ControlTemplate)Xaml("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ToolTip"><Border CornerRadius="@button" Padding="12,8" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1"><ContentPresenter><ContentPresenter.Resources><Style TargetType="TextBlock"><Setter Property="TextWrapping" Value="Wrap"/></Style></ContentPresenter.Resources></ContentPresenter></Border></ControlTemplate>
            """)));resources[typeof(ToolTip)]=tip;
    }
}
