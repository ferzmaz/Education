using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Education.Desktop;

public static partial class Theme
{
    public static Brush Background=Brushes.Black,Surface=Brushes.Black,Text=Brushes.White,Muted=Brushes.Gray,Accent=Brushes.Pink,Line=Brushes.Gray,Glass=Brushes.White,Wash=Brushes.Pink;
    public static FontFamily Font=new(new Uri("pack://application:,,,/"),"./Fonts/#Nunito Sans");
    public static Border Panel(UIElement child)=>new(){Child=child,Background=Glass,BorderBrush=Line,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(Corner("panel")),Padding=new Thickness(20),Margin=new Thickness(0,8,0,18)};
    public static void Apply(string theme)
    {
        var look=((App)Application.Current).Engine.State.Settings.Look??new Education.Core.Look();
        ApplyLook(theme,look);bool dark=Dark;
        var resources=Application.Current.Resources;resources.Clear();resources["HoverWash"]=Wash;
        ApplyChrome(resources,dark);
        Style StyleFor(Type t,params (DependencyProperty,object)[] values){var s=new Style(t);foreach(var (p,v) in values)s.Setters.Add(new Setter(p,v));resources.Add(t,s);return s;}
        StyleFor(typeof(Window),(Control.BackgroundProperty,Background),(Control.ForegroundProperty,Text),(Control.FontFamilyProperty,Font),(Control.FontSizeProperty,Size(15)));
        var buttonTemplate=(ControlTemplate)Xaml("""
          <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
            <Grid x:Name="Frame" Background="Transparent">
              <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="@button">
                <ContentPresenter Margin="{TemplateBinding Padding}" HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="{TemplateBinding VerticalContentAlignment}" RecognizesAccessKey="True"/>
              </Border>
              <!-- Keep the hover and focus chrome independent of content layout and hit testing. -->
              <Grid IsHitTestVisible="False">
                <Border x:Name="Hover" CornerRadius="@button" BorderBrush="@accent" BorderThickness="1" Opacity="0" RenderTransformOrigin="0.5,0.5">
                  <Border.Background><SolidColorBrush Color="@accent" Opacity="0.18"/></Border.Background>
                  <Border.RenderTransform><ScaleTransform ScaleX="0.975" ScaleY="0.94"/></Border.RenderTransform>
                </Border>
                <Border x:Name="Focus" CornerRadius="@button" BorderBrush="@accent" BorderThickness="2" Opacity="0"/>
              </Grid>
            </Grid>
            <ControlTemplate.Triggers>
              <MultiTrigger>
                <MultiTrigger.Conditions>
                  <Condition Property="IsMouseOver" Value="True"/>
                  <Condition Property="IsEnabled" Value="True"/>
                </MultiTrigger.Conditions>
                <MultiTrigger.EnterActions>
                  <BeginStoryboard><Storyboard>
                    <DoubleAnimation Storyboard.TargetName="Hover" Storyboard.TargetProperty="Opacity" To="1" Duration="0:0:0.16"/>
                    <DoubleAnimation Storyboard.TargetName="Hover" Storyboard.TargetProperty="(UIElement.RenderTransform).(ScaleTransform.ScaleX)" To="1" Duration="0:0:0.16"/>
                    <DoubleAnimation Storyboard.TargetName="Hover" Storyboard.TargetProperty="(UIElement.RenderTransform).(ScaleTransform.ScaleY)" To="1" Duration="0:0:0.16"/>
                  </Storyboard></BeginStoryboard>
                </MultiTrigger.EnterActions>
                <MultiTrigger.ExitActions>
                  <BeginStoryboard><Storyboard>
                    <DoubleAnimation Storyboard.TargetName="Hover" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.12"/>
                    <DoubleAnimation Storyboard.TargetName="Hover" Storyboard.TargetProperty="(UIElement.RenderTransform).(ScaleTransform.ScaleX)" To="0.975" Duration="0:0:0.12"/>
                    <DoubleAnimation Storyboard.TargetName="Hover" Storyboard.TargetProperty="(UIElement.RenderTransform).(ScaleTransform.ScaleY)" To="0.94" Duration="0:0:0.12"/>
                  </Storyboard></BeginStoryboard>
                </MultiTrigger.ExitActions>
              </MultiTrigger>
              <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Focus" Property="Opacity" Value="1"/></Trigger>
              <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Frame" Property="Opacity" Value="0.38"/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
          """);
        StyleFor(typeof(Button),(Control.TemplateProperty,buttonTemplate),(Control.BackgroundProperty,Surface),(Control.ForegroundProperty,Text),(Control.BorderBrushProperty,Line),(Control.PaddingProperty,new Thickness(14,8,14,8)),(FrameworkElement.MarginProperty,new Thickness(0,0,8,8)),(Control.FontSizeProperty,Size(14)),(Control.CursorProperty,System.Windows.Input.Cursors.Hand));
        var menuTemplate=(ControlTemplate)Xaml("""
          <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ContextMenu">
            <Border Margin="8" Padding="7" CornerRadius="@menu" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1">
              <Border.Effect><DropShadowEffect BlurRadius="14" ShadowDepth="3" Opacity="0.18"/></Border.Effect><ItemsPresenter/>
            </Border>
          </ControlTemplate>
          """);
        StyleFor(typeof(ContextMenu),(Control.TemplateProperty,menuTemplate),(Control.BackgroundProperty,Surface),(Control.ForegroundProperty,Text),(Control.BorderBrushProperty,Line));
        var menuItemTemplate=(ControlTemplate)Xaml("""
          <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="MenuItem">
            <Border x:Name="Item" CornerRadius="@item" Padding="14,11" Background="Transparent"><ContentPresenter ContentSource="Header" RecognizesAccessKey="True"/></Border>
            <ControlTemplate.Triggers><Trigger Property="IsHighlighted" Value="True"><Setter TargetName="Item" Property="Background" Value="{DynamicResource HoverWash}"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.4"/></Trigger></ControlTemplate.Triggers>
          </ControlTemplate>
          """);
        StyleFor(typeof(MenuItem),(Control.TemplateProperty,menuItemTemplate),(Control.ForegroundProperty,Text),(Control.FontFamilyProperty,Font),(Control.FontSizeProperty,Size(14)));
        var inputTemplate=(ControlTemplate)Xaml("""
          <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="TextBox">
            <Border x:Name="Frame" CornerRadius="@input" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" Padding="{TemplateBinding Padding}"><ScrollViewer x:Name="PART_ContentHost"/></Border>
            <ControlTemplate.Triggers><Trigger Property="IsKeyboardFocusWithin" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="@accent"/></Trigger></ControlTemplate.Triggers>
          </ControlTemplate>
          """);
        StyleFor(typeof(TextBox),(Control.TemplateProperty,inputTemplate),(Control.BackgroundProperty,Surface),(Control.ForegroundProperty,Text),(Control.BorderBrushProperty,Line),(Control.PaddingProperty,new Thickness(12,10,12,10)),(Control.FontSizeProperty,Size(16)),(TextBox.CaretBrushProperty,Accent),(Control.VerticalContentAlignmentProperty,VerticalAlignment.Center));
        StyleFor(typeof(CheckBox),(Control.ForegroundProperty,Text),(FrameworkElement.MarginProperty,new Thickness(0,8,0,8)));
        StyleFor(typeof(ListBox),(Control.BackgroundProperty,Surface),(Control.ForegroundProperty,Text),(Control.BorderThicknessProperty,new Thickness(0)),(Control.PaddingProperty,new Thickness(6)));
        var item=new Style(typeof(ListBoxItem));item.Setters.Add(new Setter(Control.ForegroundProperty,Text));item.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(12)));item.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));
        var selected=new Trigger{Property=ListBoxItem.IsSelectedProperty,Value=true};selected.Setters.Add(new Setter(Control.BackgroundProperty,Line));item.Triggers.Add(selected);resources.Add(typeof(ListBoxItem),item);
        StyleFor(typeof(DataGrid),(Control.BackgroundProperty,Surface),(Control.ForegroundProperty,Text),(Control.FontFamilyProperty,Font),(Control.FontSizeProperty,Size(15)),(DataGrid.MinRowHeightProperty,38d),(DataGrid.ColumnHeaderHeightProperty,38d),(Control.BorderBrushProperty,Line),(DataGrid.RowBackgroundProperty,Surface),(DataGrid.AlternatingRowBackgroundProperty,Background),(DataGrid.HorizontalGridLinesBrushProperty,Line),(DataGrid.VerticalGridLinesBrushProperty,Line),(DataGrid.HeadersVisibilityProperty,DataGridHeadersVisibility.Column),(DataGrid.AutoGenerateColumnsProperty,false),(DataGrid.CanUserAddRowsProperty,false),(DataGrid.EnableRowVirtualizationProperty,true),(DataGrid.EnableColumnVirtualizationProperty,true));
        StyleFor(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader),(Control.BackgroundProperty,Background),(Control.ForegroundProperty,Muted),(Control.PaddingProperty,new Thickness(10)),(Control.BorderBrushProperty,Line));
        var cell=new Style(typeof(DataGridCell));cell.Setters.Add(new Setter(Control.ForegroundProperty,Text));cell.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(0)));
        var cellSelected=new Trigger{Property=DataGridCell.IsSelectedProperty,Value=true};cellSelected.Setters.Add(new Setter(Control.BackgroundProperty,Wash));cellSelected.Setters.Add(new Setter(Control.ForegroundProperty,Text));cell.Triggers.Add(cellSelected);
        resources.Add(typeof(DataGridCell),cell);
        var row=new Style(typeof(DataGridRow));row.Setters.Add(new Setter(Control.ForegroundProperty,Text));var hover=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};hover.Setters.Add(new Setter(Control.BackgroundProperty,Wash));row.Triggers.Add(hover);resources.Add(typeof(DataGridRow),row);
        StyleFor(typeof(ComboBox),(Control.ForegroundProperty,Brushes.Black),(FrameworkElement.MarginProperty,new Thickness(0,4,8,8)),(Control.PaddingProperty,new Thickness(8)));
        StyleFor(typeof(RadioButton),(Control.ForegroundProperty,Text),(Control.FontSizeProperty,Size(15)));
    }
}
