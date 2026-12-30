using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace SkinStudio.Core;

/// <summary>
/// Where the file of HarfBuzz is. Apart from <see cref="HarfBuzz"/>: touching that class already loads the file, so the folder
/// has to be known before.
/// </summary>
internal static class HarfBuzzFile
{
    public static string Folder { get; set; } = AppContext.BaseDirectory;
}

/// <summary>
/// HarfBuzz, that browsers use too: which glyphs write a text in any script, where each one goes, and their outlines.
/// Its file comes with the plugin.
/// </summary>
internal static unsafe class HarfBuzz
{
    private const string Lib = "harfbuzz";

    private static readonly nint drawing;

    static HarfBuzz()
    {
        NativeLibrary.SetDllImportResolver(typeof(HarfBuzz).Assembly, Resolve);
        drawing = hb_draw_funcs_create();
        hb_draw_funcs_set_move_to_func(drawing, &MoveTo, 0, 0);
        hb_draw_funcs_set_line_to_func(drawing, &LineTo, 0, 0);
        hb_draw_funcs_set_quadratic_to_func(drawing, &QuadraticTo, 0, 0);
        hb_draw_funcs_set_cubic_to_func(drawing, &CubicTo, 0, 0);
        hb_draw_funcs_set_close_path_func(drawing, &Close, 0, 0);
        hb_draw_funcs_make_immutable(drawing);
    }

    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? search)
    {
        if (name != Lib)
            return 0;
        var file = OperatingSystem.IsWindows() ? "libHarfBuzzSharp.dll" : "libHarfBuzzSharp.so";
        // By its whole path: a file of the same name elsewhere is never taken for it.
        return NativeLibrary.Load(Path.Combine(HarfBuzzFile.Folder, file));
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GlyphInfo
    {
        public uint Id;
        private readonly uint mask;
        public uint Cluster;
        private readonly uint var1, var2;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GlyphPosition
    {
        public int XAdvance, YAdvance, XOffset, YOffset;
        private readonly uint var;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Feature
    {
        public uint Tag, Value, Start, End;

        public Feature(string tag, bool on) => (Tag, Value, Start, End) = (HarfBuzz.Tag(tag), on ? 1u : 0, 0, uint.MaxValue);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Variation
    {
        public uint Tag;
        public float Value;
    }

    public static uint Tag(string t) => (uint)(t[0] << 24 | t[1] << 16 | t[2] << 8 | t[3]);

    public const int LeftToRight = 4, RightToLeft = 5, TopToBottom = 6;

    [DllImport(Lib)] public static extern nint hb_blob_create(byte* data, uint length, int mode, nint user, nint destroy);
    [DllImport(Lib)] public static extern void hb_blob_destroy(nint blob);
    [DllImport(Lib)] public static extern uint hb_face_count(nint blob);
    [DllImport(Lib)] public static extern nint hb_face_create(nint blob, uint index);
    [DllImport(Lib)] public static extern void hb_face_destroy(nint face);
    [DllImport(Lib)] public static extern uint hb_face_get_upem(nint face);
    [DllImport(Lib)] public static extern uint hb_face_get_glyph_count(nint face);
    [DllImport(Lib)] public static extern nint hb_font_create(nint face);
    [DllImport(Lib)] public static extern void hb_font_destroy(nint font);
    [DllImport(Lib)] public static extern void hb_font_make_immutable(nint font);
    [DllImport(Lib)] public static extern void hb_font_set_variations(nint font, Variation* variations, uint count);
    [DllImport(Lib)] public static extern int hb_font_get_nominal_glyph(nint font, uint character, uint* glyph);
    [DllImport(Lib)] public static extern int hb_font_get_h_extents(nint font, int* extents);
    [DllImport(Lib)] private static extern void hb_font_draw_glyph(nint font, uint glyph, nint funcs, nint data);
    [DllImport(Lib)] public static extern nint hb_buffer_create();
    [DllImport(Lib)] public static extern void hb_buffer_destroy(nint buffer);
    [DllImport(Lib)] public static extern void hb_buffer_add_utf16(nint buffer, char* text, int length, uint from, int count);
    [DllImport(Lib)] public static extern void hb_buffer_set_direction(nint buffer, int direction);
    [DllImport(Lib)] public static extern void hb_buffer_set_script(nint buffer, uint script);
    [DllImport(Lib)] public static extern void hb_buffer_set_language(nint buffer, nint language);
    [DllImport(Lib)] public static extern nint hb_language_from_string(byte* text, int length);
    [DllImport(Lib)] public static extern void hb_shape(nint font, nint buffer, Feature* features, uint count);
    [DllImport(Lib)] public static extern GlyphInfo* hb_buffer_get_glyph_infos(nint buffer, uint* count);
    [DllImport(Lib)] public static extern GlyphPosition* hb_buffer_get_glyph_positions(nint buffer, uint* count);
    [DllImport(Lib)] public static extern nint hb_unicode_funcs_get_default();
    [DllImport(Lib)] public static extern uint hb_unicode_script(nint funcs, uint character);
    [DllImport(Lib)] private static extern nint hb_draw_funcs_create();
    [DllImport(Lib)] private static extern void hb_draw_funcs_make_immutable(nint funcs);
    [DllImport(Lib)] private static extern void hb_draw_funcs_set_move_to_func(nint funcs, delegate* unmanaged[Cdecl]<nint, nint, nint, float, float, nint, void> f, nint user, nint destroy);
    [DllImport(Lib)] private static extern void hb_draw_funcs_set_line_to_func(nint funcs, delegate* unmanaged[Cdecl]<nint, nint, nint, float, float, nint, void> f, nint user, nint destroy);
    [DllImport(Lib)] private static extern void hb_draw_funcs_set_quadratic_to_func(nint funcs, delegate* unmanaged[Cdecl]<nint, nint, nint, float, float, float, float, nint, void> f, nint user, nint destroy);
    [DllImport(Lib)] private static extern void hb_draw_funcs_set_cubic_to_func(nint funcs, delegate* unmanaged[Cdecl]<nint, nint, nint, float, float, float, float, float, float, nint, void> f, nint user, nint destroy);
    [DllImport(Lib)] private static extern void hb_draw_funcs_set_close_path_func(nint funcs, delegate* unmanaged[Cdecl]<nint, nint, nint, nint, void> f, nint user, nint destroy);

    /// <summary>The outline of a glyph, its curves already as short straight lines. In the units of the font, y up.</summary>
    public static List<Vector2[]> Outline(nint font, uint glyph, float unitsPerEm)
    {
        var pen = new Pen { Close = unitsPerEm / 5000 };
        var handle = GCHandle.Alloc(pen);
        try
        {
            hb_font_draw_glyph(font, glyph, drawing, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }
        pen.End();
        return pen.Made;
    }

    private sealed class Pen
    {
        public readonly List<Vector2[]> Made = new();
        public float Close;
        private readonly List<Vector2> figure = new();

        public void End()
        {
            if (figure.Count > 2)
                Made.Add(figure.ToArray());
            figure.Clear();
        }

        public void To(Vector2 p) => figure.Add(p);

        public void Curve(Vector2 c, Vector2 to)
        {
            var from = figure.Count > 0 ? figure[^1] : to;
            var n = Steps((from - 2 * c + to).Length() * 0.25f);
            for (var i = 1; i <= n; i++)
            {
                float t = i / (float)n, u = 1 - t;
                figure.Add(u * u * from + 2 * u * t * c + t * t * to);
            }
        }

        public void Curve(Vector2 c1, Vector2 c2, Vector2 to)
        {
            var from = figure.Count > 0 ? figure[^1] : to;
            var n = Steps(MathF.Max((from - 2 * c1 + c2).Length(), (c1 - 2 * c2 + to).Length()) * 0.75f);
            for (var i = 1; i <= n; i++)
            {
                float t = i / (float)n, u = 1 - t;
                figure.Add(u * u * u * from + 3 * u * u * t * c1 + 3 * u * t * t * c2 + t * t * t * to);
            }
        }

        private int Steps(float off) => float.IsFinite(off) ? Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(off / Close)), 1, 64) : 1;
    }

    private static Pen Of(nint data) => (Pen)GCHandle.FromIntPtr(data).Target!;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void MoveTo(nint f, nint data, nint state, float x, float y, nint user)
    {
        Of(data).End();
        Of(data).To(new(x, y));
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void LineTo(nint f, nint data, nint state, float x, float y, nint user) => Of(data).To(new(x, y));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void QuadraticTo(nint f, nint data, nint state, float cx, float cy, float x, float y, nint user) => Of(data).Curve(new(cx, cy), new(x, y));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void CubicTo(nint f, nint data, nint state, float ax, float ay, float bx, float by, float x, float y, nint user) => Of(data).Curve(new(ax, ay), new(bx, by), new(x, y));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Close(nint f, nint data, nint state, nint user) => Of(data).End();
}
