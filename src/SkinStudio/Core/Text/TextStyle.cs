using System;
using System.Numerics;

namespace SkinStudio.Core;

public enum FontSource
{
    /// <summary>From Fontsource, downloaded when it is used.</summary>
    Online,
    /// <summary>A file the user added.</summary>
    Mine,
    /// <summary>Installed on this computer.</summary>
    System,
}

public enum TextCase { AsTyped, Upper, Lower, Title, SmallCaps }

public enum TextAlign { Left, Centre, Right, Justify }

public enum TextFlow { Horizontal, VerticalUpright, VerticalMixed }

public enum TextWay { Auto, LeftToRight, RightToLeft }

/// <summary>Which shapes Chinese characters take, when the font has none: the same character is drawn differently in each language.</summary>
public enum HanStyle { Auto, Japanese, Simplified, Traditional, Korean }

public enum TextEdge { Smooth, Crisp, Strong, Hard }

public enum TextDetail { Normal, High, Maximum }

public enum TextWarp
{
    None, Arc, ArcLower, ArcUpper, Arch, Bulge, ShellLower, ShellUpper, Flag, Wave, Fish, Rise, Fisheye, Inflate, Squeeze, Twist, Circle,
}

public enum FillKind { Solid, Linear, Radial, None }

public enum StrokePlace { Outside, Centre, Inside }

public enum BevelKind { Raised, Engraved, Outside }

/// <summary>A font of the library. It names it, and never says where a file is: a project may come from anyone.</summary>
public sealed record FontChoice
{
    public FontSource Source { get; init; } = FontSource.Online;
    /// <summary>The id of the family in Fontsource, the key of the user's file, or the name of the installed family.</summary>
    public string Id { get; init; } = "great-vibes";
    public string Family { get; init; } = "Great Vibes";
    public int Weight { get; init; } = 400;
    public bool Italic { get; init; }
}

public sealed record TextFill
{
    public FillKind Kind { get; init; } = FillKind.Solid;
    public Vector3 Colour { get; init; } = new(0.05f, 0.05f, 0.06f);
    public Vector3 Middle { get; init; } = new(0.8f, 0.2f, 0.45f);
    public Vector3 End { get; init; } = new(0.35f, 0.15f, 0.75f);
    public bool HasMiddle { get; init; }
    public float MiddleAt { get; init; } = 0.5f;
    /// <summary>Degrees: 0 goes from the left to the right, 90 from the top down.</summary>
    public float Angle { get; init; } = 90f;
    /// <summary>1: the gradient takes the whole text.</summary>
    public float Scale { get; init; } = 1f;
    public bool PerLine { get; init; }
    public float Opacity { get; init; } = 1f;
}

public sealed record TextStroke
{
    public bool On { get; init; }
    public float Size { get; init; } = 3f;
    public StrokePlace Place { get; init; } = StrokePlace.Outside;
    public Vector3 Colour { get; init; } = Vector3.One;
    public float Opacity { get; init; } = 1f;
}

public sealed record TextShadow
{
    public bool On { get; init; }
    public Vector3 Colour { get; init; }
    public float Opacity { get; init; } = 0.6f;
    /// <summary>Degrees: where the light comes from. 120 is the upper left.</summary>
    public float Angle { get; init; } = 120f;
    public float Distance { get; init; } = 6f;
    public float Size { get; init; } = 6f;
    public float Spread { get; init; }
}

public sealed record TextGlow
{
    public bool On { get; init; }
    public Vector3 Colour { get; init; } = new(1f, 0.85f, 0.5f);
    public float Opacity { get; init; } = 0.8f;
    public float Size { get; init; } = 12f;
    public float Spread { get; init; }
}

public sealed record TextBevel
{
    public bool On { get; init; }
    public BevelKind Kind { get; init; } = BevelKind.Raised;
    public float Size { get; init; } = 5f;
    public float Depth { get; init; } = 1f;
    public float Soften { get; init; } = 1f;
    public float Angle { get; init; } = 120f;
    public float Altitude { get; init; } = 30f;
    public Vector3 Light { get; init; } = Vector3.One;
    public float LightOpacity { get; init; } = 0.75f;
    public Vector3 Dark { get; init; }
    public float DarkOpacity { get; init; } = 0.6f;
}

/// <summary>Uneven edges and missing ink, as in an old stamp or a healed tattoo.</summary>
public sealed record TextWear
{
    public bool On { get; init; }
    public float Rough { get; init; } = 0.3f;
    public float Missing { get; init; } = 0.3f;
    public float Grain { get; init; } = 0.4f;
    public int Seed { get; init; } = 1;
}

