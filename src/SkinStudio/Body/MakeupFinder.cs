using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SkinStudio.Formats;

namespace SkinStudio.Body;

/// <summary>One texture of a make-up. <see cref="Faces"/> are the faces it was made for ("c0801f0001"), none for a loose picture.</summary>
public sealed class MakeupPiece
{
    public required PackFile File { get; init; }
    public required TextureRole Role { get; init; }
    public bool FacePaint { get; init; }
    public List<string> Faces { get; } = new();

    /// <summary>A texture of a face split by Body Studio, with a half for each side.</summary>
    public bool Split => File.GamePath.Contains(FaceSplit.TextureRoot, StringComparison.OrdinalIgnoreCase);

    /// <summary>Named as the face textures were before Dawntrail, whose colours were different.</summary>
    public bool Old => Regex.IsMatch(File.GamePath, @"_fac_[dnsm]\.tex$", RegexOptions.IgnoreCase);

    public bool For(string? face) => face != null && Faces.Contains(face, StringComparer.OrdinalIgnoreCase);
}

/// <summary>A make-up that can be chosen: an option of a mod, with a colour texture for each face it was made for, or a loose picture.</summary>
public sealed class MakeupLook
{
    public required string Name { get; init; }
    /// <summary>The pack or the folder it comes from.</summary>
    public required string From { get; init; }
    /// <summary>Its colours, the ones that suit the chosen face best first.</summary>
    public required IReadOnlyList<MakeupPiece> Colours { get; init; }
    /// <summary>The shines and reliefs of the same pack: many mods keep them in options of their own.</summary>
    public required IReadOnlyList<MakeupPiece> Others { get; init; }
    /// <summary>A photo of the make-up rather than a texture, by its size.</summary>
    public bool Photo { get; init; }

    public MakeupPiece Colour => Colours[0];

    /// <summary>The shines or reliefs that can go with a colour.</summary>
    public List<MakeupPiece> With(MakeupPiece colour, TextureRole role)
    {
        if (colour.FacePaint)
            return new List<MakeupPiece>();
        var all = Others.Where(p => p.Role == role).ToList();
        var own = all.Where(p => p.Faces.Count == 0 || p.Faces.Intersect(colour.Faces).Any()).ToList();
        return own.Count > 0 ? own : all;
    }

    /// <summary>The one that comes with a colour without asking: of the same option, or always on in the mod.</summary>
    public MakeupPiece? Own(MakeupPiece colour, TextureRole role)
    {
        var fit = With(colour, role).Where(p => p.Faces.Count == 0 || p.Faces.Intersect(colour.Faces).Any());
        return colour.File.GamePath.Length == 0
            ? fit.FirstOrDefault(p => MakeupFinder.Stem(p.File.Name) == MakeupFinder.Stem(colour.File.Name))
            : fit.Where(p => p.File.Option == colour.File.Option || p.File.Option.Length == 0).OrderBy(p => p.File.Option == colour.File.Option ? 0 : 1).FirstOrDefault();
    }
}

