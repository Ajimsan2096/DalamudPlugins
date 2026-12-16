using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SkinStudio.Body;
using SkinStudio.Ipc;

namespace SkinStudio.Services;

/// <summary>Reads your character's body: the files it uses are listed on the framework thread, then loaded in the background.</summary>
internal static class BodyReader
{
    /// <param name="preview">
    /// The live preview: taken out of the collection while reading (put back by the next painting), and its files are
    /// never read as the skin's own.
    /// </param>
    /// <param name="before">The previous reading, if any: where its textures came from.</param>
    /// <param name="faceWithCustomizePlus">Shape the face like your character's (Customize+), from the skeleton as it is now.</param>
    public static async Task<BodyScan> Read(PenumbraIpc penumbra, LivePreview preview, BodyScan? before, bool faceWithCustomizePlus)
    {
        var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in before?.Groups ?? new())
            foreach (var t in new[] { g.Diffuse, g.Normal, g.Mask })
                if (t != null)
                    sources.TryAdd(t.GamePath.ToLowerInvariant(), t.Source);
        var poseDetails = new List<string>();
        var (files, collection, pose, cplus) = await Plugin.Framework.RunOnFrameworkThread(() =>
        {
            if (!penumbra.Available)
                throw new InvalidOperationException(Text.T("Penumbra is not loaded.", "Penumbra no está cargado."));
            if (Plugin.ObjectTable.LocalPlayer == null)
                throw new InvalidOperationException(Text.T("Your character is not loaded.", "Tu personaje no está cargado."));
            // The skeleton is read before taking the preview out of the collection, which may redraw your character.
            var pose = faceWithCustomizePlus ? PoseCapture.Capture(poseDetails) : null;
            preview.Suspend();
            var c = penumbra.PlayerCollection() ?? (Guid.Empty, "?");
            return (new GameFiles(penumbra.PlayerResources(), p => Plugin.Framework.RunOnFrameworkThread(() => penumbra.ResolvePlayer(p)).Result,
                                  preview.Owns, sources), c, pose, PoseCapture.CustomizePlusLoaded());
        });
        return await Task.Run(() =>
        {
            var notes = new List<string>();
            var details = new List<string>(poseDetails);
            var groups = BodyLoader.Load(files, notes, details, pose);
            details.AddRange(groups.Select(g => $"Skin {g.Key}: {string.Join(", ", g.Parts.Select(p => $"{p.Slot} {p.ModelGamePath}"))}"));
            return new BodyScan { Groups = groups, Notes = notes, Details = details, Collection = collection.Item1, CollectionName = collection.Item2,
                                 CustomizePlus = cplus, FaceWithCustomizePlus = faceWithCustomizePlus };
        });
    }
}
