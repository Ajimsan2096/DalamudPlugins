using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>What a mod would weigh with each size of texture, before saving it.</summary>
public static class WeightTests
{
    private const long MiB = 1 << 20;

    public static void Run()
    {
        Sizes();
        Estimate();
        FaceSides();
        Painted();
    }

    private static void Sizes()
    {
        Check(WorkSize.For(1024, 2048, TextureSize.Balanced) == (2048, 4096) && WorkSize.For(512, 1024, TextureSize.Balanced) == (1024, 2048)
              && WorkSize.For(256, 512, TextureSize.Balanced) == (512, 1024), "balanced: each texture twice as big, no more");
        Check(WorkSize.For(4096, 4096, TextureSize.Balanced) == (4096, 4096) && WorkSize.For(3000, 3000, TextureSize.Balanced) == (3000, 3000)
              && WorkSize.For(8192, 8192, TextureSize.Balanced) == (8192, 8192), "balanced: never past 4096, never smaller");
        var small = Builders.Solid(8, 8, 1, 2, 3);
        Check(ReferenceEquals(WorkSize.Base(small, TextureSize.Original), small) && WorkSize.Base(small, TextureSize.Balanced).Width == 16
              && WorkSize.Base(small, TextureSize.Sharp).Width == 4096 && WorkSize.Base(small, TextureSize.Balanced).Width == 16, "sizes: changing from one to another gives the size asked for");

        Check(TextureWeight.Bc7(4, 4) == 80 + 16 * 3 && TextureWeight.Bc7(8, 4) == 80 + 32 + 16 * 3, "weight: whole blocks down to the last copy");
        Check(Math.Abs(TextureWeight.Bc7(4096, 4096) - 16 * MiB * 4 / 3) < 200, "weight: a 4096 texture is 21.3 MiB");
        var was = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Check(TextureWeight.Text(300) == "1 KiB" && TextureWeight.Text(700 << 10) == "700 KiB" && TextureWeight.Text(7 * MiB / 2) == "3.5 MiB" && TextureWeight.Text(64 * MiB) == "64 MiB",
              "weight: written short");
        CultureInfo.CurrentCulture = was;
    }

    private static SkinTexture Texture(string path, TextureRole role, int w, int h) =>
        new() { GamePath = path, Source = path, Role = role, Image = Builders.Solid(w, h, 128, 128, 255) };

    private static readonly SkinTexture[] Face =
    {
        Texture("f_d.tex", TextureRole.Diffuse, 1024, 2048), Texture("f_n.tex", TextureRole.Normal, 512, 1024), Texture("f_s.tex", TextureRole.Mask, 256, 512),
    };

    private static void Estimate()
    {
        ModWeight Of(TextureSize size) => ModWeight.Of(Face, new Dictionary<string, byte[]>(), null, size);
        double In(TextureSize size) => Of(size).Bytes / (double)MiB;
        Check(In(TextureSize.Original) is > 3.4 and < 3.6 && In(TextureSize.Balanced) is > 13.9 and < 14.1 && In(TextureSize.Sharp) is > 31.9 and < 32.1,
              $"a face with colour, relief and shine: {In(TextureSize.Original):0.0}, {In(TextureSize.Balanced):0.0} or {In(TextureSize.Sharp):0.0} MiB");
        Check(Of(TextureSize.Balanced).Textures.Select(t => t.Width).SequenceEqual(new[] { 2048, 1024, 512 }) && Of(TextureSize.Sharp).Textures.All(t => t.Painted), "weight: says what each texture takes");
        Check(ModWeight.Of(Face, new Dictionary<string, byte[]> { ["a.mtrl"] = new byte[1000] }, null, TextureSize.Original).Bytes == Of(TextureSize.Original).Bytes + 1000, "weight: materials count too");
        Check(!Of(TextureSize.Sharp).Heavy && ModWeight.Of(Face.Concat(Face).Concat(Face), new Dictionary<string, byte[]>(), null, TextureSize.Sharp).Heavy, "weight: says when it is a lot for others");
    }

