using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Education.Core;

namespace Education.Desktop;

// What the learner can choose, and how a choice becomes brushes, fonts and corners.
public static partial class Theme
{
    // The palette itself is shared with the phone: Education.Core/LookCatalog.cs.
    public static LookBoard[] DarkBoards=>LookCatalog.DarkBoards;
    public static LookBoard[] LightBoards=>LookCatalog.LightBoards;
    public static LookChalk[] Chalks=>LookCatalog.Chalks;
    public static LookOption[] Fonts=>LookCatalog.Fonts;
    public static LookOption[] HeadingFonts=>LookCatalog.HeadingFonts;
    public static LookOption[] Patterns=>LookCatalog.Patterns;
    public static LookOption[] TileStyles=>LookCatalog.TileStyles;
    public static LookOption[] CornerStyles=>LookCatalog.CornerStyles;
    public static int[] Scales=>LookCatalog.Scales;
    public static LookPreset[] Presets=>LookCatalog.Presets;

    public static Look Current=new();
    public static bool Dark=true;
    public static Brush Good=Brushes.LightGreen,Bad=Brushes.Salmon,OnAccent=Brushes.Black,Raised=Brushes.DimGray;
    public static FontFamily Display=new("Segoe UI");
    public static DataTemplate CapsTemplate=new(),TabTemplate=new(),ActiveTabTemplate=new();
    private static string accentHex="#F5873A";
    private static double fontFactor=1;
    private static int corners;

    public static T Pick<T>(T[] options,string? key) where T:LookOption=>LookCatalog.Pick(options,key);
    public static Color Hex(string value)=>(Color)ColorConverter.ConvertFromString(value);
    private static Brush Solid(Color color){var brush=new SolidColorBrush(color);brush.Freeze();return brush;}
    private static Color Mix(Color under,Color over,double part)=>Color.FromRgb((byte)(under.R+(over.R-under.R)*part),(byte)(under.G+(over.G-under.G)*part),(byte)(under.B+(over.B-under.B)*part));
    public static double Luminance(Color c)
    {
        static double Channel(byte v){double x=v/255d;return x<=.03928?x/12.92:Math.Pow((x+.055)/1.055,2.4);}
        return .2126*Channel(c.R)+.7152*Channel(c.G)+.0722*Channel(c.B);
    }
    // The monospaced letters are wider and look larger at the same size.
    public static double Size(double size)=>Math.Round(size*fontFactor*2)/2;
    public static double Scale=>Math.Clamp(Current.Scale,80,150)/100d;
    // Soft, round (the earlier look) and sharp values for the same element.
    public static double Corner(string element)=>(element switch
    {
        "button" or "input"=>new[]{8d,12,2},"menu"=>[12,16,4],"item"=>[6,9,2],"panel"=>[12,18,3],"dialog"=>[14,20,4],"card"=>[10,14,3],"check"=>[5,6,2],_=>[8,12,2]
    })[corners];

    // Windows knows the embedded Nunito file as "Nunito Sans Normal"; other names silently fall back to Segoe UI.
    public static FontFamily Family(string key)=>key=="hand"?new(new Uri("pack://application:,,,/"),"./Fonts/#Caveat, Segoe UI"):Pick(Fonts,key).Key switch
    {
        "mono"=>new(new Uri("pack://application:,,,/"),"./Fonts/#JetBrains Mono NL, Consolas, Segoe UI"),
        "sans"=>new(new Uri("pack://application:,,,/"),"./Fonts/#Nunito Sans Normal, Segoe UI"),
        _=>new("Segoe UI")
    };

