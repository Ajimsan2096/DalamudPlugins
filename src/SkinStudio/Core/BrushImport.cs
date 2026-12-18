using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Formats;

namespace SkinStudio.Core;

/// <summary>
/// Turns brush files of painting programs into picture tips (<see cref="BrushStamp"/>): plain pictures (PNG, JPG…,
/// also ZBrush alphas), Photoshop brushes (.abr, their sampled tips), Procreate brushes (.brushset, .brush: the shape
/// and its main settings), Clip Studio brushes (.sut: the picture each tip keeps for its icon), and .zip files holding any of these.
/// </summary>
/// <summary>Why something in a brush file was left out (the window words it).</summary>
public enum BrushProblemKind
{
    /// <summary>The file could not be read (<see cref="BrushProblem.Detail"/> says why).</summary>
    Unreadable,
    /// <summary>A Clip Studio brush (.sut) with no picture tip found in it.</summary>
    ClipStudio,
    /// <summary>An archive (zip, RAR, 7z) that could not be opened: damaged or with a password.</summary>
    Archive,
    /// <summary>A Photoshop brush file of a version that is not read (<see cref="BrushProblem.Detail"/>: the version).</summary>
    AbrVersion,
    /// <summary>A Photoshop brush file with no sampled (picture) brush.</summary>
    AbrNoPictures,
    /// <summary>Procreate brushes using its built-in shapes (<see cref="BrushProblem.Detail"/>: how many).</summary>
    ProcreateBuiltIn,
}

/// <summary>Something in a brush file that was left out.</summary>
public readonly record struct BrushProblem(BrushProblemKind Kind, string File, string Detail = "");

public static class BrushImport
{
    /// <summary>Opens a picture file's bytes (PNG, JPG…; in the plugin, Dalamud's decoder).</summary>
    public delegate Task<RgbaImage> Decoder(byte[] bytes);

