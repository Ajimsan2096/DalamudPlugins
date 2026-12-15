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
    public static async Task<BodyScan> Read(PenumbraIpc penumbra)
    {
        var (files, collection) = await Plugin.Framework.RunOnFrameworkThread(() =>
        {
            if (!penumbra.Available)
                throw new InvalidOperationException(Text.T("Penumbra is not loaded.", "Penumbra no está cargado."));
            if (Plugin.ObjectTable.LocalPlayer == null)
                throw new InvalidOperationException(Text.T("Your character is not loaded.", "Tu personaje no está cargado."));
            var c = penumbra.PlayerCollection() ?? (Guid.Empty, "?");
            return (new GameFiles(penumbra.PlayerResources(), p => Plugin.Framework.RunOnFrameworkThread(() => penumbra.ResolvePlayer(p)).Result), c);
        });
        return await Task.Run(() =>
        {
            var notes = new List<string>();
            var details = new List<string>();
            var groups = BodyLoader.Load(files, notes, details);
            details.AddRange(groups.Select(g => $"Skin {g.Key}: {string.Join(", ", g.Parts.Select(p => $"{p.Slot} {p.ModelGamePath}"))}"));
            return new BodyScan { Groups = groups, Notes = notes, Details = details, Collection = collection.Item1, CollectionName = collection.Item2 };
        });
    }
}