    private static void ApplyLook(string mode,Look look)
    {
        Current=look;Dark=mode=="dark";
        var board=Dark?Pick(DarkBoards,look.DarkBoard):Pick(LightBoards,look.LightBoard);
        var chalk=Pick(Chalks,look.Accent);accentHex=Dark?chalk.Dark:chalk.Light;
        var background=Hex(board.Background);var accent=Hex(accentHex);var text=Hex(board.Text);
        Background=Solid(background);Surface=Solid(Hex(board.Surface));Line=Solid(Hex(board.Line));Muted=Solid(Hex(board.Muted));Text=Solid(text);
        Accent=Solid(accent);Wash=Solid(Mix(background,accent,Dark?.2:.12));Raised=Solid(Mix(background,text,Dark?.12:.08));
        OnAccent=Luminance(accent)>.3?Brushes.Black:Brushes.White;
        Good=Solid(Hex(Dark?"#8CD6A0":"#2A7A45"));Bad=Solid(Hex(Dark?"#FF9A8D":"#B83A2E"));
        // Outlined tiles leave the board visible, glass ones keep the earlier haze.
        Glass=Solid(Hex(Pick(TileStyles,look.Tiles).Key=="glass"?(Dark?"#12FFFFFF":"#26FFFFFF"):Dark?"#0AFFFFFF":"#99FFFFFF"));
        Font=Family(look.Font);fontFactor=Pick(Fonts,look.Font).Key=="mono"?.92:1;
        Display=Pick(HeadingFonts,look.Headings).Key=="hand"?Family("hand"):Font;
        corners=Array.IndexOf(CornerStyles,Pick(CornerStyles,look.Corners));
        var label=new FrameworkElementFactory(typeof(TrackedText));label.SetBinding(TrackedText.TextProperty,new Binding());
        CapsTemplate=new DataTemplate{VisualTree=label};CapsTemplate.Seal();
        DataTemplate Tab(Brush line)
        {
            var name=new FrameworkElementFactory(typeof(TrackedText));name.SetBinding(TrackedText.TextProperty,new Binding());
            var stroke=new FrameworkElementFactory(typeof(System.Windows.Controls.Border));stroke.SetValue(FrameworkElement.HeightProperty,3d);stroke.SetValue(System.Windows.Controls.Border.CornerRadiusProperty,new CornerRadius(1.5));stroke.SetValue(System.Windows.Controls.Border.BackgroundProperty,line);stroke.SetValue(FrameworkElement.MarginProperty,new Thickness(0,6,0,0));
            var stack=new FrameworkElementFactory(typeof(System.Windows.Controls.StackPanel));stack.AppendChild(name);stack.AppendChild(stroke);var template=new DataTemplate{VisualTree=stack};template.Seal();return template;
        }
        TabTemplate=Tab(Brushes.Transparent);ActiveTabTemplate=Tab(Accent);
    }

    // Templates are parsed again for every look, so plain values can replace the markers.
    private static object Xaml(string markup)
    {
        foreach(string element in new[]{"button","input","menu","item","panel","dialog","card","check"})
            markup=markup.Replace("@"+element,Corner(element).ToString(System.Globalization.CultureInfo.InvariantCulture));
        return System.Windows.Markup.XamlReader.Parse(markup.Replace("@accent",accentHex));
    }
    internal static object ParseMarkup(string markup)=>Xaml(markup);

    public static void AddPattern(System.Windows.Controls.Grid backdrop)
    {
        string pattern=Pick(Patterns,Current.Pattern).Key;var ink=((SolidColorBrush)Text).Color;
        Color Ink(byte alpha)=>Color.FromArgb(alpha,ink.R,ink.G,ink.B);
        if(Pick(TileStyles,Current.Tiles).Key=="glass")
            backdrop.Children.Add(new Ellipse{Width=460,Height=340,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,70,10,0),Fill=Accent,Opacity=.07,Effect=new BlurEffect{Radius=90}});
        if(pattern=="clean")return;
        var drawing=new DrawingGroup();double side;
        if(pattern=="dust")
        {
            // Broad strokes left by a wiped sponge and a little loose chalk.
            side=900;var random=new Random(7);
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent,null,new RectangleGeometry(new Rect(0,0,side,side))));
            for(int i=0;i<26;i++)
            {
                double width=260+random.NextDouble()*380,height=26+random.NextDouble()*60;
                var center=new Point(width/2+random.NextDouble()*(side-width),height+random.NextDouble()*(side-2*height));
                var smear=new RadialGradientBrush(Ink((byte)(Dark?5:5)),Ink(0));
                drawing.Children.Add(new GeometryDrawing(smear,null,new EllipseGeometry(center,width/2,height/2,new RotateTransform(-14+random.NextDouble()*20,center.X,center.Y))));
            }
            for(int i=0;i<420;i++)drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Ink((byte)(8+random.Next(16)))),null,new EllipseGeometry(new Point(random.NextDouble()*side,random.NextDouble()*side),.7,.7)));
        }
        else
        {
            side=pattern=="grid"?28:24;
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent,null,new RectangleGeometry(new Rect(0,0,side,side))));
            if(pattern=="grid"){var pen=new Pen(new SolidColorBrush(Ink((byte)(Dark?13:20))),1);drawing.Children.Add(new GeometryDrawing(null,pen,Geometry.Parse("M 0.5,0 L 0.5,28 M 0,0.5 L 28,0.5")));}
            else drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Ink((byte)(Dark?30:40))),null,new EllipseGeometry(new Point(12,12),1,1)));
        }
        drawing.Freeze();
        var tile=new DrawingBrush(drawing){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,side,side),ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,side,side)};
        RenderOptions.SetCachingHint(tile,CachingHint.Cache);tile.Freeze();
        backdrop.Children.Add(new Rectangle{Fill=tile});
    }
}

