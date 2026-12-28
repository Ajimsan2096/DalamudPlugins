using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace SkinStudio.Core;

/// <param name="Cluster">Where in the text the first of its characters is.</param>
/// <param name="Offset">From where the line is to where it is drawn, in sizes of the letters; y goes down.</param>
/// <param name="Advance">How far the next one is, along the line.</param>
public readonly record struct TextGlyph(uint Id, int Cluster, Vector2 Offset, float Advance);

public enum GlyphWay { Right, Left, Down }

/// <summary>A font file that is open.</summary>
public sealed unsafe class TextFace
{
    private readonly nint font;
    private readonly float em;
    /// <summary>What the font takes outside .NET, told to its collector so that it doesn't leave closed fonts for later.</summary>
    private readonly long outside;
    private readonly ConcurrentDictionary<uint, List<Vector2[]>> outlines = new();

    /// <summary>From one line to the next, in sizes of the letters.</summary>
    public float LineHeight { get; }

    /// <param name="index">Which one, in a file that holds several.</param>
    /// <param name="weight">For a font that has all weights in one file.</param>
    public TextFace(byte[] file, int index = 0, int weight = 400)
    {
        file = FontFile.Unpacked(file);
        nint blob, face;
        fixed (byte* data = file)
            blob = HarfBuzz.hb_blob_create(data, (uint)file.Length, 0, 0, 0);
        try
        {
            if (index < 0 || index >= HarfBuzz.hb_face_count(blob))
                throw new InvalidDataException("not a font");
            face = HarfBuzz.hb_face_create(blob, (uint)index);
        }
        finally
        {
            HarfBuzz.hb_blob_destroy(blob);
        }
        font = HarfBuzz.hb_font_create(face);
        outside = file.Length;
        GC.AddMemoryPressure(outside);
        em = HarfBuzz.hb_face_get_upem(face);
        var glyphs = HarfBuzz.hb_face_get_glyph_count(face);
        HarfBuzz.hb_face_destroy(face);
        if (em <= 0 || glyphs == 0)
            throw new InvalidDataException("a font without letters");
        var variation = new HarfBuzz.Variation { Tag = HarfBuzz.Tag("wght"), Value = weight };
        HarfBuzz.hb_font_set_variations(font, &variation, 1);
        HarfBuzz.hb_font_make_immutable(font);
        var extents = stackalloc int[12];
        LineHeight = HarfBuzz.hb_font_get_h_extents(font, extents) != 0 ? Math.Clamp((extents[0] - extents[1] + extents[2]) / em, 0.9f, 2.2f) : 1.2f;
    }

    ~TextFace()
    {
        if (font != 0)
            HarfBuzz.hb_font_destroy(font);
        if (outside > 0)
            GC.RemoveMemoryPressure(outside);
    }

    public bool Has(int character)
    {
        uint glyph;
        var has = HarfBuzz.hb_font_get_nominal_glyph(font, (uint)character, &glyph) != 0;
        GC.KeepAlive(this);
        return has;
    }

    /// <summary>Whether it can write a character with all its marks, together or one by one.</summary>
    public bool HasAll(string element) => element.EnumerateRunes().All(r => Shapeless(r.Value) || Has(r.Value)) ||
                                          element.Normalize(NormalizationForm.FormC) is var c && c != element && c.EnumerateRunes().All(r => Shapeless(r.Value) || Has(r.Value)) ||
                                          element.Normalize(NormalizationForm.FormD) is var d && d != element && d.EnumerateRunes().All(r => Shapeless(r.Value) || Has(r.Value));

    /// <summary>Characters that say how others join or look, and have no shape: no font needs them.</summary>
    public static bool Shapeless(int c) => c is < 0x20 or >= 0x7F and < 0xA0 or 0xAD or 0x34F or 0x61C or >= 0x180B and <= 0x180F or >= 0x200B and <= 0x200F or >= 0x2028 and <= 0x202E or
                                           >= 0x2060 and <= 0x206F or >= 0xFE00 and <= 0xFE0F or 0xFEFF or >= 0xE0000 and <= 0xE0FFF;

    /// <summary>The script of a character as a number, or 0 for those that go with any.</summary>
    public static uint Script(int character)
    {
        var s = HarfBuzz.hb_unicode_script(HarfBuzz.hb_unicode_funcs_get_default(), (uint)character);
        return s == Common || s == Inherited || s == Unknown ? 0 : s;
    }

    private static readonly uint Common = HarfBuzz.Tag("Zyyy"), Inherited = HarfBuzz.Tag("Zinh"), Unknown = HarfBuzz.Tag("Zzzz");

    /// <summary>The glyphs of a part of a text, from the left or from the top. What is round it counts for how letters join.</summary>
    public TextGlyph[] Shape(string text, int from, int count, uint script, GlyphWay way, IReadOnlyList<(string Tag, bool On)> features, string language)
    {
        var buffer = HarfBuzz.hb_buffer_create();
        try
        {
            fixed (char* t = text)
                HarfBuzz.hb_buffer_add_utf16(buffer, t, text.Length, (uint)from, count);
            HarfBuzz.hb_buffer_set_direction(buffer, way switch { GlyphWay.Down => HarfBuzz.TopToBottom, GlyphWay.Left => HarfBuzz.RightToLeft, _ => HarfBuzz.LeftToRight });
            HarfBuzz.hb_buffer_set_script(buffer, script == 0 ? Common : script);
            var name = Encoding.ASCII.GetBytes(language);
            fixed (byte* l = name)
                HarfBuzz.hb_buffer_set_language(buffer, HarfBuzz.hb_language_from_string(l, name.Length));
            var asked = features.Select(f => new HarfBuzz.Feature(f.Tag, f.On)).ToArray();
            fixed (HarfBuzz.Feature* f = asked)
                HarfBuzz.hb_shape(font, buffer, f, (uint)asked.Length);
            uint n, m;
            var infos = HarfBuzz.hb_buffer_get_glyph_infos(buffer, &n);
            var places = HarfBuzz.hb_buffer_get_glyph_positions(buffer, &m);
            var made = new TextGlyph[Math.Min(n, m)];
            for (var i = 0; i < made.Length; i++)
                made[i] = new TextGlyph(infos[i].Id, (int)infos[i].Cluster, new Vector2(places[i].XOffset, -places[i].YOffset) / em, (way == GlyphWay.Down ? -places[i].YAdvance : places[i].XAdvance) / em);
            return made;
        }
        finally
        {
            HarfBuzz.hb_buffer_destroy(buffer);
            GC.KeepAlive(this);
        }
    }

    /// <summary>In sizes of the letters, from where the line is; y goes down. Shared: not to be changed.</summary>
    public IReadOnlyList<Vector2[]> Outline(uint glyph)
    {
        var made = outlines.GetOrAdd(glyph, g => HarfBuzz.Outline(font, g, em).Select(o => Array.ConvertAll(o, p => new Vector2(p.X, -p.Y) / em)).ToList());
        GC.KeepAlive(this);
        return made;
    }
}

/// <summary>The font of a text and those that have the characters it doesn't, in the order they are tried.</summary>
public sealed record TextFonts(TextFace Main, IReadOnlyList<TextFace> Others)
{
    /// <summary>The first with the whole of a character and its marks, or null when none has even its letter.</summary>
    internal TextFace? For(string element)
    {
        var letter = Rune.GetRuneAt(element, 0).Value;
        TextFace? nearly = null;
        foreach (var face in Others.Prepend(Main))
        {
            if (face.HasAll(element))
                return face;
            if (nearly == null && face.Has(letter))
                nearly = face;
        }
        return nearly;
    }
}