/// <summary>How the text is drawn, without what it says or its font: what a saved style keeps.</summary>
public sealed record TextLook
{
    public TextFill Fill { get; init; } = new();
    public TextStroke Stroke { get; init; } = new();
    public TextStroke Stroke2 { get; init; } = new() { Size = 7f, Colour = Vector3.Zero };
    public TextShadow Shadow { get; init; } = new();
    public TextShadow InnerShadow { get; init; } = new() { Distance = 3f, Size = 4f };
    public TextGlow Glow { get; init; } = new();
    public TextGlow InnerGlow { get; init; } = new() { Size = 5f };
    public TextBevel Bevel { get; init; } = new();
    public TextWear Wear { get; init; } = new();
}

/// <summary>A look the user keeps for other texts.</summary>
public sealed record SavedTextLook(string Name, TextLook Look);

/// <summary>
/// All there is to a text layer. It never changes: an edit puts another in its place, so undoing brings the old one back and
/// a text can be drawn in the background. Sizes are hundredths of the size of the letters (their em).
/// </summary>
public sealed record TextStyle
{
    public const int MaxLength = 2000;

    public string Text { get; init; } = string.Empty;
    public FontChoice Font { get; init; } = new();

    public TextCase Case { get; init; } = TextCase.AsTyped;
    /// <summary>Extra space between letters.</summary>
    public float Tracking { get; init; }
    public float WordSpace { get; init; }
    /// <summary>From one line to the next, as a share of the size of the letters. 0: what the font says.</summary>
    public float Leading { get; init; }
    public float WidthScale { get; init; } = 1f;
    /// <summary>Makes the letters fatter or thinner than the font has them.</summary>
    public float Embolden { get; init; }
    /// <summary>Degrees the letters lean, whether the font has an italic or not.</summary>
    public float Slant { get; init; }
    public bool Underline { get; init; }
    public bool Strike { get; init; }
    public bool Kerning { get; init; } = true;
    public bool Ligatures { get; init; } = true;
    public bool FancyLigatures { get; init; }
    public bool Swashes { get; init; }
    public bool Alternates { get; init; }
    public bool OldNumerals { get; init; }
    /// <summary>One of the font's stylistic sets, 1 to 20. 0: none.</summary>
    public int StyleSet { get; init; }
    public HanStyle Han { get; init; } = HanStyle.Auto;

    public TextAlign Align { get; init; } = TextAlign.Centre;
    public TextFlow Flow { get; init; } = TextFlow.Horizontal;
    public TextWay Way { get; init; } = TextWay.Auto;
    /// <summary>Longest line, in sizes of the letters. 0: lines end only where the user ends them.</summary>
    public float WrapAt { get; init; }

    public TextWarp Warp { get; init; } = TextWarp.None;
    public float WarpBend { get; init; } = 0.5f;
    public float WarpAcross { get; init; }
    public float WarpDown { get; init; }
    /// <summary>Letters turn with the warp but keep their shape.</summary>
    public bool RigidLetters { get; init; }

    public TextLook Look { get; init; } = new();

    public TextEdge Edge { get; init; } = TextEdge.Smooth;
    public TextDetail Detail { get; init; } = TextDetail.High;

    /// <summary>The longest side of the picture of this text.</summary>
    [Newtonsoft.Json.JsonIgnore]
    public int Side => Detail switch { TextDetail.Normal => 1024, TextDetail.High => 2048, _ => 4096 };

    /// <summary>
    /// The same with every value inside what the drawing can take. A project may come from anyone, and be damaged.
    /// </summary>
    public TextStyle Repaired()
    {
        var l = Look ?? new();
        var f = Font ?? new();
        var clean = (Text ?? string.Empty).ReplaceLineEndings("\n").Replace("\0", string.Empty);
        if (clean.Length > MaxLength)
            clean = clean[..(char.IsHighSurrogate(clean[MaxLength - 1]) ? MaxLength - 1 : MaxLength)];
        return this with
        {
            Text = clean,
            Font = f with { Source = Known(f.Source), Id = Short(f.Id), Family = Short(f.Family), Weight = Math.Clamp(f.Weight, 1, 1000) },
            Case = Known(Case), Tracking = In(Tracking, -30, 300), WordSpace = In(WordSpace, -30, 300), Leading = In(Leading, 0, 5), WidthScale = In(WidthScale, 0.2f, 4, 1),
            Embolden = In(Embolden, -6, 12), Slant = In(Slant, -45, 45), StyleSet = Math.Clamp(StyleSet, 0, 20), Han = Known(Han),
            Align = Known(Align), Flow = Known(Flow), Way = Known(Way), WrapAt = In(WrapAt, 0, 100),
            Warp = Known(Warp), WarpBend = In(WarpBend, -1, 1), WarpAcross = In(WarpAcross, -1, 1), WarpDown = In(WarpDown, -1, 1),
            Edge = Known(Edge), Detail = Known(Detail),
            Look = l.Repaired(),
        };
    }

