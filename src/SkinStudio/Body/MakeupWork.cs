using System;
using System.Collections.Generic;
using System.Linq;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;

namespace SkinStudio.Body;

/// <summary>What the make-up is compared with to tell it from the skin.</summary>
public enum MakeupCompare
{
    Auto,
    Game,
    Worn,
    File,
}

public enum MakeupTexture
{
    Auto,
    WholeFace,
    OnlyMakeup,
}

public sealed record MakeupChoices
{
    public MakeupCompare Compare { get; init; } = MakeupCompare.Auto;
    public MakeupTexture Texture { get; init; } = MakeupTexture.Auto;
    public float Threshold { get; init; } = MakeupExtract.DefaultThreshold;
    public bool MatchTone { get; init; } = true;
    public bool ByParts { get; init; } = true;
    public bool Bare { get; init; }
    public bool Shine { get; init; } = true;
    public bool Relief { get; init; } = true;
    /// <summary>Keep the whole face of the picture as one layer, skin included, instead of taking the make-up out of it.</summary>
    public bool Whole { get; init; }
    /// <summary>The opacity each part gets at the start; only the preview uses them here.</summary>
    public float EyesStrength { get; init; } = 1f;
    public float LipsStrength { get; init; } = 1f;
    public float RestStrength { get; init; } = 1f;

    public float Strength(MakeupPart part) => part switch
    {
        MakeupPart.Eyes => EyesStrength,
        MakeupPart.Lips => LipsStrength,
        MakeupPart.Rest or MakeupPart.Face => RestStrength,
        _ => 1f,
    };
}

/// <summary>The pictures of a make-up as they were read.</summary>
public sealed class MakeupPictures
{
    public required RgbaImage Colour { get; init; }
    public RgbaImage? Shine { get; init; }
    public RgbaImage? Relief { get; init; }
    /// <summary>A face without the make-up, chosen by the user.</summary>
    public RgbaImage? Bare { get; init; }
    public bool FacePaint { get; init; }
    /// <summary>A texture of the game's own kind: it covers the whole face, whatever its alpha says.</summary>
    public bool Texture { get; init; }
    /// <summary>The pictures have a half for each side of the face already.</summary>
    public bool Split { get; init; }
}

public sealed record MakeupLayer(MakeupPart Part, RgbaImage Image, MaskChannel Channel = MaskChannel.Red);

/// <summary>A make-up laid out on the texture of the face that is worn, ready to be compared and turned into layers.</summary>
public sealed class MakeupWork
{
    public const float SameShare = 0.002f, MaxApart = 8f;
    private const int PreviewSide = 768;
    private const float ShineThreshold = 4f, ReliefThreshold = 3f;

    private readonly SkinGroup face;
    private readonly FaceMap map;
    private readonly RgbaImage made;
    private readonly RgbaImage? game, worn, file, shine, relief, gameMask, gameNormal;

    /// <summary>The picture looks like make-up alone, with a clear background.</summary>
    public bool Overlay { get; }
    /// <summary>The face that is worn has this make-up in its texture already.</summary>
    public bool Wearing { get; }
    /// <summary>
    /// How far the skin of the picture is from the face it is compared with, once in the same tone. Above
    /// <see cref="MaxApart"/> it was made for another kind of face, like the ones from before Dawntrail.
    /// </summary>
    public float Apart(MakeupChoices c)
    {
        if (TakenAsOverlay(c))
            return 0;
        var from = small ??= Shrink(made);
        return MakeupExtract.Difference(BareFace(c, from), from, map.Cover, FaceMap.Side);
    }

    public bool HasGame => game != null;
    public bool HasFile => file != null;
    public bool HasShine => shine != null && gameMask != null && face.Mask != null;
    public bool HasRelief => relief != null && gameNormal != null && face.Normal != null;
    public bool HasParts => map.HasEyes || map.HasLips;
    public (int Width, int Height) Size => (made.Width, made.Height);

