using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using ModCurator.Data;
using Newtonsoft.Json.Linq;
using static ModCurator.Text;

namespace ModCurator;

/// <summary>
/// EXPERIMENTAL: pictures of a design without touching your character. Uses the game's own fitting room (Try On),
/// which draws a copy of your character into a texture with its own camera and light, in your Penumbra collection.
/// That copy is dressed like "Wear this" would dress you: your current Glamourer state (appearance, gear, hat / ears)
/// with the design's applied values on top; appearance goes into its draw data, gear through SetItemSlotData, and the
/// design's mods are set for now in that collection. The texture is then saved as the card's picture. Every step is
/// written to <see cref="Log"/>, to see what works in game. Glamourer's advanced colours are not reproduced.
/// </summary>
public sealed unsafe class Studio : IDisposable
{
    /// <summary>Key that locks the temporary mod settings set by the studio.</summary>
    private const int ModKey = 0x4D435354;

    private enum Stage
    {
        Idle,
        Opening,
        Collection,
        Dressing,
        Waiting,
        Capturing,
    }

    /// <summary>Try On slots (equipped inventory order) of Glamourer's equipment keys.</summary>
    private static readonly (string Key, byte Slot)[] Slots =
    {
        ("MainHand", 0), ("OffHand", 1), ("Head", 2), ("Body", 3), ("Hands", 4), ("Legs", 6), ("Feet", 7),
        ("Ears", 8), ("Neck", 9), ("Wrists", 10), ("RFinger", 11), ("LFinger", 12),
    };

    private readonly Plugin plugin;
    private Stage stage = Stage.Idle;
    private DateTime stageSince;
    private bool shown;
    private bool savePicture;
    private Task? saving;
    private readonly Queue<DesignEntry> queue = new();
    private bool batch;
    private int total;
    private int taken;
    private string? lastError;
    private DateTime? loadedSince;
    /// <summary>Your look when the run started: the fitting room goes back to it before each design.</summary>
    private string? baseState;
    /// <summary>The linked collection's settings changed for this design: the fitting room is redrawn before dressing.</summary>
    private bool collectionChanged;

    public List<string> Log { get; } = new();
    public DesignEntry? Design { get; private set; }
    public bool Busy => stage != Stage.Idle;
    /// <summary>What the studio is doing, for the user.</summary>
    public string StageName => stage switch
    {
        Stage.Opening => T("opening the fitting room", "abriendo el probador"),
        Stage.Collection => T("setting the folder's collection", "poniendo la colección de la carpeta"),
        Stage.Dressing => T("dressing", "vistiendo"),
        Stage.Waiting => T("waiting for it to load", "esperando a que cargue"),
        Stage.Capturing => T("taking the picture", "haciendo la foto"),
        _ => T("ready", "listo"),
    };
    public (int Done, int Total) Progress => (Math.Max(0, total - queue.Count - (Busy ? 1 : 0)), total);

    /// <summary>A run finished: pictures saved and the first error, if any.</summary>
    public event Action<int, string?>? Finished;

    public Studio(Plugin plugin) => this.plugin = plugin;

    public void Dispose() => Close();

    private void Note(string text)
    {
        Log.Add($"{DateTime.Now:HH:mm:ss.fff}  {text}");
        // In the shared log a design is its id: its name is the user's own business.
        Plugin.Log.Debug("[Studio] " + (Design is { Name.Length: > 0 } d ? text.Replace(d.Name, d.Id.ToString()) : text));
    }

    private void SetStage(Stage s)
    {
        stage = s;
        stageSince = DateTime.UtcNow;
    }

    private static AgentTryon* Agent => AgentTryon.Instance();

    /// <summary>The fitting room's copy of your character, or null.</summary>
    private static FFXIVClientStructs.FFXIV.Client.Game.Character.Character* StudioCharacter()
    {
        var agent = Agent;
        if (agent == null || !agent->AgentInterface.IsAgentActive())
            return null;
        return agent->CharaView.CharaView.GetCharacter();
    }

