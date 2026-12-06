using System;
using System.Collections.Generic;
using System.Linq;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Analysis;

public static partial class Analyzer
{
    // ================================================================== collections

    private static void Collections(Report r, PenumbraState p)
    {
        var mods = p.Mods.ToDictionary(m => m.Dir, StringComparer.OrdinalIgnoreCase);
        var byKey = new Dictionary<string, CollectionEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in p.Collections)
        {
            byKey.TryAdd(c.Id.ToString(), c);
            byKey.TryAdd(c.Name, c);
        }
        var inherited = p.Collections.Where(c => c.ReferencedByOthers).Select(c => c.Id).ToHashSet();
        foreach (var c in p.Collections)
            foreach (var parent in c.Inherits)
                if (byKey.TryGetValue(parent, out var pc))
                    inherited.Add(pc.Id);

        foreach (var c in p.Collections)
        {
            if (GenericCollection().IsMatch(c.Name.Trim()))
                Add(r, "coll.name", Severity.Suggestion, Area.Collections, c.Name, c.Id.ToString(), collection: c,
                    detail: T("A generic name doesn't say what the collection is for.", "Un nombre genérico no dice para qué es la colección."),
                    fix: T("Rename it in Penumbra → Collections, e.g. “Faith – RP”, “Base – UI & sounds”, “GPose”.",
                           "Renómbrala en Penumbra → Collections, p. ej. “Faith – RP”, “Base – UI y sonidos”, “GPose”."));

            var assigned = c.Id == p.Yourself || c.Id == p.Default || c.Id == p.Interface || c.Id == p.Current || c.Id == p.PlayerEffective
                           || p.ActiveCollectionsText.Contains(c.Id.ToString(), StringComparison.OrdinalIgnoreCase)
                           || p.ActiveCollectionsText.Contains($"\"{c.Name}\"", StringComparison.Ordinal);
            if (p.CollectionFilesRead && !assigned && !inherited.Contains(c.Id))
                Add(r, "coll.unused", Severity.Suggestion, Area.Collections, c.Name, c.Id.ToString(), collection: c,
                    detail: TF("Not assigned to any character or group and no collection inherits from it. It has {0} enabled mods.",
                               "No está asignada a ningún personaje ni grupo y ninguna colección hereda de ella. Tiene {0} mods activados.",
                               c.Settings.Count(kv => kv.Value.Enabled)),
                    fix: T("If it was a test or an old copy, delete it (Penumbra → Collections). If you switch to it by hand, ignore this.",
                           "Si fue una prueba o una copia vieja, bórrala (Penumbra → Collections). Si la usas cambiándola a mano, ignora esto."));

            if (p.CollectionFilesRead)
            {
                var depth = Depth(c, byKey, new HashSet<Guid>());
                if (depth > 3)
                    Add(r, "coll.deep", Severity.Info, Area.Collections, c.Name, c.Id.ToString(), collection: c,
                        detail: TF("It inherits through {0} levels.", "Hereda a través de {0} niveles.", depth),
                        fix: T("Keep inheritance to 1–2 levels: a shared collection (e.g. UI, sounds, body) and one per character on top.",
                               "Deja la herencia en 1–2 niveles: una colección común (p. ej. UI, sonidos, cuerpo) y encima una por personaje."));
            }
        }

        // Only when we know the player's character really uses Base (logged in, or Base assigned to "Your Character").
        var mine = p.PlayerEffective ?? p.Yourself;
        if (p.Default is { } baseId && mine == baseId
            && p.Collections.FirstOrDefault(c => c.Id == baseId) is { } baseColl)
        {
            var appearance = baseColl.Settings.Where(kv => kv.Value.Enabled && mods.TryGetValue(kv.Key, out var m)
                                                           && (GamePaths.IsRaceSpecific(m.Files.Kind) || GamePaths.IsGear(m.Files.Kind)
                                                               || m.Files.Kind is ContentKind.Accessory or ContentKind.FacePaint or ContentKind.Skeleton))
                .Select(kv => mods[kv.Key].Name).ToList();
            if (appearance.Count > 0)
                Add(r, "coll.base", Severity.Suggestion, Area.Collections, baseColl.Name, baseId.ToString(), collection: baseColl,
                    detail: TF("Your character uses Base, and Base has {0} appearance mods enabled (body, hair, gear...). They also apply to every other player and NPC without a collection.",
                               "Tu personaje usa Base, y Base tiene {0} mods de apariencia activados (cuerpo, pelo, equipo...). También se aplican a todos los demás jugadores y NPC sin colección.",
                               appearance.Count),
                    fix: T("Create a collection for your character, assign it in Penumbra → Collections → Your Character (or by name), and keep Base for mods meant for everybody (UI, sounds, VFX, world).",
                           "Crea una colección para tu personaje, asígnala en Penumbra → Collections → Your Character (o por nombre) y deja Base para los mods que son para todos (UI, sonidos, VFX, mundo)."));
        }
    }

    private static int Depth(CollectionEntry c, Dictionary<string, CollectionEntry> byKey, HashSet<Guid> seen)
    {
        if (!seen.Add(c.Id))
            return 0;
        var max = 0;
        foreach (var parent in c.Inherits)
            if (byKey.TryGetValue(parent, out var pc))
                max = Math.Max(max, 1 + Depth(pc, byKey, seen));
        seen.Remove(c.Id);
        return max;
    }
}
