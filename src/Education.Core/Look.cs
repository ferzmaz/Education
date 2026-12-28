namespace Education.Core;

// Appearance choices next to the dark/light switch. Purely visual: learning rules never read them.
// Unknown or missing values fall back to the first choice, so a backup always opens.
public sealed class Look
{
    public string DarkBoard { get; set; } = "black";
    public string LightBoard { get; set; } = "white";
    public string Accent { get; set; } = "orange";
    public string Font { get; set; } = "mono";
    public string Headings { get; set; } = "same";
    public string Pattern { get; set; } = "clean";
    public string Tiles { get; set; } = "outline";
    public string Corners { get; set; } = "soft";
    public bool Caps { get; set; } = true;
    public int Scale { get; set; } = 100;
}
