using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Formats;

namespace SkinStudio.Core;

public enum BrushProblemKind
{
    Unreadable,
    ClipStudio,
    Archive,
    AbrVersion,
    AbrNoPictures,
    ProcreateBuiltIn,
}

public readonly record struct BrushProblem(BrushProblemKind Kind, string File, string Detail = "");

public static class BrushImport
{
    public delegate Task<RgbaImage> Decoder(byte[] bytes);

    public static readonly string[] PictureExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".tga", ".webp", ".tif", ".tiff" };
    public static readonly string[] ArchiveExtensions = { ".zip", ".rar", ".7z" };
    public static readonly string[] Extensions = PictureExtensions.Concat(new[] { ".abr", ".brushset", ".brush", ".sut" }).Concat(ArchiveExtensions).ToArray();

    private const long MaxFile = 512L << 20, MaxTotal = 2L << 30;

    private static readonly byte[] SutThumbnail = System.Text.Encoding.ASCII.GetBytes("thumbnail/thumbnail.png\0");

    public static async Task<List<BrushStamp>> FromFile(string name, byte[] data, Decoder decode, List<BrushProblem> problems, int depth = 0, string? pack = null,
                                                         UnpackBudget? budget = null)
    {
        budget ??= new UnpackBudget(MaxTotal);
        var ext = Path.GetExtension(name).ToLowerInvariant();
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
                    result.AddRange(await Procreate(data, label, decode, problems, budget));
                    break;
                case ".sut":
                    result.AddRange(await ClipStudio(data, label, decode, problems, Path.GetFileName(name), budget));
                    break;
                case ".zip" or ".rar" or ".7z" when depth < 4:
                    result.AddRange(await Archive(name, data, decode, problems, depth, budget));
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

    public static string PackName(string label)
    {
        if (label.Length > 9 && label[8] == '-' && label[..8].All(Uri.IsHexDigit))
            label = label[9..];
        return label.Replace('_', ' ').Trim();
    }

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

    private static async Task<List<BrushStamp>> Archive(string name, byte[] data, Decoder decode, List<BrushProblem> problems, int depth, UnpackBudget budget)
    {
        var result = new List<BrushStamp>();
        var label = Path.GetFileNameWithoutExtension(name);
        if (Sniff(data) == ".zip")
        {
            using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
            if (zip.Entries.Any(e => e.FullName.EndsWith("Brush.archive", StringComparison.OrdinalIgnoreCase)))
                return await Procreate(data, label, decode, problems, budget);
        }
        var files = new List<(string Key, byte[] Data)>();
        foreach (var (key, packed) in Formats.PackedFiles.Read(new MemoryStream(data), key =>
                     !Path.GetFileName(key).StartsWith("._", StringComparison.Ordinal) && Path.GetExtension(key).ToLowerInvariant() is var ext && (Extensions.Contains(ext) || ext.Length == 0)))
            files.Add((key, budget.ReadAll(packed, MaxFile)));
        var hasBrushes = files.Any(f => !PictureExtensions.Contains(Path.GetExtension(f.Key).ToLowerInvariant()));
        foreach (var (key, bytes) in files)
        {
            var ext = Path.GetExtension(key).ToLowerInvariant();
            if (hasBrushes && PictureExtensions.Contains(ext) && IsPreviewPicture(key))
                continue;
            if (ext.Length == 0 && Sniff(bytes) == null)
                continue;
            result.AddRange(await FromFile(Path.GetFileName(key), bytes, decode, problems, depth + 1, null, budget));
        }
        return result;
    }

    private static bool IsPreviewPicture(string key)
    {
        var n = Path.GetFileNameWithoutExtension(key).ToLowerInvariant();
        return n.Contains("thumbnail") || n.Contains("preview") || n.Contains("cover") || n.Contains("readme") || n.Contains("example") || n.Contains("sample");
    }

    private static byte[] ReadAll(ZipArchiveEntry e, UnpackBudget budget)
    {
        using var s = e.Open();
        return budget.ReadAll(s, MaxFile);
    }

    public static async Task<List<BrushStamp>> ClipStudio(byte[] d, string label, Decoder decode, List<BrushProblem>? problems = null, string file = "",
                                                          UnpackBudget? budget = null)
    {
        budget ??= new UnpackBudget(MaxTotal);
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
            var png = SutEntry(d, at, pageSize, usable, budget);
            if (png != null && seen.Add(Convert.ToBase64String(System.Security.Cryptography.SHA1.HashData(png))))
            {
                try
                {
                    if (FromPicture(await decode(png), result.Count == 0 ? label : $"{label} {result.Count + 1}") is { } tip)
                        result.Add(tip);
                }
                catch
                {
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

    private static byte[]? SutEntry(byte[] d, int at, int pageSize, int usable, UnpackBudget budget)
    {
        var page = at / pageSize;
        var pos = at;
        if (pos - page * pageSize < 4 || pos - page * pageSize >= usable)
            return null;
        var header = new byte[512];
        budget.Take(header.Length);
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
        budget.Take(size);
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

    public static List<BrushStamp> Abr(byte[] d, string label, List<BrushProblem>? problems = null)
    {
        var result = new List<BrushStamp>();
        if (d.Length < 4)
            return result;
        int version = U16(d, 0), sub = U16(d, 2);
        if (version is 1 or 2)
        {
            var count = sub;
            var pos = 4;
            for (var i = 0; i < count && pos + 6 <= d.Length; i++)
            {
                int type = U16(d, pos);
                var next = pos + 6 + (long)U32(d, pos + 2);
                if (next > d.Length)
                    next = d.Length;
                if (type == 2)
                {
                    var q = pos + 6L + 4 + 2;
                    if (version == 2)
                        q += 4 + 2L * U32(d, pos + 12);
                    q += 1 + 8;
                    if (ReadSample(d, q, (int)next, $"{label} {result.Count + 1}") is { } tip)
                        result.Add(tip);
                }
                pos = (int)next;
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
            var start = at + 12;
            var end = (int)Math.Min(d.Length, start + (long)U32(d, at + 8));
            if (key == "samp")
            {
                var p = start;
                while (p + 4 <= end)
                {
                    // Every brush says its size, rounded up to four bytes: it never reads past it, so each is only gone through once.
                    var size = U32(d, p);
                    var next = (int)Math.Min(end, p + 4 + ((size + 3L) & ~3L));
                    if (ReadSample(d, p + 4L + (sub == 1 ? 47 : 301), next, $"{label} {result.Count + 1}") is { } tip)
                        result.Add(tip);
                    if (size == 0)
                        break;
                    p = next;
                }
            }
            at = end;
        }
        if (result.Count == 0)
            problems?.Add(new BrushProblem(BrushProblemKind.AbrNoPictures, label));
        return result;
    }

    /// <summary>The picture of a brush that starts at <paramref name="from"/> and is over before <paramref name="end"/>.</summary>
    private static BrushStamp? ReadSample(byte[] d, long from, int end, string name)
    {
        if (from < 0 || from + 19 > end)
            return null;
        var q = (int)from;
        int top = (int)U32(d, q), left = (int)U32(d, q + 4), bottom = (int)U32(d, q + 8), right = (int)U32(d, q + 12);
        int depth = U16(d, q + 16);
        var compressed = d[q + 18] != 0;
        q += 19;
        long wide = (long)right - left, high = (long)bottom - top;
        if (wide is <= 0 or > 10000 || high is <= 0 or > 10000 || depth is not (8 or 16))
            return null;
        int w = (int)wide, h = (int)high;
        var bytesPer = depth / 8;
        var rowBytes = w * bytesPer;
        // Two packed bytes give 128 at most: a picture its data can't fill is not one, and nothing is set aside for it.
        if (compressed ? (end - q - 2L * h) * 64 < (long)rowBytes * h : end - q < (long)rowBytes * h)
            return null;
        var raw = new byte[rowBytes * h];
        if (!compressed)
        {
            Buffer.BlockCopy(d, q, raw, 0, raw.Length);
        }
        else
        {
            var p = q + 2 * h;
            var o = 0;
            while (o < raw.Length && p < end)
            {
                var c = (sbyte)d[p++];
                if (c >= 0)
                {
                    var n = Math.Min(c + 1, Math.Min(raw.Length - o, end - p));
                    Buffer.BlockCopy(d, p, raw, o, n);
                    p += c + 1;
                    o += n;
                }
                else if (c != -128)
                {
                    var n = Math.Min(1 - c, raw.Length - o);
                    if (p >= end)
                        break;
                    var v = d[p++];
                    raw.AsSpan(o, n).Fill(v);
                    o += n;
                }
            }
        }
        var alpha = new byte[w * h];
        for (var i = 0; i < alpha.Length; i++)
            alpha[i] = raw[i * bytesPer];
        return Finish(alpha, w, h, name);
    }

    private static int U16(byte[] d, int at) => at + 2 <= d.Length ? d[at] << 8 | d[at + 1] : 0;
    private static uint U32(byte[] d, int at) => at + 4 <= d.Length ? (uint)(d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3]) : 0;

    public static async Task<List<BrushStamp>> Procreate(byte[] data, string label, Decoder decode, List<BrushProblem>? problems = null,
                                                         UnpackBudget? budget = null)
    {
        budget ??= new UnpackBudget(MaxTotal);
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
                settings = BinaryPlist.KeyedRoot(ReadAll(zip.GetEntry(folder + "Brush.archive")!, budget));
            }
            catch
            {
            }
            var img = await decode(ReadAll(shape, budget));
            var inverted = settings?.GetValueOrDefault("shapeInverted") is true;
            var n = img.Width * img.Height;
            var alpha = new byte[n];
            for (var i = 0; i < n; i++)
            {
                var o = i * 4;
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
        var rotation = F("shapeRotation", 0f);
        tip.FollowStroke = rotation > 0.5f;
        tip.Angle = 0f;
        tip.SizeJitter = Math.Clamp(F("dynamicsJitterSize", 0f), 0f, 1f);
        tip.OpacityJitter = Math.Clamp(F("dynamicsJitterOpacity", 0f), 0f, 1f);
        tip.Count = Math.Clamp((int)MathF.Round(F("shapeCount", 0f)), 1, 16);
        tip.FlipJitter = s.GetValueOrDefault("shapeFlipXJitter") is true;
    }
}