    public static readonly string[] PictureExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".tga", ".webp", ".tif", ".tiff" };
    /// <summary>Archives opened to find the brushes inside (also nested in one another).</summary>
    public static readonly string[] ArchiveExtensions = { ".zip", ".rar", ".7z" };
    public static readonly string[] Extensions = PictureExtensions.Concat(new[] { ".abr", ".brushset", ".brush", ".sut" }).Concat(ArchiveExtensions).ToArray();

    /// <summary>
    /// The tips in one file. What could not be read is named in <paramref name="problems"/>. Each tip's
    /// <see cref="BrushStamp.Pack"/> is <paramref name="pack"/>, or the file's name.
    /// </summary>
    public static async Task<List<BrushStamp>> FromFile(string name, byte[] data, Decoder decode, List<BrushProblem> problems, int depth = 0, string? pack = null)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();
        // An archive saved without its extension (or under another one) is told by its first bytes.
        if (!Extensions.Contains(ext) && Sniff(data) is { } sniffed)
            ext = sniffed;
        var label = Path.GetFileNameWithoutExtension(name);
        var result = new List<BrushStamp>();
        try
        {
            switch (ext)
            {
                case ".abr":
                    result.AddRange(Abr(data, label, problems));
                    break;
                case ".brushset":
                case ".brush":
                    result.AddRange(await Procreate(data, label, decode, problems));
                    break;
                case ".sut":
                    result.AddRange(await ClipStudio(data, label, decode, problems, Path.GetFileName(name)));
                    break;
                case ".zip" or ".rar" or ".7z" when depth < 4:
                    result.AddRange(await Archive(name, data, decode, problems, depth));
                    break;
                default:
                    if (PictureExtensions.Contains(ext) && FromPicture(await decode(data), label) is { } tip)
                        result.Add(tip);
                    break;
            }
        }
        catch (Exception ex)
        {
            problems.Add(new BrushProblem(ArchiveExtensions.Contains(ext) ? BrushProblemKind.Archive : BrushProblemKind.Unreadable, Path.GetFileName(name), ex.Message));
        }
        foreach (var t in result)
        {
            if (t.Source.Length == 0)
                t.Source = Path.GetFileName(name);
            if (depth == 0)
                t.Pack = pack ?? PackName(label);
        }
        return result;
    }

    /// <summary>A pack's name from a file name: underscores as spaces, no upload prefix (8 hex digits and a dash).</summary>
    public static string PackName(string label)
    {
        if (label.Length > 9 && label[8] == '-' && label[..8].All(Uri.IsHexDigit))
            label = label[9..];
        return label.Replace('_', ' ').Trim();
    }

    /// <summary>The archive kind of a file by its first bytes (zip, RAR, 7z), or null.</summary>
    private static string? Sniff(byte[] d)
    {
        if (d.Length > 4 && d[0] == (byte)'P' && d[1] == (byte)'K' && d[2] == 3 && d[3] == 4)
            return ".zip";
        if (d.Length > 6 && d[0] == (byte)'R' && d[1] == (byte)'a' && d[2] == (byte)'r' && d[3] == (byte)'!')
            return ".rar";
        if (d.Length > 6 && d[0] == (byte)'7' && d[1] == (byte)'z' && d[2] == 0xBC && d[3] == 0xAF)
            return ".7z";
        return null;
    }

    /// <summary>The brushes in a zip, RAR or 7z file (and in archives inside it); a zip of Procreate brushes is one set.</summary>
    private static async Task<List<BrushStamp>> Archive(string name, byte[] data, Decoder decode, List<BrushProblem> problems, int depth)
    {
        var result = new List<BrushStamp>();
        var label = Path.GetFileNameWithoutExtension(name);
        // A zip of Procreate brushes saved under another name.
        if (Sniff(data) == ".zip")
        {
            using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
            if (zip.Entries.Any(e => e.FullName.EndsWith("Brush.archive", StringComparison.OrdinalIgnoreCase)))
                return await Procreate(data, label, decode, problems);
        }
        var files = new List<(string Key, byte[] Data)>();
        using (var archive = SharpCompress.Archives.ArchiveFactory.OpenArchive(new MemoryStream(data)))
        {
            foreach (var e in archive.Entries)
            {
                if (e.IsDirectory || e.Key is not { } key || key.Contains("__MACOSX", StringComparison.Ordinal) ||
                    Path.GetFileName(key).StartsWith("._", StringComparison.Ordinal))
                    continue;
                var ext = Path.GetExtension(key).ToLowerInvariant();
                // Files with no extension may still be archives (told by their bytes); anything else is not a brush.
                if (!Extensions.Contains(ext) && ext.Length > 0)
                    continue;
                using var s = e.OpenEntryStream();
                using var m = new MemoryStream();
                s.CopyTo(m);
                files.Add((key, m.ToArray()));
            }
        }
        // Brush files first (a pack's preview pictures next to its brushes are usually not brushes).
        var hasBrushes = files.Any(f => !PictureExtensions.Contains(Path.GetExtension(f.Key).ToLowerInvariant()));
        foreach (var (key, bytes) in files)
        {
            var ext = Path.GetExtension(key).ToLowerInvariant();
            if (hasBrushes && PictureExtensions.Contains(ext) && IsPreviewPicture(key))
                continue;
            if (ext.Length == 0 && Sniff(bytes) == null)
                continue;
            result.AddRange(await FromFile(Path.GetFileName(key), bytes, decode, problems, depth + 1));
        }
        return result;
    }

    /// <summary>A picture that shows a pack rather than being a tip (thumbnail.png, preview.jpg, cover…).</summary>
    private static bool IsPreviewPicture(string key)
    {
        var n = Path.GetFileNameWithoutExtension(key).ToLowerInvariant();
        return n.Contains("thumbnail") || n.Contains("preview") || n.Contains("cover") || n.Contains("readme") || n.Contains("example") || n.Contains("sample");
    }

    private static byte[] ReadAll(ZipArchiveEntry e)
    {
        using var s = e.Open();
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    // ------------------------------------------------------------------ Clip Studio

    private static readonly byte[] SutThumbnail = System.Text.Encoding.ASCII.GetBytes("thumbnail/thumbnail.png\0");

    /// <summary>
    /// Clip Studio brushes (.sut) are SQLite databases; each picture tip is a small tar archive in a blob, and that
    /// archive keeps, next to the tip in Clip Studio's own layer format, a PNG of it (up to ~300 px). That PNG is
    /// read: the blob is followed through the database's overflow pages, with no SQLite library.
    /// </summary>
    public static async Task<List<BrushStamp>> ClipStudio(byte[] d, string label, Decoder decode, List<BrushProblem>? problems = null, string file = "")
    {
        var result = new List<BrushStamp>();
        if (d.Length < 100 || System.Text.Encoding.ASCII.GetString(d, 0, 15) != "SQLite format 3")
        {
            problems?.Add(new BrushProblem(BrushProblemKind.ClipStudio, file));
            return result;
        }
        var pageSize = U16(d, 16) == 1 ? 65536 : U16(d, 16);
        var usable = pageSize - d[20];
        if (pageSize < 512)
            return result;
        var seen = new HashSet<string>();
        for (var at = d.AsSpan().IndexOf(SutThumbnail); at >= 0;)
        {
            var png = SutEntry(d, at, pageSize, usable);
            if (png != null && seen.Add(Convert.ToBase64String(System.Security.Cryptography.SHA1.HashData(png))))
            {
                try
                {
                    if (FromPicture(await decode(png), result.Count == 0 ? label : $"{label} {result.Count + 1}") is { } tip)
                        result.Add(tip);
                }
                catch
                {
                    // A damaged or stale copy: the next one is tried.
                }
            }
            var next = d.AsSpan(at + 1).IndexOf(SutThumbnail);
            at = next < 0 ? -1 : at + 1 + next;
        }
        if (result.Count > 1)
            result[0].Name = $"{label} 1";
        if (result.Count == 0)
            problems?.Add(new BrushProblem(BrushProblemKind.ClipStudio, file));
        return result;
    }

    /// <summary>The bytes of the tar entry whose header starts at <paramref name="at"/>, read across overflow pages.</summary>
    private static byte[]? SutEntry(byte[] d, int at, int pageSize, int usable)
    {
        var page = at / pageSize;
        var pos = at;
        // Only entries kept in overflow pages (a 4-byte link to the next page, then the data) are followed.
        if (pos - page * pageSize < 4 || pos - page * pageSize >= usable)
            return null;
        var header = new byte[512];
        if (!Follow(d, ref page, ref pos, pageSize, usable, header))
            return null;
        var octal = System.Text.Encoding.ASCII.GetString(header, 124, 12).Trim('\0', ' ');
        long size;
        try
        {
            size = Convert.ToInt64(octal, 8);
        }
        catch
        {
            return null;
        }
        if (size <= 8 || size > 16 << 20)
            return null;
        var body = new byte[size];
        return Follow(d, ref page, ref pos, pageSize, usable, body) && body[0] == 0x89 && body[1] == (byte)'P' ? body : null;
    }

    private static bool Follow(byte[] d, ref int page, ref int pos, int pageSize, int usable, byte[] into)
    {
        var done = 0;
        var guard = 0;
        while (done < into.Length)
        {
            var end = page * pageSize + usable;
            if (pos >= end)
            {
                var next = (int)U32(d, page * pageSize);
                if (next <= 0 || (long)next * pageSize > d.Length || ++guard > 1 << 20)
                    return false;
                page = next - 1;
                pos = page * pageSize + 4;
                end = page * pageSize + usable;
            }
            var take = Math.Min(into.Length - done, end - pos);
            if (pos + take > d.Length)
                return false;
            Buffer.BlockCopy(d, pos, into, done, take);
            done += take;
            pos += take;
        }
        return true;
    }

    // ------------------------------------------------------------------ pictures

    /// <summary>
    /// A tip from a picture: a transparent picture paints where it is opaque; an opaque one paints its dark parts on a
    /// light background, or its light parts on a dark one (told by its border). Trimmed to what it paints and shrunk to
    /// <see cref="BrushStamp.MaxSide"/>. Null when it paints nothing.
    /// </summary>
    public static BrushStamp? FromPicture(RgbaImage img, string name)
    {
        int w = img.Width, h = img.Height;
        var p = img.Pixels;
        var n = w * h;
        if (n == 0)
            return null;
        var see = 0;
        for (var i = 0; i < n; i++)
            if (p[i * 4 + 3] < 250)
                see++;
        var alpha = new byte[n];
        if (see > n / 100)
        {
            for (var i = 0; i < n; i++)
                alpha[i] = p[i * 4 + 3];
        }
        else
        {
            var invert = BorderLightness(img) > 0.5f;
            for (var i = 0; i < n; i++)
            {
                var l = (byte)Math.Clamp((int)MathF.Round(0.2126f * p[i * 4] + 0.7152f * p[i * 4 + 1] + 0.0722f * p[i * 4 + 2]), 0, 255);
                alpha[i] = invert ? (byte)(255 - l) : l;
            }
        }
        return Finish(alpha, w, h, name);
    }

    private static float BorderLightness(RgbaImage img)
    {
        int w = img.Width, h = img.Height;
        double sum = 0;
        var count = 0;
        void Add(int x, int y)
        {
            var o = (y * w + x) * 4;
            sum += (0.2126 * img.Pixels[o] + 0.7152 * img.Pixels[o + 1] + 0.0722 * img.Pixels[o + 2]) / 255.0;
            count++;
        }
        for (var x = 0; x < w; x++)
        {
            Add(x, 0);
            Add(x, h - 1);
        }
        for (var y = 0; y < h; y++)
        {
            Add(0, y);
            Add(w - 1, y);
        }
        return (float)(sum / Math.Max(1, count));
    }

    /// <summary>A tip from its coverage: trimmed to what paints (with a pixel of margin) and shrunk to fit.</summary>
    public static BrushStamp? Finish(byte[] alpha, int w, int h, string name)
    {
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (alpha[y * w + x] > 2)
                {
                    x0 = Math.Min(x0, x);
                    x1 = Math.Max(x1, x);
                    y0 = Math.Min(y0, y);
                    y1 = Math.Max(y1, y);
                }
        if (x1 < 0)
            return null;
        x0 = Math.Max(0, x0 - 1);
        y0 = Math.Max(0, y0 - 1);
        x1 = Math.Min(w - 1, x1 + 1);
        y1 = Math.Min(h - 1, y1 + 1);
        int cw = x1 - x0 + 1, ch = y1 - y0 + 1;
        var cut = new byte[cw * ch];
        for (var y = 0; y < ch; y++)
            Buffer.BlockCopy(alpha, (y + y0) * w + x0, cut, y * cw, cw);
        while (cw > BrushStamp.MaxSide || ch > BrushStamp.MaxSide)
            (cut, cw, ch) = Half(cut, cw, ch);
        return new BrushStamp { Name = name, Width = cw, Height = ch, Alpha = cut, Hash = BrushStamp.HashOf(cw, ch, cut) };
    }

    private static (byte[], int, int) Half(byte[] a, int w, int h)
    {
        int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
        var o = new byte[nw * nh];
        for (var y = 0; y < nh; y++)
            for (var x = 0; x < nw; x++)
            {
                int sx = Math.Min(w - 1, x * 2), sy = Math.Min(h - 1, y * 2), sx1 = Math.Min(w - 1, sx + 1), sy1 = Math.Min(h - 1, sy + 1);
                o[y * nw + x] = (byte)((a[sy * w + sx] + a[sy * w + sx1] + a[sy1 * w + sx] + a[sy1 * w + sx1] + 2) / 4);
            }
        return (o, nw, nh);
    }

    // ------------------------------------------------------------------ Photoshop

    /// <summary>
    /// The sampled tips of a Photoshop brush file: versions 1 and 2 (old) and 6 to 10 (their "samp" section). Brushes
    /// Photoshop computes (round ones with only settings) have no picture and are left out.
    /// </summary>
    public static List<BrushStamp> Abr(byte[] d, string label, List<BrushProblem>? problems = null)
    {
        var result = new List<BrushStamp>();
        if (d.Length < 4)
            return result;
        int version = U16(d, 0), sub = U16(d, 2);
        if (version is 1 or 2)
        {
            var count = sub; // in old files the second short is the count
            var pos = 4;
            for (var i = 0; i < count && pos + 6 <= d.Length; i++)
            {
                int type = U16(d, pos);
                var size = (int)U32(d, pos + 2);
                var next = pos + 6 + size;
                if (type == 2)
                {
                    var q = pos + 6 + 4 + 2; // misc, spacing
                    if (version == 2)
                        q += 4 + 2 * (int)U32(d, q); // a name in UTF-16
                    q += 1 + 8; // antialiasing, short bounds
                    if (ReadSample(d, q, $"{label} {result.Count + 1}") is { } tip)
                        result.Add(tip);
                }
                pos = next;
            }
            return result;
        }
        if (version is < 6 or > 10)
        {
            problems?.Add(new BrushProblem(BrushProblemKind.AbrVersion, label, version.ToString()));
            return result;
        }
        var at = 4;
        while (at + 12 <= d.Length)
        {
            if (d[at] != (byte)'8' || d[at + 1] != (byte)'B' || d[at + 2] != (byte)'I' || d[at + 3] != (byte)'M')
                break;
            var key = System.Text.Encoding.ASCII.GetString(d, at + 4, 4);
            var length = (int)U32(d, at + 8);
            var start = at + 12;
            var end = Math.Min(d.Length, start + length);
            if (key == "samp")
            {
                var p = start;
                while (p + 4 <= end)
                {
                    var size = (int)U32(d, p);
                    var next = p + 4 + ((size + 3) & ~3);
                    // Its id (a Pascal string), then 10 bytes (sub-version 1) or 264 (2), then the picture.
                    var q = p + 4 + (sub == 1 ? 47 : 301);
                    if (q + 19 <= end && ReadSample(d, q, $"{label} {result.Count + 1}") is { } tip)
                        result.Add(tip);
                    if (size <= 0)
                        break;
                    p = next;
                }
            }
            at = start + length;
        }
        if (result.Count == 0)
            problems?.Add(new BrushProblem(BrushProblemKind.AbrNoPictures, label));
        return result;
    }

    /// <summary>A sampled tip: bounds (top, left, bottom, right), depth, compression, then the pixels.</summary>
    private static BrushStamp? ReadSample(byte[] d, int q, string name)
    {
        int top = (int)U32(d, q), left = (int)U32(d, q + 4), bottom = (int)U32(d, q + 8), right = (int)U32(d, q + 12);
        int depth = U16(d, q + 16);
        var compressed = d[q + 18] != 0;
        q += 19;
        int w = right - left, h = bottom - top;
        if (w <= 0 || h <= 0 || w > 10000 || h > 10000 || depth is not (8 or 16))
            return null;
        var bytesPer = depth / 8;
        var rowBytes = w * bytesPer;
        var raw = new byte[rowBytes * h];
        if (!compressed)
        {
            if (q + raw.Length > d.Length)
                return null;
            Buffer.BlockCopy(d, q, raw, 0, raw.Length);
        }
        else
        {
            // PackBits, row by row, after the rows' byte counts.
            var p = q + 2 * h;
            var o = 0;
            while (o < raw.Length && p < d.Length)
            {
                var c = (sbyte)d[p++];
                if (c >= 0)
                {
                    var n = Math.Min(c + 1, Math.Min(raw.Length - o, d.Length - p));
                    Buffer.BlockCopy(d, p, raw, o, n);
                    p += c + 1;
                    o += n;
                }
                else if (c != -128)
                {
                    var n = Math.Min(1 - c, raw.Length - o);
                    if (p >= d.Length)
                        break;
                    var v = d[p++];
                    raw.AsSpan(o, n).Fill(v);
                    o += n;
                }
            }
        }
        var alpha = new byte[w * h];
        for (var i = 0; i < alpha.Length; i++)
            alpha[i] = raw[i * bytesPer]; // 16-bit: its high byte
        return Finish(alpha, w, h, name);
    }

    private static int U16(byte[] d, int at) => at + 2 <= d.Length ? d[at] << 8 | d[at + 1] : 0;
    private static uint U32(byte[] d, int at) => at + 4 <= d.Length ? (uint)(d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3]) : 0;

    // ------------------------------------------------------------------ Procreate

    /// <summary>
    /// The brushes of a Procreate set (.brushset) or single brush (.brush): each folder's Shape.png (white paints), with
    /// its name and the settings that have a match here (spacing, scatter, rotation, size and opacity jitter, count,
    /// flip). Grain, wet mixing and pressure are not used. Brushes with a built-in Procreate shape have no file and are
    /// left out.
    /// </summary>
    public static async Task<List<BrushStamp>> Procreate(byte[] data, string label, Decoder decode, List<BrushProblem>? problems = null)
    {
        var result = new List<BrushStamp>();
        using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
        var folders = zip.Entries.Where(e => e.FullName.EndsWith("Brush.archive", StringComparison.OrdinalIgnoreCase))
                         .Select(e => e.FullName[..^"Brush.archive".Length]).Distinct().ToList();
        var skipped = 0;
        foreach (var folder in folders)
        {
            var shape = zip.GetEntry(folder + "Shape.png");
            if (shape == null)
            {
                skipped++;
                continue;
            }
            Dictionary<string, object?>? settings = null;
            try
            {
                settings = BinaryPlist.KeyedRoot(ReadAll(zip.GetEntry(folder + "Brush.archive")!));
            }
            catch
            {
                // Settings unreadable: the shape alone, with the defaults.
            }
            var img = await decode(ReadAll(shape));
            var inverted = settings?.GetValueOrDefault("shapeInverted") is true;
            var n = img.Width * img.Height;
            var alpha = new byte[n];
            for (var i = 0; i < n; i++)
            {
                var o = i * 4;
                // Procreate's shapes are grey: white paints. A shape with transparency paints where it is opaque too.
                var l = (0.2126f * img.Pixels[o] + 0.7152f * img.Pixels[o + 1] + 0.0722f * img.Pixels[o + 2]) * img.Pixels[o + 3] / 255f;
                alpha[i] = (byte)Math.Clamp((int)MathF.Round(inverted ? 255 - l : l), 0, 255);
            }
            var name = settings?.GetValueOrDefault("name") as string;
            if (Finish(alpha, img.Width, img.Height, string.IsNullOrWhiteSpace(name) ? $"{label} {result.Count + 1}" : name!) is not { } tip)
                continue;
            if (settings != null)
                ApplyProcreate(tip, settings);
            result.Add(tip);
        }
        if (skipped > 0)
            problems?.Add(new BrushProblem(BrushProblemKind.ProcreateBuiltIn, label, skipped.ToString()));
        return result;
    }

    /// <summary>Procreate's settings that have a match on a picture tip.</summary>
    public static void ApplyProcreate(BrushStamp tip, IReadOnlyDictionary<string, object?> s)
    {
        float F(string key, float fallback) => s.GetValueOrDefault(key) switch
        {
            double v => (float)v,
            float v => v,
            long v => v,
            _ => fallback,
        };
        tip.Spacing = Math.Clamp(F("plotSpacing", 0.25f), 0.02f, 3f);
        tip.Scatter = Math.Clamp(F("plotJitter", 0f), 0f, 2f);
        tip.AngleJitter = Math.Clamp(F("shapeScatter", 0f), 0f, 1f);
        // Rotation: 1 follows the stroke fully, 0 keeps the angle, negative turns against it.
        var rotation = F("shapeRotation", 0f);
        tip.FollowStroke = rotation > 0.5f;
        tip.Angle = 0f;
        tip.SizeJitter = Math.Clamp(F("dynamicsJitterSize", 0f), 0f, 1f);
        tip.OpacityJitter = Math.Clamp(F("dynamicsJitterOpacity", 0f), 0f, 1f);
        tip.Count = Math.Clamp((int)MathF.Round(F("shapeCount", 0f)), 1, 16);
        tip.FlipJitter = s.GetValueOrDefault("shapeFlipXJitter") is true;
    }
}