    /// <summary>The texture the fitting room draws into, or null.</summary>
    public static Texture* StudioTexture()
    {
        var agent = Agent;
        if (agent == null || !agent->AgentInterface.IsAgentActive())
            return null;
        if (agent->Texture != null && agent->Texture->D3D11ShaderResourceView != null)
            return agent->Texture;
        var rtm = RenderTargetManager.Instance();
        if (rtm == null)
            return null;
        var t = rtm->GetCharaViewTexture(agent->CharaView.CharaView.ClientObjectIndex);
        return t != null && t->D3D11ShaderResourceView != null ? t : null;
    }

    /// <summary>The live picture, to draw it in the studio window (null when the fitting room is closed).</summary>
    public static (ImTextureID Id, Vector2 Size)? Live()
    {
        var t = StudioTexture();
        return t == null ? null : (new ImTextureID((ulong)t->D3D11ShaderResourceView), new Vector2(t->ActualWidth, t->ActualHeight));
    }

    /// <summary>Starts: opens the fitting room, dresses it with the design and its mods, and (if asked) saves the picture.</summary>
    public bool Run(DesignEntry design, bool save) => Start(new[] { design }, save, false);

    /// <summary>Takes the pictures of these designs one after another in the fitting room, then closes it.</summary>
    public bool RunBatch(IEnumerable<DesignEntry> designs) => Start(designs, true, true);

    public void Stop()
    {
        if (!Busy)
            return;
        queue.Clear();
        if (saving == null)
            Finish();
    }

    private bool Start(IEnumerable<DesignEntry> designs, bool save, bool isBatch)
    {
        if (Busy)
            return false;
        queue.Clear();
        // Designs of the same linked collection one after another, so each collection is set only once.
        foreach (var d in designs.DistinctBy(d => d.Id).OrderBy(d => plugin.LinkedCollection(d)?.Id ?? Guid.Empty))
            queue.Enqueue(d);
        if (queue.Count == 0)
            return false;
        total = queue.Count;
        taken = 0;
        lastError = null;
        batch = isBatch;
        savePicture = save;
        Design = queue.Peek();
        baseState = plugin.Wardrobe.SaveStateCopy();
        plugin.Overlay.ResetErrors();
        Log.Clear();
        Note(isBatch ? $"{total} designs to picture." : $"Design “{Design.Name}” ({Design.Id}), {Design.GearSlots} gear slots, {Design.Mods.Count} mod associations.");
        var agent = Agent;
        if (agent == null)
        {
            Note("AgentTryon not found.");
            return false;
        }
        if (!agent->AgentInterface.IsAgentActive())
        {
            Note("Opening the fitting room (AgentTryon.Show).");
            agent->AgentInterface.Show();
            shown = true;
        }
        else
        {
            Note("The fitting room is already open.");
        }
        SetStage(Stage.Opening);
        return true;
    }

    /// <summary>Closes the fitting room (if the studio opened it) and removes the temporary collection.</summary>
    public void Close()
    {
        stage = Stage.Idle;
        try
        {
            var agent = Agent;
            if (shown && agent != null && agent->AgentInterface.IsAgentActive())
                agent->AgentInterface.Hide();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Could not close the fitting room");
        }
        shown = false;
        ClearMods();
        ClearCollection();
    }

    /// <summary>Takes the linked collection's settings off your collection (they were only for the pictures).</summary>
    private void ClearCollection()
    {
        if (plugin.Overlay.Target == null && plugin.Overlay.Count == 0)
            return;
        plugin.Overlay.Clear();
        Note("Collection settings removed: your collection is as it was.");
    }

