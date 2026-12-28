using System.Linq;
using System.Numerics;
using Newtonsoft.Json;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class SavedLookTests
{
    private static Layer[] Scar(string link)
    {
        Layer L(LayerKind k) => new() { Name = "Scar", Kind = k, LinkId = link, Painted = true, GroupKey = "body", ImagePath = $"C:/me/{k}.png" };
        return new[] { L(LayerKind.Mask), L(LayerKind.Color), L(LayerKind.Normal) };
    }

    public static void Run()
    {
        var from = Scar("a");
        from[0].Opacity = 0.3f;
        from[0].WetGloss = 0.7f;
        from[1].Opacity = 0.6f;
        from[1].PaintValue = new Vector4(0.6f, 0.5f, 0.5f, 0.4f);
        from[2].Strength = 1.7f;
        var json = JsonConvert.SerializeObject(SavedLook.Of("Mine", from, new SavedBrush { Size = 3, Strength = 0.4f }));
        Check(!json.Contains("C:/me") && !json.Contains("\"body\""), "saved settings: no picture and no place is kept");
        var look = JsonConvert.DeserializeObject<SavedLook>(json)!;
        Check(look.Name == "Mine" && look.Parts.Count == 3 && look.Brush is { Size: 3, Strength: 0.4f } && look.NewOnes == null, "saved settings: they come back from the settings file");

        // As Dalamud writes the plugin's settings: with the names of the types.
        var kept = new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.Objects, TypeNameAssemblyFormatHandling = TypeNameAssemblyFormatHandling.Simple };
        look.NewOnes = LookUse.Scar;
        var again = JsonConvert.DeserializeObject<SavedLook>(JsonConvert.SerializeObject(look, kept), kept)!;
        Check(again.NewOnes == LookUse.Scar && again.Brush == look.Brush && again.Parts.Count == 3 && again.Parts[1].Opacity == 0.6f && again.Parts[1].PaintValue == from[1].PaintValue && again.Parts[2].Strength == 1.7f,
              "saved settings: closing the plugin keeps them, with their star");

        var to = Scar("b").Reverse().ToArray();
        var ids = to.Select(l => l.Id).ToList();
        Check(look.Fits(to), "saved settings: those of a scar suit another");
        look.ApplyTo(to);
        Check(to[2].Opacity == 0.3f && to[2].WetGloss == 0.7f && to[1].Opacity == 0.6f && to[1].PaintValue == from[1].PaintValue && to[0].Strength == 1.7f,
              "saved settings: each layer takes those of its kind, in any order");
        Check(to.Select(l => l.Id).SequenceEqual(ids) && to.All(l => l.LinkId == "b" && l.GroupKey == "body" && l.ImagePath.Length > 0), "saved settings: the layer is still itself");

        var picture = new Layer { Opacity = 0.5f };
        var plain = SavedLook.Of("Soft", new[] { picture }, new SavedBrush());
        Check(plain.Brush == null, "saved settings: a picture keeps no brush");
        Check(!plain.Fits(to) && !plain.SameKinds(look), "saved settings: those of a colour layer don't suit a scar");
        look.ApplyTo(new[] { picture });
        Check(picture.Opacity == 0.6f && picture.PaintValue == null, "saved settings: a picture takes no paint colour");

        look.Parts.First(p => p.Kind == LayerKind.Normal).Strength = float.NaN;
        look.ApplyTo(to);
        Check(to[0].Strength == 1f, "saved settings: a damaged value goes back to normal");

        Check(SavedLook.UseOf(from) == LookUse.Scar, "saved settings: new scars");
        Check(SavedLook.UseOf(new[] { new Layer { Painted = true, Glow = 1 } }) == LookUse.Glow && SavedLook.UseOf(new[] { new Layer { Painted = true } }) == LookUse.PaintedColour &&
              SavedLook.UseOf(new[] { new Layer { Kind = LayerKind.Normal } }) == LookUse.PictureRelief, "saved settings: new glows, colour and relief");
        Check(SavedLook.UseOf(new[] { from[1] }) == null && SavedLook.UseOf(new[] { new Layer { Kind = LayerKind.Mask, Painted = true } }) == null &&
              SavedLook.UseOf(new[] { new Layer(), new Layer() }) == null, "saved settings: part of a scar, shine or a folder are not something new ones start with");
    }
}