    private static string Short(string? s) => s is not { Length: > 200 } ? s ?? string.Empty : s[..200];

    internal static T Known<T>(T value) where T : struct, Enum => Enum.IsDefined(value) ? value : default;

    internal static float In(float v, float min, float max, float normal = 0) => float.IsFinite(v) ? Math.Clamp(v, min, max) : normal;

    internal static Vector3 Colour(Vector3 v) => new(In(v.X, 0, 1), In(v.Y, 0, 1), In(v.Z, 0, 1));
}

public static class TextLooks
{
    public static TextLook Repaired(this TextLook look)
    {
        static float In(float v, float min, float max) => TextStyle.In(v, min, max, Math.Max(min, 0));
        static TextStroke Line(TextStroke? s) => (s ??= new()) with { Size = In(s.Size, 0, 40), Place = TextStyle.Known(s.Place), Colour = TextStyle.Colour(s.Colour), Opacity = In(s.Opacity, 0, 1) };
        static TextShadow Dark(TextShadow? s) => (s ??= new()) with
        {
            Colour = TextStyle.Colour(s.Colour), Opacity = In(s.Opacity, 0, 1), Angle = In(s.Angle, -360, 360), Distance = In(s.Distance, 0, 100), Size = In(s.Size, 0, 80), Spread = In(s.Spread, 0, 1),
        };
        static TextGlow Bright(TextGlow? s) => (s ??= new()) with { Colour = TextStyle.Colour(s.Colour), Opacity = In(s.Opacity, 0, 1), Size = In(s.Size, 0, 80), Spread = In(s.Spread, 0, 1) };
        var f = look.Fill ?? new();
        var b = look.Bevel ?? new();
        var w = look.Wear ?? new();
        return new TextLook
        {
            Fill = f with
            {
                Kind = TextStyle.Known(f.Kind), Colour = TextStyle.Colour(f.Colour), Middle = TextStyle.Colour(f.Middle), End = TextStyle.Colour(f.End),
                MiddleAt = In(f.MiddleAt, 0.02f, 0.98f), Angle = In(f.Angle, -360, 360), Scale = In(f.Scale, 0.1f, 5), Opacity = In(f.Opacity, 0, 1),
            },
            Stroke = Line(look.Stroke), Stroke2 = Line(look.Stroke2), Shadow = Dark(look.Shadow), InnerShadow = Dark(look.InnerShadow), Glow = Bright(look.Glow), InnerGlow = Bright(look.InnerGlow),
            Bevel = b with
            {
                Kind = TextStyle.Known(b.Kind), Size = In(b.Size, 0.1f, 40), Depth = In(b.Depth, 0, 5), Soften = In(b.Soften, 0, 20), Angle = In(b.Angle, -360, 360), Altitude = In(b.Altitude, 0, 90),
                Light = TextStyle.Colour(b.Light), LightOpacity = In(b.LightOpacity, 0, 1), Dark = TextStyle.Colour(b.Dark), DarkOpacity = In(b.DarkOpacity, 0, 1),
            },
            Wear = w with { Rough = In(w.Rough, 0, 1), Missing = In(w.Missing, 0, 1), Grain = In(w.Grain, 0, 1) },
        };
    }

    /// <summary>For relief and shine, where only light and dark count: white letters, and no shadows or glows round them.</summary>
    public static TextLook AsHeight(this TextLook look) => look with
    {
        Fill = look.Fill.Kind is FillKind.Solid or FillKind.None ? look.Fill with { Colour = Vector3.One } : look.Fill,
        Stroke = look.Stroke with { Colour = Vector3.One },
        Stroke2 = look.Stroke2 with { Colour = Vector3.One },
        Shadow = look.Shadow with { On = false },
        InnerShadow = look.InnerShadow with { On = false },
        Glow = look.Glow with { On = false },
        InnerGlow = look.InnerGlow with { On = false },
        Bevel = look.Bevel with { On = false },
    };
}