    public MakeupWork(SkinGroup face, FaceMap map, CharacterColors? colors, GameFace? original, MakeupPictures pictures)
    {
        this.face = face;
        this.map = map;
        worn = face.Diffuse?.Image;
        game = Canvas(original?.Diffuse.Value, false);
        file = Canvas(pictures.Bare, pictures.Split && pictures.Bare is { } b && b.Width == pictures.Colour.Width && b.Height == pictures.Colour.Height);
        if (pictures.FacePaint)
        {
            var (w, h) = worn != null ? WorkSize.For(worn.Width, worn.Height, TextureSize.Sharp) : (2048, 2048);
            while (Math.Max(w, h) > (face.SidesSplit ? 4096 : 2048))
                (w, h) = (w / 2, h / 2);
            made = FaceMap.FromFacePaint(face, pictures.Colour, colors, w, h) ?? throw new InvalidOperationException("this face has no place for face paint");
            Overlay = true;
            return;
        }
        made = Canvas(pictures.Texture ? Opaque(pictures.Colour) : pictures.Colour, pictures.Split)!;
        shine = Canvas(pictures.Shine, pictures.Split);
        relief = Canvas(pictures.Relief, pictures.Split);
        gameMask = shine == null ? null : Canvas(original?.Mask.Value, false);
        gameNormal = relief == null ? null : Canvas(original?.Normal.Value, false);
        Overlay = !pictures.Texture && MakeupExtract.IsOverlay(made, file ?? game ?? worn, map.Cover, FaceMap.Side);
        Wearing = Same(worn, made, 3);
        if (Same(face.Mask?.Image, shine, 3))
            shine = null;
        if (Same(face.Normal?.Image, relief, 2))
            relief = null;
    }

    private bool Same(RgbaImage? a, RgbaImage? b, int channels) =>
        a != null && b != null && MakeupExtract.Changed(a, b, map.Cover, FaceMap.Side, channels) < SameShare;

    /// <summary>A texture in the layout of the face that is worn: repeated for each side when they are apart, at a size that can be painted on.</summary>
    private RgbaImage? Canvas(RgbaImage? img, bool split)
    {
        if (img == null)
            return null;
        if (split && !face.SidesSplit)
        {
            img = LeftHalf(img);
            split = false;
        }
        var twice = face.SidesSplit && !split;
        var maxWidth = twice ? PaintCanvas.MaxSide / 2 : PaintCanvas.MaxSide;
        int w = img.Width, h = img.Height;
        while (w > maxWidth || h > PaintCanvas.MaxSide)
            (w, h) = (Math.Max(1, w / 2), Math.Max(1, h / 2));
        img = MakeupExtract.Fit(img, w, h);
        return twice ? FaceSides.TwiceSideBySide(img) : img;
    }

    private static RgbaImage LeftHalf(RgbaImage src)
    {
        var w = Math.Max(1, src.Width / 2);
        var px = new byte[w * src.Height * 4];
        for (var y = 0; y < src.Height; y++)
            src.Pixels.AsSpan(y * src.Width * 4, w * 4).CopyTo(px.AsSpan(y * w * 4));
        return new RgbaImage { Width = w, Height = src.Height, Pixels = px };
    }

    public bool TakenAsOverlay(MakeupChoices c) => c.Texture switch
    {
        MakeupTexture.OnlyMakeup => true,
        MakeupTexture.WholeFace => false,
        _ => Overlay,
    };

    private MakeupCompare? auto;

    /// <summary>
    /// The face the make-up is compared with. On its own it is the game's, unless that one has another skin and the one
    /// that is worn has the same skin without this make-up.
    /// </summary>
    public MakeupCompare ComparedWith(MakeupChoices c)
    {
        if (c.Compare == MakeupCompare.File && file != null || c.Compare == MakeupCompare.Worn && worn != null || c.Compare == MakeupCompare.Game && game != null)
            return c.Compare;
        return auto ??= file != null ? MakeupCompare.File
            : game == null ? MakeupCompare.Worn
            : worn != null && !Wearing && MakeupExtract.Difference(game, made, map.Cover, FaceMap.Side) > 6 &&
              MakeupExtract.Difference(worn, made, map.Cover, FaceMap.Side) <= 2 ? MakeupCompare.Worn : MakeupCompare.Game;
    }

    private RgbaImage BareFace(MakeupChoices c, RgbaImage from)
    {
        var bare = ComparedWith(c) switch
        {
            MakeupCompare.File => file!,
            MakeupCompare.Game => game!,
            _ => worn ?? from,
        };
        return c.MatchTone && !TakenAsOverlay(c) ? MakeupExtract.MatchTone(bare, from, map.Cover, FaceMap.Side) : bare;
    }

    /// <summary>Where a whole face is cut out, the bare one is behind it.</summary>
    private RgbaImage Colour(MakeupChoices c, RgbaImage from, RgbaImage bare) =>
        TakenAsOverlay(c) ? from : MakeupExtract.Colour(MakeupExtract.Over(from, bare), bare, c.Threshold);

    private RgbaImage? small;

    /// <summary>The last preview had no make-up in it.</summary>
    public bool Empty { get; private set; }

