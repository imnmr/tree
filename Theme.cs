using System.Numerics;
using Raylib_cs;

public static class Theme
{
    public static readonly Color Background = new(17, 20, 29, 255);
    public static readonly Color Grid       = new(255, 255, 255, 16);
    public static readonly Color Text       = new(236, 240, 250, 255);
    public static readonly Color TextDim    = new(140, 150, 175, 255);
    public static readonly Color Edge       = new(96, 108, 138, 255);
    public static readonly Color EdgeHi     = new(170, 200, 255, 255);

    static Vector4 Rgb(int r, int g, int b) => new(r, g, b, 255);

    /// <summary>Fill colour (0-255 per channel) used for each kind of highlight.</summary>
    public static Vector4 Fill(Mark m) => m switch
    {
        Mark.Path       => Rgb( 58,  98, 168),
        Mark.Current    => Rgb(245, 200,  66),
        Mark.Found      => Rgb( 84, 200, 120),
        Mark.New        => Rgb( 84, 200, 120),
        Mark.Doomed     => Rgb(226,  84,  84),
        Mark.Successor  => Rgb(176, 112, 236),
        Mark.Unbalanced => Rgb(232,  76,  76),
        Mark.Rotate     => Rgb(246, 148,  56),
        Mark.Updated    => Rgb( 62, 190, 222),
        Mark.Visited    => Rgb( 96, 150, 112),
        _               => Rgb( 62,  72,  98),
    };

    public static readonly (Mark Mark, string Label)[] Legend =
    {
        (Mark.None,       "Normal node"),
        (Mark.Path,       "On the path"),
        (Mark.Current,    "Being compared"),
        (Mark.Found,      "Found / new node"),
        (Mark.Updated,    "Height & balance recalculated"),
        (Mark.Unbalanced, "Unbalanced"),
        (Mark.Rotate,     "Rotating"),
        (Mark.Doomed,     "To be removed"),
        (Mark.Successor,  "In-order successor"),
        (Mark.Visited,    "Visited (traversal)"),
    };

    public static Color ToColor(Vector4 c, float alpha = 1f)
        => new(
            (int)Math.Clamp(c.X, 0, 255),
            (int)Math.Clamp(c.Y, 0, 255),
            (int)Math.Clamp(c.Z, 0, 255),
            (int)Math.Clamp(c.W * alpha, 0, 255)
        );

    public static Color TextOn(Vector4 fill, float alpha = 1f)
    {
        float lum = 0.299f * fill.X + 0.587f * fill.Y + 0.114f * fill.Z;
        return lum > 140
            ? new Color(22, 26, 38, (int)(255 * alpha))
            : new Color(246, 248, 255, (int)(255 * alpha));
    }
}
