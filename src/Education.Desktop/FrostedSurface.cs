using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Education.Desktop;

// Samples only the background layer, never the tile or its text (no feedback loop).
internal static class FrostedSurface
{
    public static FrameworkElement Create(UIElement content,FrameworkElement backdrop)
    {
        double corner=Theme.Corner("button");
        if(Theme.Pick(Theme.TileStyles,Theme.Current.Tiles).Key!="glass")
            return new Border{Child=content,Background=Theme.Glass,CornerRadius=new CornerRadius(corner)};
        var surface=new Grid{ClipToBounds=true};
        var sample=new VisualBrush(backdrop){ViewboxUnits=BrushMappingMode.Absolute,Stretch=Stretch.Fill};
        surface.Children.Add(new Rectangle{Fill=sample,Margin=new Thickness(-24),Effect=new BlurEffect{Radius=24},IsHitTestVisible=false});
        surface.Children.Add(new Border{Background=Theme.Glass,IsHitTestVisible=false});
        var grain=new DrawingGroup();var random=new Random(41);
        for(int i=0;i<160;i++){byte light=(byte)(random.Next(2)==0?255:0);var brush=new SolidColorBrush(Color.FromArgb(15,light,light,light));grain.Children.Add(new GeometryDrawing(brush,null,new EllipseGeometry(new Point(random.NextDouble()*64,random.NextDouble()*64),.45,.45)));}
        var texture=new DrawingBrush(grain){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,64,64)};texture.Freeze();
        surface.Children.Add(new Rectangle{Fill=texture,IsHitTestVisible=false});surface.Children.Add(content);
        Rect previous=Rect.Empty;
        surface.LayoutUpdated+=(_,_)=>
        {
            if(!surface.IsVisible||surface.ActualWidth<=0||backdrop.ActualWidth<=0)return;
            var p=surface.TranslatePoint(new Point(),backdrop);var bounds=new Rect(p.X-24,p.Y-24,surface.ActualWidth+48,surface.ActualHeight+48);
            if(bounds==previous)return;previous=bounds;sample.Viewbox=bounds;surface.Clip=new RectangleGeometry(new Rect(0,0,surface.ActualWidth,surface.ActualHeight),corner,corner);
        };
        return surface;
    }
}
