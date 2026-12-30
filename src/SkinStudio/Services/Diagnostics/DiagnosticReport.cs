using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using DalamudPlugins.Shared.Textures;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

internal static class DiagnosticReport
{
    public static string Build(Plugin plugin)
    {
        var sb = new StringBuilder();
        void Section(string title) => sb.Append("\n## ").AppendLine(title);
        void Line(string text) => sb.AppendLine(text);
        void Try(string what, Action action)
        {
            try { action(); }
            catch (Exception ex) { Line($"({what}: could not be read: {ex.GetType().Name}: {ex.Message})"); }
        }

        var ws = plugin.Workspace;
        var cfg = plugin.Configuration;
        Line("# Body Studio diagnostic report");
        Try("versions", () =>
        {
            Line($"Generated: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");
            Line($"Body Studio {Assembly.GetExecutingAssembly().GetName().Version} · Dalamud {typeof(Dalamud.Plugin.IDalamudPluginInterface).Assembly.GetName().Version}");
            Line($"Game {GameVersion()} · client language {Plugin.Data.Language} · interface {Text.Code(Text.Language)} (setting '{cfg.Language}', Dalamud '{Plugin.PluginInterface.UiLanguage}')");
            Line($"OS {Environment.OSVersion}{(IsWine() ? " (Wine)" : string.Empty)} · .NET {Environment.Version} · {Environment.ProcessorCount} cores · UI scale {Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale:F2}");
        });

        Section("Plugins");
        Try("Penumbra", () =>
        {
            var api = plugin.Penumbra.ApiVersion();
            Line($"Penumbra: {(plugin.Penumbra.Available ? "available" : "NOT available")} · API {(api is { } a ? $"{a.Breaking}.{a.Features}" : "no answer")}");
            if (plugin.Penumbra.Available)
            {
                var dir = plugin.Penumbra.ModDirectory();
                Line($"  mod folder: {Redactor.Clean(dir)} ({(Directory.Exists(dir) ? "exists" : "MISSING")})");
                Line($"  your character's collection now: {plugin.Penumbra.PlayerCollection()?.Id.ToString() ?? "none"}");
            }
        });
        Try("installed plugins", () =>
        {
            string[] relevant = { "Penumbra", "Glamourer", "CustomizePlus", "Brio", "Ktisis", "SimpleHeels", "MareSynchronos", "PlayerSync", "Lightless", "Snappy", "Anamnesis" };
            foreach (var p in Plugin.PluginInterface.InstalledPlugins.Where(p => relevant.Any(r => p.InternalName.Contains(r, StringComparison.OrdinalIgnoreCase))).OrderBy(p => p.InternalName))
                Line($"{p.InternalName} {p.Version} {(p.IsLoaded ? "loaded" : "not loaded")}");
        });

        Section("Character");
        Try("character", () =>
        {
            if (Plugin.ObjectTable.LocalPlayer is not { } me)
            {
                Line("not logged in / not loaded");
                return;
            }
            var c = me.Customize;
            if (c.Length >= 26)
                Line($"race {c[0]} · gender {c[1]} · body type {c[2]} · height {c[3]} · tribe {c[4]} · face {c[5]} · skin colour {c[8]} · lip style {c[19]} · lip colour {c[20]} · bust {c[23]} · face paint {c[24]} (colour {c[25]})");
            Line($"customize bytes: {Convert.ToHexString(c)}");
        });

        Section("Reading");
        Try("reading", () =>
        {
            Line($"scanning now: {ws.Scanning} · error: {ws.ScanError ?? "none"} · out of date: {ws.OutOfDate ?? "no"}");
            if (ws.Scan is not { } scan)
            {
                Line("the body has not been read");
                return;
            }
            Line($"read at {ws.LastScanAt:HH:mm:ss} UTC in {ws.LastScanTime.TotalMilliseconds:F0} ms · collection {scan.Collection}");
            Line($"skins {scan.Groups.Count} · face shape {scan.FaceShape} · Customize+ loaded {scan.CustomizePlus}, asked {scan.FaceWithCustomizePlus} · look parts {scan.Look.Count} · face paint {(scan.FacePaint is { } fp ? $"{fp.Width}×{fp.Height}" : "none")}");
            Line($"face sides on their own: asked {plugin.Configuration.SplitFaceSides}, {(scan.FaceSplit is { } split ? split.SharedKey == null ? "yes, by a saved mod" : "yes" : "no")}{(scan.FaceSplitProblem is { } bad ? $" · {bad}" : string.Empty)}");
            Line($"mods saved with Body Studio that are on: {(scan.SavedMods.Count > 0 ? string.Join(", ", scan.SavedMods.Select(m => $"{m.Folder}{(scan.Aside.Contains(m.Folder) ? " (this project's: set aside)" : string.Empty)}")) : "none")} · read for this project: {ws.ReadForProject}");
            if (scan.Colors is { } col)
                Line($"colours: skin {V(col.Skin)} · lips {V(col.Lips)} ×{col.LipOpacity:F2} · hair {V(col.Hair)} · highlight {V(col.Highlight)} ({col.Highlights}) · eyes {V(col.LeftEye)} / {V(col.RightEye)}");
        });

        if (ws.Scan is { } s)
        {
            Section("Skins");
            foreach (var g in s.Groups)
                Try("skin " + g.Key, () => DescribeGroup(sb, g, s.MainFaceKey));
            Section("Notes");
            foreach (var n in s.Notes)
                Line("- " + Redactor.Clean(n));
            Section("Reading, step by step");
            foreach (var d in s.Details)
                Line(Redactor.Clean(d));
        }

        Section("Bodies read so far");
        Try("bodies", () =>
        {
            foreach (var b in ws.OtherBody.Store.Bodies)
                Line($"{(b.Name.Length > 0 ? Redactor.Clean(b.Name) : "the game's own")} · {b.Model} · {b.Triangles} triangles · {string.Join(", ", b.Skins.Select(k => $"{k.Key} [{k.Layout.Id}]"))}");
        });

        Section($"Layers ({ws.Layers.Count}, selected {ws.Editor.SelectedId?.ToString() ?? "none"})");
        Try("layers", () =>
        {
            var painter = ws.Painter;
            for (var i = 0; i < ws.Layers.Count; i++)
            {
                var l = ws.Layers[i];
                var state = new List<string>();
                if (!l.Visible) state.Add("HIDDEN");
                if (l.ImageError != null) state.Add("PICTURE ERROR: " + Redactor.Clean(l.ImageError));
                if (l.NeedsPicture && l.Image == null && l.ImageError == null) state.Add("picture not loaded");
                if (painter.OffSkin.Contains(l.Id)) state.Add("NOT ON THE BODY");
                if (l.Mode == PlacementMode.Uv && ws.Scan != null && ws.Group(l.GroupKey) == null) state.Add("ITS SKIN IS GONE");
                if (l.CheckPlace) state.Add("placed on another body");
                if (l.From.Length > 0) state.Add(ws.OtherBody.Origin(l) != null ? "can be brought from it" : "from a body never read");
                Line($"[{i}] {l.Name} · {l.Kind} · {l.Mode}{(l.Fixed ? " (fixed)" : string.Empty)} · picture {(l.Image is { } im ? $"{im.Width}×{im.Height}" : "-")} · mask {(l.Mask is { } m ? (m.IsFull ? "untouched" : "erased/painted") : "none")}" +
                     (l.Text != null && ws.Texts.Of(l) is var drawing ? $" · text{(drawing.Busy ? " being drawn" : string.Empty)}{(drawing.Problem != null ? ": " + Redactor.Clean(drawing.Problem) : string.Empty)}" : string.Empty) +
                     (state.Count > 0 ? " · " + string.Join(" · ", state) : string.Empty));
                var json = JObject.FromObject(l.Snapshot(), JsonSerializer.Create(new JsonSerializerSettings { ReferenceLoopHandling = ReferenceLoopHandling.Ignore }));
                foreach (var drop in new[] { "Image", "Mask", "ImageError", "TextKey" })
                    json.Remove(drop);
                // What the user writes on their skin is nobody else's business.
                if (json["Text"] is JObject said)
                    said["Text"] = $"({l.Text!.Text.Length} characters)";
                json["ImagePath"] = Redactor.Clean(l.ImagePath);
                Line("    " + json.ToString(Formatting.None));
            }
        });

        Section("Painting, preview and saving");
        Try("state", () =>
        {
            var p = ws.Painter;
            Line($"painter: drafting {p.Drafting} · baking {p.Baking} · revision {p.Revision} · error {p.Error ?? "none"} · off the body {p.OffSkin.Count} · left out {string.Join(", ", p.Dropped.Select(d => $"{d.Key}: {d.Value}"))}");
            foreach (var g in ws.Scan?.Groups ?? new())
                if (SkinGlow.Block(g) is var block && (p.Light(g) != null || block == GlowBlock.Fur))
                    Line($"light: {g.Key} · {(p.Light(g) is { } light ? V(light) : "none")} · its own {(SkinGlow.Own(g) is { } own ? V(own.Value) : "none")}{(block == GlowBlock.None ? string.Empty : $" · can't: {block}")}");
            var pv = ws.Preview;
            Line($"live preview: setting {cfg.LivePreview} (size 1/{cfg.PreviewDivisor}) · on the character {pv.Active} ({pv.Collection}) · last {pv.LastFiles} file(s) at {pv.LastShown:HH:mm:ss} · error {pv.Error ?? "none"}");
            var ex = plugin.Exporter;
            Line($"saving: {ex.Saving} · status {ex.Status ?? "-"}{(ex.StatusIsError ? " (error)" : string.Empty)} · last saved folder '{cfg.LastSavedFolder}' · mod name '{cfg.ModName}' · enable after save {cfg.EnableAfterSave} · .pmp {(cfg.PmpFolder.Length > 0 ? Redactor.Clean(cfg.PmpFolder) + (cfg.PmpWithLayers ? " with layers" : string.Empty) : "no")} · layers kept {cfg.LayersKept}");
        });

        Section("Performance");
        Try("performance", () =>
        {
            foreach (var line in ws.Monitor.Describe())
                Line(line);
        });

        Section("Settings");
        Try("settings", () =>
        {
            var json = JObject.FromObject(cfg);
            foreach (var drop in new[] { "Layers", "ModAuthor", "LastImageFolder", "PmpFolder", "TextLooks", "SavedLooks" })
                json.Remove(drop);
            Line(json.ToString(Formatting.None));
        });

        Section($"Recent log ({DiagLog.Count(DiagLog.Level.Warning)} warning(s))");
        foreach (var e in DiagLog.Snapshot())
        {
            Line($"{e.Utc:HH:mm:ss.fff} {e.Level.ToString().ToUpperInvariant(),-7} {Redactor.Clean(e.Message)}");
            if (e.Exception != null)
                Line("    " + Redactor.Clean(e.Exception));
        }
        return Redactor.CleanLines(sb.ToString());
    }

    private static void DescribeGroup(StringBuilder sb, SkinGroup g, string? mainFace)
    {
        var layout = WetSkin.LayoutOfAny(g.Mask?.GamePath, g.Normal?.GamePath, g.Diffuse?.GamePath);
        sb.AppendLine($"### {g.Key}");
        sb.AppendLine($"slots {string.Join("+", g.Slots)} · layout {layout}{(g.Key == mainFace ? " · main face" : string.Empty)}");
        foreach (var p in g.Parts)
        {
            var tris = p.Surfaces.Sum(x => x.Indices.Length / 3);
            var verts = p.Surfaces.Sum(x => x.Positions.Length);
            var uvs = p.Surfaces.SelectMany(x => x.Uvs).ToList();
            var pos = p.Surfaces.SelectMany(x => x.Positions).ToList();
            var uvRange = uvs.Count == 0 ? "-" : $"u {uvs.Min(u => u.X):F3}..{uvs.Max(u => u.X):F3} v {uvs.Min(u => u.Y):F3}..{uvs.Max(u => u.Y):F3}";
            var box = pos.Count == 0 ? "-" : $"{V(pos.Aggregate(Vector3.Min))}..{V(pos.Aggregate(Vector3.Max))}";
            sb.AppendLine($"  part {p.Slot}: {p.ModelGamePath} -> {Redactor.Clean(p.ModelSource)}{(p.FromGear ? " [FROM GEAR]" : string.Empty)}{(p.GameBodyUnderGear ? " [GAME BODY UNDER GEAR]" : string.Empty)}");
            sb.AppendLine($"    {p.Surfaces.Count} mesh(es), {tris} triangles, {verts} vertices, weights {p.Surfaces.Count(x => x.Skin != null)}/{p.Surfaces.Count}, UV2 {p.Surfaces.Count(x => x.Uvs2 != null)}, {uvRange}, bounds {box}, shape {p.Shape}");
        }
        foreach (var t in new[] { g.Diffuse, g.Normal, g.Mask })
            if (t != null)
                sb.AppendLine($"  {t.Role}: {t.GamePath} -> {Redactor.Clean(t.Source)} · {t.Image.Width}×{t.Image.Height} · mean RGBA {Means(t.Image)}");
        foreach (var m in g.Materials)
        {
            sb.AppendLine($"  material {m.GamePath} -> {Redactor.Clean(m.Source)} · {m.Data.Length} bytes");
            try
            {
                var keys = MtrlEditor.Keys(m.Data);
                var skinType = keys.Where(k => k.Key == MtrlEditor.SkinTypeKey).Select(k => MtrlEditor.SkinTypeName(k.Value)).DefaultIfEmpty("none (face)").First();
                sb.AppendLine($"    skin type {skinType} · keys {string.Join(" ", keys.Select(k => $"{k.Key:X8}={k.Value:X8}"))}");
                sb.AppendLine($"    constants {string.Join(" ", MtrlEditor.Constants(m.Data).Select(c => $"{c.Id:X8}=[{string.Join(",", c.Values.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture)))}]"))}");
            }
            catch (Exception ex)
            {
                sb.AppendLine($"    could not read its keys: {ex.Message}");
            }
        }
    }

    private static string Means(RgbaImage img)
    {
        var px = img.Pixels;
        long r = 0, gr = 0, b = 0, a = 0, n = 0, clear = 0;
        var step = Math.Max(1, px.Length / 4 / 65536) * 4;
        for (var i = 0; i + 3 < px.Length; i += step)
        {
            r += px[i]; gr += px[i + 1]; b += px[i + 2]; a += px[i + 3]; n++;
            if (px[i + 3] < 250) clear++;
        }
        return n == 0 ? "-" : $"{r / n} {gr / n} {b / n} {a / n} · alpha<250 on {100.0 * clear / n:F1}%";
    }

    private static string V(Vector3 v) => string.Create(CultureInfo.InvariantCulture, $"({v.X:F3},{v.Y:F3},{v.Z:F3})");

    private static string GameVersion()
    {
        try { return Plugin.Data.GameData.Repositories.TryGetValue("ffxiv", out var r) ? r.Version : "?"; }
        catch { return "?"; }
    }

    private static bool IsWine()
    {
        try { return Dalamud.Utility.Util.IsWine(); }
        catch { return false; }
    }
}
