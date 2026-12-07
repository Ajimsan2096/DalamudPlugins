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
/// which draws a copy of your character into a texture with its own camera and light: the design's gear and dyes are
/// put on that copy (SetItemSlotData), and its mods through a temporary Penumbra collection assigned to it (your
/// enabled mods plus the design's mod associations). The texture is then saved as the card's picture. Every step is
/// written to <see cref="Log"/>, to see what works in game. Appearance (race, face, hair) is not changed yet.
/// </summary>
public sealed unsafe class Studio : IDisposable
{
    /// <summary>Key that locks the temporary mod settings set by the studio.</summary>
    private const int ModKey = 0x4D435354;

    private enum Stage
    {
        Idle,
        Opening,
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
    private Guid tempCollection;
    /// <summary>What the studio set in its temporary collection: mod directory → settings signature.</summary>
    private readonly Dictionary<string, string> applied = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Log { get; } = new();
    public DesignEntry? Design { get; private set; }
    public bool Busy => stage != Stage.Idle;
    public string StageName => stage.ToString();

    public Studio(Plugin plugin) => this.plugin = plugin;

    public void Dispose() => Close();

    private void Note(string text)
    {
        Log.Add($"{DateTime.Now:HH:mm:ss.fff}  {text}");
        Plugin.Log.Debug($"[Studio] {text}");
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
    public bool Run(DesignEntry design, bool save)
    {
        if (Busy)
            return false;
        Design = design;
        savePicture = save;
        Log.Clear();
        Note($"Design “{design.Name}” ({design.Id}), {design.GearSlots} gear slots, {design.Mods.Count} mod associations.");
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
        if (tempCollection != Guid.Empty)
        {
            try
            {
                Note($"DeleteTemporaryCollection → {plugin.Penumbra.DeleteTemporaryCollection(tempCollection)}");
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, "DeleteTemporaryCollection failed");
            }
            tempCollection = Guid.Empty;
        }
        applied.Clear();
    }

