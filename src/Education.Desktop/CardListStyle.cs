using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;

namespace Education.Desktop;

public static partial class Theme
{
    public static void StyleCardList(DataGrid grid)
    {
        grid.Background = Brushes.Transparent;
        grid.BorderThickness = new Thickness(0);
        grid.GridLinesVisibility = DataGridGridLinesVisibility.None;
        grid.RowBackground = Surface;
        grid.AlternatingRowBackground = Surface;
        grid.MinRowHeight = 68;
        grid.ColumnHeaderHeight = 42;
        grid.RowHeaderWidth = 0;
        grid.Resources["CardSurface"] = Surface;
        grid.Resources["CardLine"] = Line;
        grid.Resources["CardWash"] = Wash;
        grid.Resources["CardAccent"] = Accent;
        grid.Resources["CardText"] = Text;
        grid.Resources["CardTick"] = OnAccent;
        grid.RowStyle = (Style)Xaml("""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="DataGridRow">
              <Setter Property="Background" Value="{DynamicResource CardSurface}"/>
              <Setter Property="BorderBrush" Value="{DynamicResource CardLine}"/>
              <Setter Property="BorderThickness" Value="1"/>
              <Setter Property="Margin" Value="0,0,0,8"/>
              <Setter Property="Foreground" Value="{DynamicResource CardText}"/>
              <Setter Property="Template">
                <Setter.Value>
                  <ControlTemplate TargetType="DataGridRow">
                    <Grid SnapsToDevicePixels="True">
                      <Border Margin="0,0,4,0" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="@card" IsHitTestVisible="False"/>
                      <DataGridCellsPresenter/>
                    </Grid>
                  </ControlTemplate>
                </Setter.Value>
              </Setter>
              <Style.Triggers>
                <Trigger Property="IsMouseOver" Value="True">
                  <Setter Property="BorderBrush" Value="{DynamicResource CardAccent}"/>
                </Trigger>
                <Trigger Property="IsSelected" Value="True">
                  <Setter Property="Background" Value="{DynamicResource CardWash}"/>
                  <Setter Property="BorderBrush" Value="{DynamicResource CardAccent}"/>
                </Trigger>
                <Trigger Property="IsKeyboardFocusWithin" Value="True">
                  <Setter Property="BorderBrush" Value="{DynamicResource CardAccent}"/>
                </Trigger>
              </Style.Triggers>
            </Style>
            """);
        var cell = new Style(typeof(DataGridCell));
        cell.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        cell.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        cell.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        cell.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
        grid.CellStyle = cell;
        var header = new Style(typeof(DataGridColumnHeader));
        header.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        header.Setters.Add(new Setter(Control.ForegroundProperty, Muted));
        header.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        header.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(14, 0, 8, 10)));
        header.Setters.Add(new Setter(Control.FontSizeProperty, Size(12)));
        header.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        grid.ColumnHeaderStyle = header;
        foreach (var column in grid.Columns.OfType<DataGridTextColumn>())
        {
            var text = new Style(typeof(TextBlock), column.ElementStyle);
            text.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(14, 14, 20, 14)));
            if (column.Binding is System.Windows.Data.Binding { Path.Path: "English" })
                text.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
            column.ElementStyle = text;
        }
        grid.Resources[typeof(CheckBox)] = (Style)Xaml("""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="CheckBox">
              <Setter Property="Cursor" Value="Hand"/>
              <Setter Property="Template">
                <Setter.Value>
                  <ControlTemplate TargetType="CheckBox">
                    <Grid Width="36" Height="40" Background="Transparent">
                      <Border x:Name="Box" Width="19" Height="19" CornerRadius="@check" BorderThickness="1.5" BorderBrush="{DynamicResource CardLine}" Background="{DynamicResource CardSurface}"/>
                      <Path x:Name="Tick" Data="M 0,4 L 4,8 L 11,0" Width="11" Height="8" Stroke="{DynamicResource CardTick}" StrokeThickness="2" Visibility="Collapsed" HorizontalAlignment="Center" VerticalAlignment="Center"/>
                    </Grid>
                    <ControlTemplate.Triggers>
                      <Trigger Property="IsChecked" Value="True">
                        <Setter TargetName="Box" Property="Background" Value="{DynamicResource CardAccent}"/>
                        <Setter TargetName="Box" Property="BorderBrush" Value="{DynamicResource CardAccent}"/>
                        <Setter TargetName="Tick" Property="Visibility" Value="Visible"/>
                      </Trigger>
                      <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Box" Property="BorderBrush" Value="{DynamicResource CardAccent}"/></Trigger>
                      <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Box" Property="BorderBrush" Value="{DynamicResource CardAccent}"/><Setter TargetName="Box" Property="BorderThickness" Value="2"/></Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Setter.Value>
              </Setter>
            </Style>
            """);
    }
}