    /// <summary>Called every frame from Dalamud's draw event.</summary>
    public void Tick()
    {
        if (stage == Stage.Idle)
        {
            // The fitting room was closed by hand after a single design: the linked collection's settings go too.
            if (plugin.Overlay.Target != null && !plugin.Thumbnails.Busy && StudioCharacter() == null)
                ClearCollection();
            return;
        }
        var elapsed = (DateTime.UtcNow - stageSince).TotalSeconds;
        try
        {
            switch (stage)
            {
                case Stage.Opening:
                {
                    var agent = Agent;
                    var view = &agent->CharaView.CharaView;
                    var chara = StudioCharacter();
                    if (chara != null && view->CharacterLoaded)
                    {
                        Note($"Fitting room ready after {elapsed:0.0} s: State={view->State}, ClientObjectId={view->ClientObjectId}, ClientObjectIndex={view->ClientObjectIndex}, character ObjectIndex={chara->GameObject.ObjectIndex}.");
                        Next();
                    }
                    else if (elapsed > 10)
                    {
                        Note($"The fitting room did not load in 10 s (active={agent->AgentInterface.IsAgentActive()}, character={(chara != null)}, loaded={view->CharacterLoaded}). Stopped.");
                        lastError ??= T("The fitting room did not open.", "El probador no se abrió.");
                        queue.Clear();
                        Finish();
                    }
                    break;
                }
                case Stage.Collection:
                    if (!plugin.Overlay.Step(4))
                        break;
                    var redraw = collectionChanged ? StudioCharacter() : null;
                    if (redraw != null)
                    {
                        plugin.Penumbra.RedrawObject(redraw->GameObject.ObjectIndex);
                        if (!batch)
                            Note("Collection settings set; fitting room redrawn.");
                    }
                    SetStage(Stage.Dressing);
                    break;
                case Stage.Dressing:
                    Dress();
                    SetStage(Stage.Waiting);
                    break;
                case Stage.Waiting:
                {
                    // Wait until the model and its files are loaded, then the chosen margin (textures, mods).
                    var now = DateTime.UtcNow;
                    if (IsLoaded())
                        loadedSince ??= now;
                    else
                        loadedSince = null;
                    var margin = Math.Clamp(plugin.Configuration.ThumbnailDelay, 0.3f, 10f);
                    if (elapsed >= 0.4 && loadedSince is { } since && (now - since).TotalSeconds >= margin)
                    {
                        if (!batch)
                            Note($"Loaded; picture after {elapsed:0.0} s.");
                        SetStage(Stage.Capturing);
                    }
                    else if (elapsed > 15)
                    {
                        Note($"“{Design?.Name}” still loading after 15 s: picture taken anyway.");
                        SetStage(Stage.Capturing);
                    }
                    break;
                }
                case Stage.Capturing:
                    if (saving == null)
                    {
                        var tex = StudioTexture();
                        if (tex == null)
                        {
                            Note("No fitting room texture found. Stopped.");
                            lastError ??= T("The fitting room was closed.", "Se cerró el probador.");
                            queue.Clear();
                            Finish();
                            break;
                        }
                        if (!batch)
                            Note($"Texture {tex->ActualWidth}×{tex->ActualHeight} (allocated {tex->AllocatedWidth}×{tex->AllocatedHeight}), format {tex->TextureFormat}.");
                        if (!savePicture || Design == null)
                        {
                            Note("Done (picture not saved).");
                            Finish();
                            break;
                        }
                        saving = Save(Design.Id, tex);
                        break;
                    }
                    if (!saving.IsCompleted)
                        break;
                    if (saving.Exception is { } ex)
                    {
                        Note($"Saving failed: {ex.InnerException?.Message ?? ex.Message}");
                        lastError ??= ex.InnerException?.Message ?? ex.Message;
                    }
                    else
                    {
                        taken++;
                        Note(batch ? $"Saved “{Design?.Name}”." : "Picture saved as the card's picture.");
                        if (Design != null)
                        {
                            plugin.PictureTakenWith(Design.Id, plugin.Overlay.Linked);
                            plugin.Thumbnails.PictureSaved(Design.Id);
                        }
                    }
                    saving = null;
                    Next();
                    break;
            }
        }
        catch (Exception ex)
        {
            Note($"Error in {stage}: {ex.Message}");
            Plugin.Log.Warning(ex, "Mod Curator studio failed");
            lastError ??= ex.Message;
            saving = null;
            Next();
        }
    }

