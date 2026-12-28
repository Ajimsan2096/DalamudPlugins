using System.Linq;
using System.Numerics;
using Newtonsoft.Json;
using SkinStudio.Body;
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
        Check(SavedLook.UseOf(new[] { from[1] }) == null && SavedLook.UseOf(new[] { new Layer(), new Layer() }) == null,
              "saved settings: part of a scar or a folder are not something new ones start with");
        LookUse? One(Layer l) => SavedLook.UseOf(new[] { l });
        Check(One(new Layer { Kind = LayerKind.Mask, Painted = true }) == LookUse.PaintedShine && One(new Layer { Kind = LayerKind.Mask, Painted = true, Made = LookUse.Matte }) == LookUse.Matte &&
              One(new Layer { Kind = LayerKind.Mask }) == LookUse.PictureShine && One(new Layer { Made = LookUse.SigilScar }) == LookUse.SigilScar &&
              One(new Layer { Kind = LayerKind.Normal, Text = new TextStyle() }) == LookUse.Text && One(new Layer { Kind = LayerKind.Material }) == LookUse.WetSkin,
              "saved settings: new shine, sigils, texts and wet skin");
        Check((int)LookUse.PictureRelief == 5 && (int)LookUse.PaintedShine == 6, "saved settings: the stars of 1.3.0 keep their meaning");

        RunAll();
    }

    private static SavedLook Kept(params Layer[] layers) =>
        JsonConvert.DeserializeObject<SavedLook>(JsonConvert.SerializeObject(SavedLook.Of("x", layers, new SavedBrush())))!;

    private static void RunAll()
    {
        var picture = new Layer { Hue = 20, Age = 0.4f, RemoveColor = true, KeyTolerance = 0.3f, Mode = PlacementMode.Projected, Wrap = true, Symmetric = true, WorldSize = new Vector2(1, 1), Bend = 9 };
        var look = Kept(picture);
        var other = new Layer { Mode = PlacementMode.Projected };
        look.ApplyTo(new[] { other });
        Check(other is { Hue: 20, Age: 0.4f, RemoveColor: true, KeyTolerance: 0.3f } && !other.Wrap && !other.Symmetric, "saved settings: the adjustments too; one already placed stays as it is on the body");
        var fresh = new Layer { Mode = PlacementMode.Projected, WorldSize = Vector2.Zero };
        look.ApplyTo(new[] { fresh }, true);
        Check(fresh is { Wrap: true, Symmetric: true, Bend: 0 } && fresh.WorldSize == Vector2.Zero, "saved settings: a new one also takes how it goes on the body, but not its size or shape");

        look.Full = false;
        var old = new Layer { Hue = 7, OpenGlNormal = true };
        look.ApplyTo(new[] { old });
        Check(old is { Hue: 7, OpenGlNormal: true }, "saved settings: those of 1.3.0 leave alone what they didn't have");

        var relief = new Layer { Kind = LayerKind.Normal, Painted = true, FromHeight = true };
        Kept(new Layer { Kind = LayerKind.Normal, OpenGlNormal = true }).ApplyTo(new[] { relief });
        Check(relief is { FromHeight: true, OpenGlNormal: false }, "saved settings: a painted relief is still read as one");

        var said = new Layer { Text = new TextStyle { Text = "secret", Tracking = 12, Look = new TextLook { Fill = new() { Opacity = 0.5f } } } };
        var text = Kept(said);
        var write = new Layer { Text = new TextStyle { Text = "mine" } };
        text.ApplyTo(new[] { write });
        Check(!JsonConvert.SerializeObject(text).Contains("secret") && write.Text is { Text: "mine", Tracking: 12, Look.Fill.Opacity: 0.5f }, "saved settings: how a text is written, never what it says");

        Layer Part(MakeupPart p, float opacity, LayerKind k = LayerKind.Color, MaskChannel c = MaskChannel.Red) => new() { Makeup = p, Opacity = opacity, Kind = k, Painted = true, Channel = c };
        var made = Kept(Part(MakeupPart.Eyes, 0.2f), Part(MakeupPart.Lips, 0.7f), Part(MakeupPart.Shine, 0.5f, LayerKind.Mask, MaskChannel.Green));
        var face = new[] { Part(MakeupPart.Lips, 1), Part(MakeupPart.Rest, 1), Part(MakeupPart.Eyes, 1), Part(MakeupPart.Shine, 1, LayerKind.Mask, MaskChannel.Blue) };
        made.ApplyTo(face, true);
        Check(face.Select(l => l.Opacity).SequenceEqual(new[] { 0.7f, 1, 0.2f, 0.5f }) && face[3].Channel == MaskChannel.Blue && SavedLook.UseOf(face) == LookUse.Makeup,
              "saved settings: each part of a make-up takes after its own");

        var oily = new Layer { Kind = LayerKind.Material, Finish = FinishKind.Oily, FinishStrength = 0.3f };
        var wet = new Layer { Kind = LayerKind.Material, Finish = FinishKind.Wet };
        Kept(oily).ApplyTo(new[] { wet }, true);
        Check(wet is { Finish: FinishKind.Wet, FinishStrength: 1 }, "saved settings: a new wet skin is the one that was chosen");
    }
}