    /// <summary>A small picture of the result: the make-up alone on grey, or on the face.</summary>
    public RgbaImage Preview(MakeupChoices c, bool alone)
    {
        var from = small ??= Shrink(made);
        var whole = KeepsWhole(c);
        var bare = BareFace(c, from);
        var colour = whole ? Opaque(from) : Colour(c, from, bare);
        Empty = !MakeupExtract.Covers(colour, map.Cover, FaceMap.Side);
        var parts = whole ? new List<MakeupLayer> { new(MakeupPart.Face, colour) } : Parts(colour, c);
        var shown = alone ? Squares(colour.Width, colour.Height) : c.Bare && !whole || worn == null ? bare : worn;
        foreach (var part in parts)
            shown = MakeupExtract.Over(Faded(part.Image, c.Strength(part.Part)), shown);
        return parts.Count > 0 ? shown : MakeupExtract.Fit(shown, colour.Width, colour.Height);
    }

    public bool KeepsWhole(MakeupChoices c) => c.Whole && !TakenAsOverlay(c);

    private static RgbaImage Faded(RgbaImage img, float strength)
    {
        if (strength >= 1)
            return img;
        var px = (byte[])img.Pixels.Clone();
        for (var i = 3; i < px.Length; i += 4)
            px[i] = (byte)(px[i] * Math.Clamp(strength, 0f, 1f) + 0.5f);
        return new RgbaImage { Width = img.Width, Height = img.Height, Pixels = px };
    }

    /// <summary>The make-up as one layer, or one for the eyes, one for the lips and one for the rest, without the empty ones.</summary>
    private List<MakeupLayer> Parts(RgbaImage colour, MakeupChoices c)
    {
        if (!MakeupExtract.Covers(colour, map.Cover, FaceMap.Side))
            return new();
        if (!c.ByParts || !HasParts)
            return new() { new(MakeupPart.Rest, colour) };
        var pieces = MakeupExtract.Split(colour, new Func<float, float, float>[] { map.Eyes, map.Lips, (u, v) => 1 - map.Eyes(u, v) - map.Lips(u, v) });
        var parts = new[] { MakeupPart.Eyes, MakeupPart.Lips, MakeupPart.Rest }.Zip(pieces, (part, img) => new MakeupLayer(part, img))
                                                                               .Where(p => MakeupExtract.Covers(p.Image, map.Cover, FaceMap.Side)).ToList();
        return parts.Count > 1 ? parts : new() { new(parts.Count == 1 ? parts[0].Part : MakeupPart.Rest, colour) };
    }

    private static RgbaImage Shrink(RgbaImage img)
    {
        int w = img.Width, h = img.Height;
        while (Math.Max(w, h) > PreviewSide)
            (w, h) = (Math.Max(1, w / 2), Math.Max(1, h / 2));
        return MakeupExtract.Fit(img, w, h);
    }

    private static RgbaImage Squares(int w, int h)
    {
        var px = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++)
        {
            px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = (byte)((i % w / 16 + i / w / 16) % 2 == 0 ? 150 : 125);
            px[i * 4 + 3] = 255;
        }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    /// <summary>The layers of the make-up, from the bottom to the top. Empty when no make-up is left.</summary>
    public List<MakeupLayer> Layers(MakeupChoices c)
    {
        var result = new List<MakeupLayer>();
        if (KeepsWhole(c))
            result.Add(new MakeupLayer(MakeupPart.Face, Opaque(made)));
        else
        {
            var bare = BareFace(c, made);
            var colour = Colour(c, made, bare);
            if (ReferenceEquals(colour, made))
                colour = new RgbaImage { Width = made.Width, Height = made.Height, Pixels = (byte[])made.Pixels.Clone() };
            result = Parts(colour, c);
            if (c.Bare && (result.Count > 0 || Wearing))
                result.Insert(0, new MakeupLayer(MakeupPart.Bare, Opaque(bare)));
        }
        if (c.Shine && HasShine)
            foreach (var channel in new[] { MaskChannel.Red, MaskChannel.Green, MaskChannel.Blue })
                if (MakeupExtract.Channel(shine!, gameMask!, channel, ShineThreshold, map.Cover, FaceMap.Side) is { } picture)
                    result.Add(new MakeupLayer(MakeupPart.Shine, picture, channel));
        if (c.Relief && HasRelief && MakeupExtract.Relief(relief!, gameNormal!, ReliefThreshold, map.Cover, FaceMap.Side) is { } bumps)
            result.Add(new MakeupLayer(MakeupPart.Relief, bumps));
        return result;
    }

    private static RgbaImage Opaque(RgbaImage img)
    {
        var px = (byte[])img.Pixels.Clone();
        for (var i = 3; i < px.Length; i += 4)
            px[i] = 255;
        return new RgbaImage { Width = img.Width, Height = img.Height, Pixels = px };
    }
}