    private static void FaceSides()
    {
        var wide = new[] { "l_d.tex", "l_n.tex" }.ToDictionary(p => p, _ => Builders.Solid(2048, 2048, 0, 0, 0));
        var split = new FaceSplit
        {
            ModelGamePath = "f.mdl", ModelSource = "f.mdl", Model = new byte[5000], Key = "k", Textures = wide,
            Materials = new() { ["f.mtrl"] = new SkinMaterial("f.mtrl", "f.mtrl", new byte[700]) },
        };
        var painted = new SkinTexture { GamePath = "l_d.tex", Source = "", Role = TextureRole.Diffuse, Image = wide["l_d.tex"] };
        var none = new Dictionary<string, byte[]>();
        var sharp = ModWeight.Of(new[] { painted }, none, split, TextureSize.Sharp);
        Check(sharp.Textures.Count == 2 && sharp.Textures.Single(t => !t.Painted) is { GamePath: "l_n.tex", Width: 2048 }
              && sharp.Bytes == TextureWeight.Bc7(4096, 4096) + TextureWeight.Bc7(2048, 2048) + 5700, "split face: what goes along with it counts, at its own size");
        Check(ModWeight.Of(new[] { Face[0] }, none, split, TextureSize.Sharp).Textures.Count == 1, "split face: only when the face is painted");
    }

    /// <summary>A sticker in 3D is planned on every skin of the body; only those it paints go in the mod.</summary>
    private static void Painted()
    {
        SkinGroup Skin(string name, BodySlot slot, float x)
        {
            var quad = Builders.Quad();
            return new SkinGroup
            {
                Key = name, Diffuse = Texture(name + "_d.tex", TextureRole.Diffuse, 256, 256), Normal = Texture(name + "_n.tex", TextureRole.Normal, 256, 256),
                Parts = new()
                {
                    new SkinPart
                    {
                        Slot = slot, ModelGamePath = "", ModelSource = "",
                        Surfaces = new() { new BakeSurface { Positions = quad.Positions.Select(p => p + new Vector3(x, 0, 0)).ToArray(), Normals = quad.Normals, Uvs = quad.Uvs, Indices = quad.Indices } },
                    },
                },
            };
        }
        var scan = new BodyScan
        {
            Groups = new() { Skin("torso", BodySlot.Body, 0), Skin("feet", BodySlot.Feet, 50) }, Notes = new(), Collection = Guid.NewGuid(), CollectionName = "",
        };
        var sticker = new Layer
        {
            Kind = LayerKind.Color, Mode = PlacementMode.Projected, Image = Builders.Solid(16, 16, 255, 0, 0), Origin = new Vector3(0.5f, -0.5f, 0), WorldSize = new Vector2(0.2f), Depth = 0.1f,
        };
        Check(TextureJob.Plan(scan.Skins, new[] { sticker }).Count == 2, "sticker in 3D: planned on both skins");
        var config = new Configuration { TextureSize = TextureSize.Balanced };
        var painter = new Painter(config, new LivePreview(), () => false);
        var saved = painter.PaintForSave(scan, new[] { sticker }).GetAwaiter().GetResult();
        Check(saved.Textures.Count == 1 && saved.Textures[0].Job.Texture.GamePath == "torso_d.tex" && saved.Textures[0].Image.Width == 512, "saving: only the skin it is painted on, at the size chosen");

        Check(painter.Weigh(new[] { sticker }) == null, "weight: unknown until it is painted");
        IReadOnlyList<ModWeight>? Now(params Layer[] layers)
        {
            painter.MarkDirty();
            var seen = painter.Revision;
            for (var i = 0; i < 500 && painter.Revision == seen; i++)
            {
                painter.Tick(scan, layers);
                Thread.Sleep(10);
            }
            return painter.Weigh(layers);
        }
        var weights = Now(sticker);
        Check(weights is { Count: 3 } && weights.All(w => w.Textures.Count == 1 && w.Textures[0].GamePath == "torso_d.tex")
              && weights.Select(w => w.Textures[0].Width).SequenceEqual(new[] { 256, 512, 4096 }), "weight: the same textures that would be saved, at each size");
        sticker.Origin = new Vector3(20, 0, 0);
        Check(Now(sticker) is { } off && off.All(w => w.Bytes == 0) && painter.PaintForSave(scan, new[] { sticker }).GetAwaiter().GetResult().Textures.Count == 0, "weight: nothing when no skin is reached");
    }
}