    /// <summary>The fitting room character is drawn and every model and file of it has loaded.</summary>
    private static bool IsLoaded()
    {
        var chara = StudioCharacter();
        if (chara == null || chara->GameObject.DrawObject == null)
            return false;
        var cb = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)chara->GameObject.DrawObject;
        return cb->HasModelInSlotLoaded == 0 && cb->HasModelFilesInSlotLoaded == 0;
    }

    /// <summary>The next design of the run, or the end.</summary>
    private void Next()
    {
        if (queue.Count == 0)
        {
            Finish();
            return;
        }
        Design = queue.Dequeue();
        loadedSince = null;
        PrepareCollection(Design);
    }

    /// <summary>
    /// Sets the collection of the design's folder (if it is linked) on the fitting room, and lets Glamourer set the
    /// design's own mods. Goes on to dressing when there is nothing to change.
    /// </summary>
    private void PrepareCollection(DesignEntry design)
    {
        var chara = StudioCharacter();
        var index = chara != null ? chara->GameObject.ObjectIndex : (ushort)0;
        var link = plugin.PictureCollection(design);
        var note = plugin.Overlay.Show(link?.Id, link?.Name ?? string.Empty, index, link?.Linked ?? false);
        if (note.Length > 0)
            Note(note);
        plugin.Overlay.Yield(design.Mods.Select(m => m.Directory).Where(d => d.Length > 0));
        collectionChanged = plugin.Overlay.Working;
        SetStage(collectionChanged ? Stage.Collection : Stage.Dressing);
    }

    private void Finish()
    {
        stage = Stage.Idle;
        queue.Clear();
        if (plugin.Overlay.Errors > 0)
            Note($"Collection settings Penumbra refused: {plugin.Overlay.Errors} (first: {plugin.Overlay.FirstError}). Another plugin may hold those mods.");
        if (batch)
        {
            Note($"Finished: {taken} of {total} pictures.");
            Close();
        }
        if (taken > 0)
            plugin.SaveConfig();
        Finished?.Invoke(taken, lastError);
    }

    /// <summary>Glamourer's customize keys in the order of the game's 26 bytes, with the bits each one uses.</summary>
    private static readonly (string Key, int Byte, byte Mask)[] CustomizeKeys =
    {
        ("Race", 0, 0xFF), ("Gender", 1, 0xFF), ("BodyType", 2, 0xFF), ("Height", 3, 0xFF), ("Clan", 4, 0xFF),
        ("Face", 5, 0xFF), ("Hairstyle", 6, 0xFF), ("Highlights", 7, 0x80), ("SkinColor", 8, 0xFF),
        ("EyeColorRight", 9, 0xFF), ("HairColor", 10, 0xFF), ("HighlightsColor", 11, 0xFF),
        ("FacialFeature1", 12, 0x01), ("FacialFeature2", 12, 0x02), ("FacialFeature3", 12, 0x04), ("FacialFeature4", 12, 0x08),
        ("FacialFeature5", 12, 0x10), ("FacialFeature6", 12, 0x20), ("FacialFeature7", 12, 0x40), ("LegacyTattoo", 12, 0x80),
        ("TattooColor", 13, 0xFF), ("Eyebrows", 14, 0xFF), ("EyeColorLeft", 15, 0xFF), ("EyeShape", 16, 0x7F),
        ("SmallIris", 16, 0x80), ("Nose", 17, 0xFF), ("Jaw", 18, 0xFF), ("Mouth", 19, 0x7F), ("Lipstick", 19, 0x80),
        ("LipColor", 20, 0xFF), ("MuscleMass", 21, 0xFF), ("TailShape", 22, 0xFF), ("BustSize", 23, 0xFF),
        ("FacePaint", 24, 0x7F), ("FacePaintReversed", 24, 0x80), ("FacePaintColor", 25, 0xFF),
    };

    /// <summary>Mods the studio set (temporarily, with its key) in the fitting room's collection, removed on close.</summary>
    private readonly List<(Guid Collection, string Dir)> tempMods = new();

    /// <summary>
    /// Dresses the fitting room like "Wear this" would dress you: your current Glamourer state (appearance, gear,
    /// hat / ears / visor / weapon) with the design's applied values on top, and the design's mods.
    /// </summary>
    private void Dress()
    {
        if (Design == null)
            return;
        var design = plugin.Glamourer.Design(Design.Id);
        if (design == null)
        {
            Note("Glamourer did not return the design.");
            return;
        }
        var chara = StudioCharacter();
        if (chara == null)
        {
            Note("The fitting room character is gone.");
            return;
        }
        var index = chara->GameObject.ObjectIndex;

        // Glamourer can dress the fitting room itself, exactly like "Wear this" (advanced colours and mods included),
        // without touching you. The studio's own dressing is only the fallback.
        try
        {
            // Start every design from your current look, so a design that only changes some slots doesn't keep the
            // previous design's other ones (like "Wear this" on you).
            if (baseState != null)
            {
                var rc = plugin.Glamourer.ApplyState(baseState, index);
                if (rc is not (0 or 1))
                    Note($"Glamourer.ApplyState (your look) on the fitting room → {rc}");
            }
            var ec = plugin.Glamourer.ApplyDesign(Design.Id, index);
            if (ec is 0 or 1)
            {
                Note(batch ? $"“{Design.Name}”: dressed by Glamourer." : $"Dressed by Glamourer (ApplyDesign on index {index} → {ec}).");
                return;
            }
            Note($"Glamourer.ApplyDesign on the fitting room → {ec} ({Ipc.GlamourerIpc.ErrorText(ec)}): dressing it here instead.");
        }
        catch (Exception ex)
        {
            Note($"Glamourer.ApplyDesign failed ({ex.Message}): dressing it here instead.");
        }
        DressMods(design, index);
        var state = plugin.Glamourer.State(0);
        Note(state != null ? "Your Glamourer state read (the base under the design)." : "Glamourer gave no state for you: only the design's own values are used.");
        DressAppearance(design, state, chara);
        DressGear(design, state);
        try
        {
            plugin.Penumbra.RedrawObject(index);
            Note($"Penumbra.RedrawObject({index}) sent.");
        }
        catch (Exception ex)
        {
            Note($"Penumbra.RedrawObject failed: {ex.Message}");
        }
    }

    /// <summary>The value the design applies for a key, else the one in your state; null if neither has it.</summary>
    private static JObject? Pick(JObject design, JObject? state, string section, string key, out bool fromDesign)
    {
        fromDesign = false;
        if (design[section]?[key] is JObject d && d.Value<bool?>("Apply") == true)
        {
            fromDesign = true;
            return d;
        }
        return state?[section]?[key] as JObject ?? design[section]?[key] as JObject;
    }

    private void DressAppearance(JObject design, JObject? state, FFXIVClientStructs.FFXIV.Client.Game.Character.Character* chara)
    {
        var data = chara->DrawData.CustomizeData.Data;
        var view = &Agent->CharaView.CharaView;
        var before = data.ToArray();
        int fromDesign = 0, fromState = 0;
        foreach (var (key, b, mask) in CustomizeKeys)
        {
            if (Pick(design, state, "Customize", key, out var own) is not { } v || v.Value<int?>("Value") is not { } value)
                continue;
            data[b] = (byte)((data[b] & ~mask) | (value & mask));
            if (own)
                fromDesign++;
            else
                fromState++;
        }
        data.CopyTo(view->ModelData.CustomizeData.Data);
        var changed = 0;
        for (var i = 0; i < Math.Min(before.Length, data.Length); i++)
            if (before[i] != data[i])
                changed++;
        Note($"Appearance: {fromDesign} values from the design, {fromState} from your state; {changed} of 26 bytes changed (race {data[0]}, gender {data[1]}, clan {data[4]}, face {data[5]}, hairstyle {data[6]}, hair colour {data[10]}, ears/tail {data[22]}).");

        // Hat, Viera ears, visor and weapon visibility.
        bool? Flag(string key, string field) => Pick(design, state, "Equipment", key, out _)?.Value<bool?>(field);
        var parts = new List<string>();
        if (Flag("Hat", "Show") is { } hat)
        {
            chara->DrawData.HideHeadgear(0, !hat);
            parts.Add($"hat {(hat ? "shown" : "hidden")}");
        }
        if (Flag("VieraEars", "Show") is { } ears)
        {
            chara->DrawData.HideVieraEars(!ears);
            parts.Add($"ears {(ears ? "shown" : "hidden")}");
        }
        if (Flag("Visor", "IsToggled") is { } visor)
        {
            chara->DrawData.SetVisor(visor);
            parts.Add($"visor {(visor ? "toggled" : "normal")}");
        }
        if (Flag("Weapon", "Show") is { } weapon)
        {
            chara->DrawData.HideWeapons(!weapon);
            parts.Add($"weapon {(weapon ? "shown" : "hidden")}");
        }
        if (parts.Count > 0)
            Note($"Visibility: {string.Join(", ", parts)}.");
        if (design["Parameters"] is JObject pars && pars.Properties().Any(p => p.Value is JObject o && o.Value<bool?>("Apply") == true))
            Note("The design has advanced colours (Parameters): only Glamourer can apply them, they are not in the studio yet.");
    }

    private void DressMods(JObject design, int index)
    {
        try
        {
            ClearMods();
            var coll = plugin.Penumbra.ForObject(index);
            // Collections are often named after the character: only say whether it is the same one.
            Note($"Collection of the fitting room: {(coll == null ? "(none)" : coll.Value.Id == plugin.Penumbra.ForObject(0)?.Id ? "yours" : "not yours")}. Mods that Glamourer set for you are in it too.");
            if (coll is not { } c || design["Mods"] is not JArray mods || mods.Count == 0)
            {
                Note("The design has no mod associations.");
                return;
            }
            int set = 0, errors = 0;
            string? firstError = null;
            foreach (var m in mods.OfType<JObject>())
            {
                var dir = m.Value<string>("Directory") ?? string.Empty;
                if (dir.Length == 0 || m.Value<bool?>("Inherit") == true)
                    continue;
                var options = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                if (m["Settings"] is JObject so)
                    foreach (var p in so.Properties())
                        options[p.Name] = p.Value is JArray arr ? arr.Select(x => x.ToString()).ToList() : new List<string> { p.Value.ToString() };
                var enabled = m.Value<bool?>("Remove") != true && (m.Value<bool?>("Enabled") ?? true);
                var ec = plugin.Penumbra.SetTemporaryModSettings(c.Id, dir, enabled, m.Value<int?>("Priority") ?? 0, options, ModKey);
                if (ec is 0 or 1)
                {
                    tempMods.Add((c.Id, dir));
                    set++;
                }
                else
                {
                    errors++;
                    firstError ??= $"{dir} → {ec}";
                }
            }
            Note($"Design mods: {set} set for now, {errors} errors{(firstError != null ? $" (first: {firstError})" : "")}. They are removed when the studio closes.");
        }
        catch (Exception ex)
        {
            Note($"Penumbra failed: {ex.Message}");
        }
    }

    /// <summary>Removes the temporary mod settings the studio set.</summary>
    private void ClearMods()
    {
        foreach (var (coll, dir) in tempMods)
        {
            try
            {
                plugin.Penumbra.RemoveTemporaryModSettings(coll, dir, ModKey);
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, "RemoveTemporaryModSettings failed");
            }
        }
        tempMods.Clear();
    }

    private void DressGear(JObject design, JObject? state)
    {
        var view = &Agent->CharaView.CharaView;
        var done = new List<string>();
        foreach (var (key, slot) in Slots)
        {
            if (Pick(design, state, "Equipment", key, out var own) is not { } e)
                continue;
            var item = e.Value<ulong?>("ItemId") ?? 0;
            var stain0 = e.Value<byte?>("Stain") ?? 0;
            var stain1 = e.Value<byte?>("Stain2") ?? 0;
            var src = own ? "d" : "s";
            // Glamourer's "nothing" items are just under uint.MaxValue: an empty slot.
            if (item is > uint.MaxValue - 256 and <= uint.MaxValue)
            {
                view->SetItemSlotData(slot, 0, 0, 0, 0, false);
                done.Add($"{key}=nothing({src})");
                continue;
            }
            if (item == 0 || item > uint.MaxValue || Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault((uint)item) is not { } row
                || row.ModelMain == 0 && row.ModelSub == 0)
            {
                done.Add($"{key}: {item} skipped ({src}, not a game item with a model)");
                continue;
            }
            view->SetItemSlotData(slot, (uint)item, stain0, stain1, 0, false);
            done.Add($"{key}={item}/{stain0}/{stain1}({src})");
        }
        Note($"Gear (d = design, s = your state): {string.Join(", ", done)}.");
    }

    /// <summary>
    /// Diagnosis: asks Glamourer to apply the design to the fitting room character directly. If your own state
    /// changes because of it, it is put back.
    /// </summary>
    public void TryGlamourer()
    {
        var chara = StudioCharacter();
        if (Design == null || chara == null)
        {
            Note("Open the studio with a design first.");
            return;
        }
        var index = chara->GameObject.ObjectIndex;
        var mine = plugin.Wardrobe.SaveStateCopy();
        try
        {
            var ec = plugin.Glamourer.ApplyDesign(Design.Id, index);
            Note($"Glamourer.ApplyDesign(design, index {index}) → {ec} ({Ipc.GlamourerIpc.ErrorText(ec)})");
        }
        catch (Exception ex)
        {
            Note($"Glamourer.ApplyDesign failed: {ex.Message}");
        }
        var after = plugin.Wardrobe.SaveStateCopy();
        if (mine != null && after != null && mine != after)
        {
            Note("Your own state changed too (Glamourer treats the fitting room as you): putting yours back.");
            plugin.Glamourer.ApplyState(mine, 0);
        }
        else
        {
            Note("Your own state did not change.");
        }
    }

    private Task Save(Guid id, Texture* tex)
    {
        var w = (int)tex->ActualWidth;
        var h = (int)tex->ActualHeight;
        var wrap = new BorrowedTexture((nint)tex->D3D11ShaderResourceView, w, h);
        // Centre crop to the card's 3:4.
        var aspect = (float)Thumbnails.Width / Thumbnails.Height;
        Vector2 uv0, uv1;
        if ((float)w / h > aspect)
        {
            var cw = h * aspect / w;
            uv0 = new Vector2((1 - cw) / 2, 0);
            uv1 = new Vector2((1 + cw) / 2, 1);
        }
        else
        {
            var ch = w / aspect / h;
            uv0 = new Vector2(0, (1 - ch) / 2);
            uv1 = new Vector2(1, (1 + ch) / 2);
        }
        Note($"Saving crop {uv0} – {uv1}.");
        return plugin.Thumbnails.SaveFromTexture(id, wrap, uv0, uv1, false);
    }

    /// <summary>A game texture seen as a Dalamud texture, without owning it (never released here).</summary>
    private sealed class BorrowedTexture(nint srv, int width, int height) : IDalamudTextureWrap
    {
        public ImTextureID Handle => new((ulong)srv);
        public int Width => width;
        public int Height => height;
        public Vector2 Size => new(width, height);
        public IDalamudTextureWrap CreateWrapSharingLowLevelResource() => new BorrowedTexture(srv, width, height);
        public void Dispose()
        {
        }
    }
}
