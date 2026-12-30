using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class OtherBodyTests
{
    private const string FaceKey = "chara/human/c0201/obj/face/f0002/texture/c0201f0002_fac_base.tex|n", MouthKey = "chara/human/c0201/obj/face/f0002/texture/c0201f0002_teeth_base.tex|n";

    private static SkinGroup Skin(string key, string race, params BodySlot[] slots) => new()
    {
        Key = key,
        Parts = slots.Select(s => new SkinPart { Slot = s, ModelGamePath = $"chara/equipment/e0000/model/{race}e0000_{s}.mdl", ModelSource = "", Surfaces = new() }).ToList(),
    };

    private static Layer Flat(string name, string key) => new() { Name = name, GroupKey = key };

    public static void Run()
    {
        var made = new List<SkinGroup> { Skin("torso_a|n", "c0201", BodySlot.Body, BodySlot.Hands), Skin("legs_a|n", "c0201", BodySlot.Legs), Skin("feet_a|n", "c0201", BodySlot.Feet) };
        var here = new List<SkinGroup> { Skin("torso_b|n", "c0201", BodySlot.Body, BodySlot.Hands), Skin("low_b|n", "c0201", BodySlot.Legs, BodySlot.Feet), Skin(FaceKey, "c0201", BodySlot.Face), Skin(MouthKey, "c0201", BodySlot.Face) };

        var project = new List<Layer> { Flat("chest", "torso_a|n"), Flat("ankle", "feet_a|n") };
        var text = JsonConvert.SerializeObject(SavedBody.Of(made, project));
        Check(text.Contains("\"Feet\"") && text.Contains("\"Model\":\"c0201\""), "other body: a project says which part each skin is, and of which body");
        var body = JsonConvert.DeserializeObject<SavedBody>(text)!;
        Check(body.Skins.Count == 3 && body.Skins[2].Slots.SequenceEqual(new[] { BodySlot.Feet }), "other body: and it is read back");

        Check(SkinRemap.Apply(body, here, project) && project[0].GroupKey == "torso_b|n" && project[1].GroupKey == "low_b|n", "other body: each layer goes to the skin of its part");
        Check(project.All(l => l.CheckPlace), "other body: and is marked to be looked at");
        Check(!SkinRemap.Apply(body, here, project), "other body: once there, nothing moves again");

        var onlyFace = new List<SkinGroup> { here[2] };
        var lost = Flat("ankle", "feet_a|n");
        Check(!SkinRemap.Apply(body, onlyFace, new[] { lost }) && lost.GroupKey == "feet_a|n" && !lost.CheckPlace && SkinRemap.Lost(lost, onlyFace), "other body: a layer whose part is not here is not put on another");
        var kept = SavedBody.Of(onlyFace, new[] { lost }, body);
        Check(kept.Skins.Count == 2 && kept.Model == "c0201", "other body: what it was is remembered while it waits");
        Check(SkinRemap.Apply(kept, here, new[] { lost }) && lost.GroupKey == "low_b|n", "other body: so it finds its place when the part comes back");

        var old = new List<Layer>
        {
            Flat("bibo", "chara/bibo_mid_base.tex|chara/bibo_mid_norm.tex"), Flat("tail", "chara/human/c0801/obj/tail/t0001/texture/a.tex|n"),
            Flat("teeth", "chara/human/c0801/obj/face/f0001/texture/c0801f0001_teeth_base.tex|n"), Flat("face", "chara/human/c0801/obj/face/f0001/texture/c0801f0001_fac_base.tex|n"),
        };
        SkinRemap.Apply(null, here, old, FaceKey);
        Check(old[0].GroupKey == "torso_b|n" && old[0].CheckPlace, "other body: an old project's body layer goes to the body, by its path");
        Check(SkinRemap.Lost(old[1], here, FaceKey), "other body: an old project's tail layer is not put on the body");
        Check(old[2].GroupKey == MouthKey, "other body: teeth go to teeth, not to the face");
        Check(old[3].GroupKey.Contains("c0801f0001_fac") && !SkinRemap.Lost(old[3], here, FaceKey), "other body: the face's layers are left to the face's own step");

        var sticker = new Layer { Mode = PlacementMode.Projected };
        SkinRemap.Apply(body, here, new[] { sticker });
        Check(!sticker.CheckPlace, "other body: a sticker stays as it is on a body of the same shape");
        SkinRemap.Apply(body, new[] { Skin("torso_c|n", "c1201", BodySlot.Body) }, new[] { sticker });
        Check(sticker.CheckPlace, "other body: and is marked on another race's");
        var same = Flat("chest", "torso_b|n");
        SkinRemap.Apply(body, here, new[] { same });
        Check(!same.CheckPlace, "other body: a layer whose skin is here is not marked");

        var oily = new Layer { Kind = LayerKind.Material, GroupKey = "torso_a|n" };
        Check(SkinRemap.Apply(body, here, new[] { oily }) && oily.GroupKey == "torso_b|n" && !oily.CheckPlace, "other body: a material goes along, with nothing to look at");

        var a = Flat("a", "k");
        var b = a.Snapshot();
        b.CheckPlace = true;
        Check(LayerLook.Same(a, b) && LayerLook.Stored(a, b) && !JsonConvert.SerializeObject(b).Contains("CheckPlace"), "other body: the mark is no change to the layer");
    }
}