// Short interface labels in spaced capitals. WPF text has no letter spacing, so every letter is placed here.
internal sealed class TrackedText:FrameworkElement
{
    private const FrameworkPropertyMetadataOptions Layout=FrameworkPropertyMetadataOptions.AffectsMeasure|FrameworkPropertyMetadataOptions.AffectsRender;
    private const FrameworkPropertyMetadataOptions Inherited=Layout|FrameworkPropertyMetadataOptions.Inherits;
    public static readonly DependencyProperty TextProperty=DependencyProperty.Register(nameof(Text),typeof(string),typeof(TrackedText),new FrameworkPropertyMetadata("",Layout));
    public static readonly DependencyProperty FontFamilyProperty=System.Windows.Documents.TextElement.FontFamilyProperty.AddOwner(typeof(TrackedText),new FrameworkPropertyMetadata(SystemFonts.MessageFontFamily,Inherited));
    public static readonly DependencyProperty FontSizeProperty=System.Windows.Documents.TextElement.FontSizeProperty.AddOwner(typeof(TrackedText),new FrameworkPropertyMetadata(SystemFonts.MessageFontSize,Inherited));
    public static readonly DependencyProperty FontWeightProperty=System.Windows.Documents.TextElement.FontWeightProperty.AddOwner(typeof(TrackedText),new FrameworkPropertyMetadata(FontWeights.Normal,Inherited));
    public static readonly DependencyProperty ForegroundProperty=System.Windows.Documents.TextElement.ForegroundProperty.AddOwner(typeof(TrackedText),new FrameworkPropertyMetadata(Brushes.Black,Inherited));
    public string Text{get=>(string)GetValue(TextProperty);set=>SetValue(TextProperty,value);}
    public double FontSize{get=>(double)GetValue(FontSizeProperty);set=>SetValue(FontSizeProperty,value);}
    public FontWeight FontWeight{get=>(FontWeight)GetValue(FontWeightProperty);set=>SetValue(FontWeightProperty,value);}
    public Brush Foreground{get=>(Brush)GetValue(ForegroundProperty);set=>SetValue(ForegroundProperty,value);}
    private double Spacing=>Theme.Current.Caps?FontSize*.09:0;
    private List<FormattedText> Letters()
    {
        var culture=System.Globalization.CultureInfo.CurrentUICulture;string text=Text??"";if(Theme.Current.Caps)text=text.ToUpper(culture);
        var face=new Typeface((FontFamily)GetValue(FontFamilyProperty),FontStyles.Normal,FontWeight,FontStretches.Normal);double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText Letter(string part)=>new(part,culture,FlowDirection.LeftToRight,face,FontSize,Foreground,dpi);
        if(Spacing==0)return text.Length==0?[]:[Letter(text)];
        var result=new List<FormattedText>();var parts=System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while(parts.MoveNext())result.Add(Letter(parts.GetTextElement()));
        return result;
    }
    protected override Size MeasureOverride(Size available)
    {
        var letters=Letters();if(letters.Count==0)return new Size();
        return new Size(letters.Sum(l=>l.WidthIncludingTrailingWhitespace)+Spacing*(letters.Count-1),letters.Max(l=>l.Height));
    }
    protected override void OnRender(DrawingContext dc)
    {
        double x=0;foreach(var letter in Letters()){dc.DrawText(letter,new Point(x,0));x+=letter.WidthIncludingTrailingWhitespace+Spacing;}
    }
}