    /// <summary>Called every frame from Dalamud's draw event.</summary>
    public void Tick()
    {
        if (stage == Stage.Idle)
            return;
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
                        SetStage(Stage.Dressing);
                    }
                    else if (elapsed > 10)
                    {
                        Note($"The fitting room did not load in 10 s (active={agent->AgentInterface.IsAgentActive()}, character={(chara != null)}, loaded={view->CharacterLoaded}). Stopped.");
                        stage = Stage.Idle;
                    }
                    break;
                }
                case Stage.Dressing:
                    Dress();
                    SetStage(Stage.Waiting);
                    break;
                case Stage.Waiting:
                    if (elapsed >= Math.Clamp(plugin.Configuration.ThumbnailDelay, 0.3f, 10f) + 1)
                        SetStage(Stage.Capturing);
                    break;
                case Stage.Capturing:
                    if (saving == null)
                    {
                        var tex = StudioTexture();
                        if (tex == null)
                        {
                            Note("No fitting room texture found. Stopped.");
                            stage = Stage.Idle;
                            break;
                        }
                        Note($"Texture {tex->ActualWidth}×{tex->ActualHeight} (allocated {tex->AllocatedWidth}×{tex->AllocatedHeight}), format {tex->TextureFormat}.");
                        if (!savePicture || Design == null)
                        {
                            Note("Done (picture not saved).");
                            stage = Stage.Idle;
                            break;
                        }
                        saving = Save(Design.Id, tex);
                        break;
                    }
                    if (!saving.IsCompleted)
                        break;
                    if (saving.Exception is { } ex)
                        Note($"Saving failed: {ex.InnerException?.Message ?? ex.Message}");
                    else
                    {
                        Note("Picture saved as the card's picture.");
                        if (Design != null)
                            plugin.Thumbnails.PictureSaved(Design.Id);
                    }
                    saving = null;
                    stage = Stage.Idle;
                    break;
            }
        }
        catch (Exception ex)
        {
            Note($"Error in {stage}: {ex.Message}");
            Plugin.Log.Warning(ex, "Mod Curator studio failed");
            saving = null;
            stage = Stage.Idle;
        }
    }

    private void Dress()
    {
        if (Design == null)
            return;
        var json = plugin.Glamourer.Design(Design.Id);
        if (json == null)
        {
            Note("Glamourer did not return the design.");
            return;
        }
        var chara = StudioCharacter();
        var index = chara != null ? chara->GameObject.ObjectIndex : -1;
        DressMods(json, index);
        DressGear(json);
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

    private void DressMods(JObject json, int index)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            Note($"Collection of the studio character before: {plugin.Penumbra.ForObject(index)?.Name ?? "(none)"}; yours: {plugin.Penumbra.ForObject(0)?.Name ?? "(none)"}.");
            if (tempCollection == Guid.Empty)
            {
                var (ec, id) = plugin.Penumbra.CreateTemporaryCollection("Mod Curator", "Mod Curator studio");
                Note($"CreateTemporaryCollection → {ec}, {id}");
                if (ec != 0)
                    return;
                tempCollection = id;
                applied.Clear();
            }

            // Your effective mods (inheritance applied), then the design's associations on top.
            var target = new Dictionary<string, (bool Enabled, int Priority, Dictionary<string, List<string>> Options)>(StringComparer.OrdinalIgnoreCase);
            if (plugin.Penumbra.ForObject(0) is { } yours)
                foreach (var (dir, s) in plugin.Penumbra.Settings(yours.Id))
                    if (s.Enabled)
                        target[dir] = (true, s.Priority, s.Options);
            var baseCount = target.Count;
            var designMods = 0;
            if (json["Mods"] is JArray mods)
                foreach (var m in mods.OfType<JObject>())
                {
                    var dir = m.Value<string>("Directory") ?? string.Empty;
                    if (dir.Length == 0 || m.Value<bool?>("Inherit") == true)
                        continue;
                    designMods++;
                    if (m.Value<bool?>("Remove") == true)
                    {
                        target.Remove(dir);
                        continue;
                    }
                    var options = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                    if (m["Settings"] is JObject so)
                        foreach (var p in so.Properties())
                            options[p.Name] = p.Value is JArray arr ? arr.Select(x => x.ToString()).ToList() : new List<string> { p.Value.ToString() };
                    target[dir] = (m.Value<bool?>("Enabled") ?? true, m.Value<int?>("Priority") ?? 0, options);
                }

            // Only what changed since the last design is sent (every change makes Penumbra rebuild the collection).
            int set = 0, removed = 0, errors = 0;
            string? firstError = null;
            foreach (var (dir, t) in target)
            {
                var sig = $"{t.Enabled}|{t.Priority}|{string.Join(";", t.Options.OrderBy(o => o.Key).Select(o => o.Key + "=" + string.Join(",", o.Value)))}";
                if (applied.TryGetValue(dir, out var old) && old == sig)
                    continue;
                var ec = plugin.Penumbra.SetTemporaryModSettings(tempCollection, dir, t.Enabled, t.Priority, t.Options, ModKey);
                if (ec is 0 or 1)
                {
                    applied[dir] = sig;
                    set++;
                }
                else
                {
                    errors++;
                    firstError ??= $"{dir} → {ec}";
                }
            }
            foreach (var dir in applied.Keys.Where(d => !target.ContainsKey(d)).ToList())
            {
                plugin.Penumbra.RemoveTemporaryModSettings(tempCollection, dir, ModKey);
                applied.Remove(dir);
                removed++;
            }
            Note($"Mods: {baseCount} of yours enabled, {designMods} from the design; {set} set, {removed} removed, {errors} errors{(firstError != null ? $" (first: {firstError})" : "")}; {watch.ElapsedMilliseconds} ms.");

            if (index < 0)
            {
                Note("No studio character to assign the collection to.");
                return;
            }
            Note($"AssignTemporaryCollection(index {index}) → {plugin.Penumbra.AssignTemporaryCollection(tempCollection, index)}");
            Note($"Collection of the studio character now: {plugin.Penumbra.ForObject(index)?.Name ?? "(none)"}.");
        }
        catch (Exception ex)
        {
            Note($"Penumbra failed: {ex.Message}");
        }
    }

    private void DressGear(JObject json)
    {
        if (json["Equipment"] is not JObject equip)
        {
            Note("The design has no equipment section.");
            return;
        }
        var view = &Agent->CharaView.CharaView;
        var done = new List<string>();
        foreach (var (key, slot) in Slots)
        {
            if (equip[key] is not JObject e || e.Value<bool?>("Apply") != true)
                continue;
            var item = e.Value<ulong?>("ItemId") ?? 0;
            var stain0 = e.Value<byte?>("Stain") ?? 0;
            var stain1 = e.Value<byte?>("Stain2") ?? 0;
            if (item == 0 || item > uint.MaxValue || Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault((uint)item) is not { } row
                || row.ModelMain == 0 && row.ModelSub == 0)
            {
                done.Add($"{key}: {item} is not a game item with a model (skipped; Glamourer's “nothing” or a custom model)");
                continue;
            }
            view->SetItemSlotData(slot, (uint)item, e.Value<bool?>("ApplyStain") == false ? (byte)0 : stain0,
                                  e.Value<bool?>("ApplyStain") == false ? (byte)0 : stain1, 0, false);
            done.Add($"{key}={item}/{stain0}/{stain1}");
        }
        Note(done.Count > 0 ? $"Gear: {string.Join(", ", done)}." : "The design applies no gear.");
        Note("Appearance (race, face, hair) is your own in this prototype.");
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
