namespace Education.Core;

// Everything a learner can choose in the appearance settings. The computer and the phone read the same lists.
public record LookOption(string Key,string Ru,string En);
public sealed record LookBoard(string Key,string Ru,string En,string Background,string Surface,string Line,string Muted,string Text,string Thumb):LookOption(Key,Ru,En);
public sealed record LookChalk(string Key,string Ru,string En,string Dark,string Light):LookOption(Key,Ru,En);
public sealed record LookPreset(string Ru,string En,string Mode,Look Look);

public static class LookCatalog
{
    public static readonly LookBoard[] DarkBoards=
    [
        new("black","Чёрная доска","Blackboard","#141414","#1F1F1F","#3D3D3D","#A6A6A6","#FFFFFF","#5A5A5A"),
        new("green","Школьная зелёная","School green","#14231D","#1C3028","#35513F","#A9C2B4","#F7FBF8","#4F7060"),
        new("navy","Ночная синяя","Night blue","#111827","#1A2436","#33435E","#A7B5CB","#F6F9FF","#4C5F80"),
        new("graphite","Графитовая","Graphite","#1C1B23","#26242F","#403B4D","#B9B1C5","#F5F1F8","#625B70"),
    ];
    public static readonly LookBoard[] LightBoards=
    [
        new("white","Белая","White","#FAFAFC","#FFFFFF","#E0DCE7","#66636F","#222129","#C9C2D1"),
        new("cream","Тетрадная","Notebook cream","#F6F1E6","#FFFCF5","#DDD3BF","#6A624F","#2A261E","#C4B99F"),
    ];
    public static readonly LookChalk[] Chalks=
    [
        new("orange","Оранжевый","Orange","#F5873A","#AD5317"),
        new("yellow","Жёлтый","Yellow","#F2D06B","#8A6500"),
        new("white","Белый","White","#F2F2F2","#2B2B2B"),
        new("green","Зелёный","Green","#8CCF9B","#2A7043"),
        new("blue","Голубой","Blue","#84B9F0","#2968B4"),
        new("lilac","Сиреневый","Lilac","#B9A2F0","#6B4FC4"),
        new("pink","Розовый","Pink","#EE78AC","#B8336C"),
    ];
    public static readonly LookOption[] Fonts=[new("mono","Моноширинный","Mono"),new("sans","Мягкий","Rounded"),new("system","Системный","System")];
    public static readonly LookOption[] HeadingFonts=[new("same","Как интерфейс","Same as interface"),new("hand","От руки","Handwritten")];
    public static readonly LookOption[] Patterns=[new("clean","Чистый","Clean"),new("dust","Следы мела","Chalk dust"),new("grid","Клетка","Grid"),new("dots","Точки","Dots")];
    public static readonly LookOption[] TileStyles=[new("outline","Контур","Outline"),new("glass","Стекло","Glass")];
    public static readonly LookOption[] CornerStyles=[new("soft","Мягкие","Soft"),new("round","Круглые","Round"),new("sharp","Строгие","Sharp")];
    public static readonly int[] Scales=[90,100,110,125];
    public static readonly LookPreset[] Presets=
    [
        new("Доска","Blackboard","dark",new()),
        new("Мел","Chalk","dark",new(){Accent="white",Headings="hand",Pattern="dust"}),
        new("Школа","School","dark",new(){DarkBoard="green",Accent="yellow",Headings="hand",Pattern="dust"}),
        new("Ночь","Night","dark",new(){DarkBoard="navy",Accent="blue",Pattern="dots"}),
        new("Тетрадь","Notebook","light",new(){LightBoard="cream",Accent="blue",Pattern="grid"}),
        new("Классика","Classic","dark",new(){DarkBoard="graphite",Accent="pink",Tiles="glass",Corners="round",Caps=false}),
    ];
    public static T Pick<T>(T[] options, string? key) where T : LookOption => options.FirstOrDefault(o => o.Key == key) ?? options[0];

    private static (int R, int G, int B) Rgb(string hex) => (Convert.ToInt32(hex.Substring(1, 2), 16), Convert.ToInt32(hex.Substring(3, 2), 16), Convert.ToInt32(hex.Substring(5, 2), 16));
    public static string Mix(string under, string over, double part)
    { var (a, b) = (Rgb(under), Rgb(over)); int M(int x, int y) => (int)(x + (y - x) * part); return $"#{M(a.R, b.R):X2}{M(a.G, b.G):X2}{M(a.B, b.B):X2}"; }
    public static double Luminance(string hex)
    { static double C(int v) { double x = v / 255d; return x <= .03928 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); } var (r, g, b) = Rgb(hex); return .2126 * C(r) + .7152 * C(g) + .0722 * C(b); }
}