/// <summary>Finds the make-up in a mod: face textures, whatever path their material gives them, and face paints.</summary>
public static class MakeupFinder
{
    private static readonly Regex FaceTexture = new(@"^chara/human/(c\d{4})/obj/face/(f\d{4})/texture/[^/]*_fac_[^/]*\.tex$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex FaceMaterial = new(@"^chara/human/(c\d{4})/obj/face/(f\d{4})/material/(?:v\d{4}/)?[^/]*_fac_[^/]*\.mtrl$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PaintTexture = new(@"^chara/common/texture/decal_face/[^/]+\.tex$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SplitTexture = new("^" + FaceSplit.TextureRoot + @"(c\d{4})(f\d{4})/[^/]+\.tex$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex FaceName = new(@"(c\d{4})(f\d{4})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private const int MaxMeasured = 300;
    private static readonly Regex Mentions = new(@"obj/face/f\d{4}/(texture|material)/[^""]*_fac_|texture/decal_face/", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Whether the text of a mod's list of files mentions a face texture, a face material or a face paint.</summary>
    public static bool Mentioned(string json) => Mentions.IsMatch(json.Replace(@"\/", "/").Replace(@"\\", "/"));

    public static List<MakeupLook> Find(ModPack pack, string? face = null)
    {
        var known = new Dictionary<string, (TextureRole Role, HashSet<string> Faces)>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in pack.Files)
        {
            var m = FaceMaterial.Match(file.GamePath);
            if (!m.Success)
                continue;
            MtrlData mtrl;
            try
            {
                if (file.Read() is not { } data)
                    continue;
                mtrl = MtrlReader.Read(data);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                pack.Problems.Add($"{file.Name}: {ex.Message}");
                continue;
            }
            if (!mtrl.IsSkin)
                continue;
            foreach (var t in mtrl.Textures.Where(t => !BodyLoader.IsMouth(t.GamePath)))
            {
                if (!known.TryGetValue(t.GamePath, out var k))
                    known[t.GamePath] = k = (t.Role, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                k.Faces.Add(m.Groups[1].Value + m.Groups[2].Value);
            }
        }

        var pieces = new Dictionary<(string Pack, string Option, string File, TextureRole Role, bool Paint), MakeupPiece>();
        foreach (var file in pack.Files)
        {
            TextureRole role;
            var paint = false;
            IEnumerable<string> faces = Array.Empty<string>();
            if (file.GamePath.Length == 0)
            {
                role = MtrlReader.RoleFromName(file.Name) is var named && named != TextureRole.Other ? named : TextureRole.Diffuse;
                if (FaceName.Match(Path.GetFileName(file.Name)) is { Success: true } made)
                    faces = new[] { made.Value };
                paint = file.Name.Contains("_decal_", StringComparison.OrdinalIgnoreCase) || file.Name.Contains("decal_face", StringComparison.OrdinalIgnoreCase);
            }
            else if (PaintTexture.IsMatch(file.GamePath))
                (role, paint) = (TextureRole.Diffuse, true);
            else if (known.TryGetValue(file.GamePath, out var k))
                (role, faces) = (k.Role, k.Faces);
            else if ((FaceTexture.Match(file.GamePath) is { Success: true } f ? f : SplitTexture.Match(file.GamePath)) is { Success: true } own && !BodyLoader.IsMouth(file.GamePath))
                (role, faces) = (RoleOf(file.GamePath), new[] { own.Groups[1].Value + own.Groups[2].Value });
            else
                continue;
            if (role is not (TextureRole.Diffuse or TextureRole.Normal or TextureRole.Mask))
                continue;
            var id = (file.Pack, file.Option, file.GamePath.Length == 0 ? file.Name : file.Name + (file.Name == Path.GetFileName(file.GamePath) ? "|" + file.GamePath : string.Empty), role, paint);
            if (!pieces.TryGetValue(id, out var piece))
                pieces[id] = piece = new MakeupPiece { File = file, Role = role, FacePaint = paint };
            foreach (var one in faces.Where(x => !piece.Faces.Contains(x, StringComparer.OrdinalIgnoreCase)))
                piece.Faces.Add(one.ToLowerInvariant());
        }

        var all = pieces.Values.ToList();
        bool Photo(MakeupPiece p)
        {
            try
            {
                return p.File.GamePath.Length == 0 && !p.FacePaint && p.File.Read() is { } data && PictureSize.Read(data) is { } size && !PictureSize.IsTexture(size);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
        int Fits(MakeupPiece p) => p.For(face) ? 0 : p.FacePaint || p.Faces.Count == 0 ? 2 : face != null && p.Faces.Any(f => f.StartsWith(face[..5], StringComparison.OrdinalIgnoreCase)) ? 1 : 3;
        var others = all.Where(p => p.Role != TextureRole.Diffuse).ToLookup(p => p.File.Pack);
        var looks = all.Where(p => p.Role == TextureRole.Diffuse)
                       .GroupBy(p => (p.File.Pack, p.File.Option, Key: p.File.GamePath.Length == 0 || p.FacePaint ? p.File.Name + p.File.GamePath : string.Empty))
                       .Select(g => (Pack: g.Key.Pack, Colours: g.OrderBy(Fits).ToList())).ToList();
        var measure = looks.Count(l => l.Colours[0].File.GamePath.Length == 0) <= MaxMeasured;
        return looks.Select(l => new MakeupLook
        {
            Name = NameOf(l.Colours[0]),
            From = l.Pack.Length > 0 ? l.Pack : Path.GetDirectoryName(l.Colours[0].File.Name)?.Replace('\\', '/') is { Length: > 0 } folder ? folder : pack.Name,
            Colours = l.Colours,
            Others = others[l.Pack].ToList(),
            Photo = measure && Photo(l.Colours[0]),
        }).OrderBy(l => l.Photo ? 9 : Fits(l.Colour)).ToList();
    }

    private static TextureRole RoleOf(string path)
    {
        var plain = Regex.Replace(path, @"_[0-9a-f]{8}\.tex$", ".tex", RegexOptions.IgnoreCase);
        return MtrlReader.RoleFromName(plain) is var role && role == TextureRole.Other && Path.GetFileNameWithoutExtension(plain).EndsWith("_s", StringComparison.OrdinalIgnoreCase)
            ? TextureRole.Mask : role;
    }

    /// <summary>The name of a loose texture without the ending that says what it is, to pair a colour with its relief and shine.</summary>
    internal static string Stem(string name) =>
        Regex.Replace(Path.ChangeExtension(name, null), "_(base|norm|mask|d|n|m)$", string.Empty, RegexOptions.IgnoreCase).ToLowerInvariant();

    private static string NameOf(MakeupPiece p)
    {
        if (p.File.GamePath.Length == 0)
            return Path.GetFileNameWithoutExtension(p.File.Name);
        var name = p.File.Option.Length > 0 ? p.File.Option : p.File.Pack;
        return p.FacePaint ? $"{name} ({Path.GetFileNameWithoutExtension(p.File.GamePath)})" : name;
    }
}

/// <summary>The face textures of the game itself, whatever mods are on.</summary>
public sealed record GameFace(string Face, string DiffusePath, Lazy<DalamudPlugins.Shared.Textures.RgbaImage?> Diffuse,
                              Lazy<DalamudPlugins.Shared.Textures.RgbaImage?> Normal, Lazy<DalamudPlugins.Shared.Textures.RgbaImage?> Mask)
{
    private static readonly Regex Id = new(@"^chara/human/(c\d{4})/obj/face/(f\d{4})/", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string? FaceOf(string modelGamePath) =>
        Id.Match(modelGamePath) is { Success: true } m ? (m.Groups[1].Value + m.Groups[2].Value).ToLowerInvariant() : null;

    public static GameFace? Read(Func<string, byte[]?> gameFile, string modelGamePath)
    {
        if (FaceOf(modelGamePath) is not { } face || gameFile(modelGamePath) is not { } model)
            return null;
        foreach (var name in MdlReader.Read(model).MaterialNames.Where(n => n.Contains("_fac_", StringComparison.OrdinalIgnoreCase)))
        {
            if (gameFile($"{Id.Match(modelGamePath).Value}material/{name.TrimStart('/')}".ToLowerInvariant()) is not { } data || MtrlReader.Read(data) is not { IsSkin: true } mtrl)
                continue;
            string? Path(TextureRole role) => mtrl.Textures.FirstOrDefault(t => t.Role == role)?.GamePath;
            if (Path(TextureRole.Diffuse) is not { } diffuse || BodyLoader.IsMouth(diffuse))
                continue;
            Lazy<DalamudPlugins.Shared.Textures.RgbaImage?> Texture(string? path) =>
                new(() => path != null && gameFile(path) is { } tex ? DalamudPlugins.Shared.Textures.TexReader.Read(tex) : null);
            return new GameFace(face, diffuse, Texture(diffuse), Texture(Path(TextureRole.Normal)), Texture(Path(TextureRole.Mask)));
        }
        return null;
    }
}
