using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using ModCurator.Data;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

/// <summary>
/// "At a glance" on Home: numbers about the mods and designs (disk, what is active, what they change, the heaviest,
/// creators, races, designs). Worked out once per analysis, never every frame.
/// </summary>
public sealed partial class MainWindow
{
    private sealed class HomeStats
    {
        public long Bytes;
        public long DriveFree = -1;
        public long DriveSize = -1;
        public string Drive = string.Empty;
        public int Enabled;
        public int Mods;
        public string? Collection;
        public int Files;
        public int WithOptions;
        public int Options;
        public List<(ContentKind Kind, int Count)> Kinds = new();
        public List<ModEntry> Heaviest = new();
        public List<(string Author, int Count, long Bytes)> Authors = new();
        public int NoAuthor;
        public List<(string Race, int Count)> Races = new();
        public int Male, Female, Unisex;
        public List<(string Type, FontAwesomeIcon Icon, Vector4 Color, int Count)> DesignTypes = new();
        public int DesignsWithMods;
        public int Pictures;
        public int Designs;
        public List<(string Mod, int Count)> DesignMods = new();
        public (string Folder, long Bytes) BiggestFolder;
        public ModEntry? MostOptions;
        public int MostOptionsCount;
    }

    private HomeStats? homeStats;
    private Report? homeStatsReport;

    private HomeStats StatsOf(Report report)
    {
        if (homeStats != null && homeStatsReport == report)
            return homeStats;
        homeStatsReport = report;
        var st = new HomeStats();
        if (report.Snapshot.Penumbra is { } p)
        {
            var mods = p.Mods;
            st.Mods = mods.Count;
            st.Bytes = mods.Sum(m => m.Files.Bytes);
            st.Files = mods.Sum(m => m.Files.AllPaths.Count);
            st.WithOptions = mods.Count(m => m.Files.Groups.Count > 0);
            st.Options = mods.Sum(m => m.Files.Groups.Sum(g => g.Options.Count));
            if (p.Collections.FirstOrDefault(c => c.Id == p.PlayerEffective) is { } mine)
            {
                st.Collection = mine.Name;
                st.Enabled = mine.Settings.Values.Count(s => s.Enabled);
            }
            st.Kinds = mods.Where(m => m.Files.Kind != ContentKind.Unknown).GroupBy(m => m.Files.Kind)
                .Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ToList();
            st.Heaviest = mods.Where(m => m.Files.Bytes > 0).OrderByDescending(m => m.Files.Bytes).Take(6).ToList();
            st.Authors = mods.Where(m => m.Files.Author.Trim().Length > 0)
                .GroupBy(m => m.Files.Author.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g => (g.First().Files.Author.Trim(), g.Count(), g.Sum(m => m.Files.Bytes)))
                .OrderByDescending(x => x.Item2).ThenByDescending(x => x.Item3).Take(6).ToList();
            st.NoAuthor = mods.Count(m => m.Files.Author.Trim().Length == 0);
            st.Races = mods.SelectMany(m => m.Files.Races).GroupBy(r => r)
                .Select(g => (GamePaths.RaceName(g.Key), g.Count())).OrderByDescending(x => x.Item2).Take(10).ToList();
            st.Male = mods.Count(m => m.Files.Gender == 'M');
            st.Female = mods.Count(m => m.Files.Gender == 'F');
            st.Unisex = mods.Count(m => m.Files.Gender == null && m.Files.Kind is >= ContentKind.GearHead and <= ContentKind.Accessory);
            st.BiggestFolder = mods.Where(m => m.Folder.Length > 0).GroupBy(m => m.Folder.Split('/')[0], StringComparer.OrdinalIgnoreCase)
                .Select(g => (g.Key, g.Sum(m => m.Files.Bytes))).OrderByDescending(x => x.Item2).FirstOrDefault();
            st.MostOptions = mods.OrderByDescending(m => m.Files.Groups.Sum(g => g.Options.Count)).FirstOrDefault();
            st.MostOptionsCount = st.MostOptions?.Files.Groups.Sum(g => g.Options.Count) ?? 0;
            try
            {
                if (Path.GetPathRoot(p.ModDirectory) is { Length: > 0 } root)
                {
                    var drive = new DriveInfo(root);
                    st.Drive = drive.Name.TrimEnd('\\', '/');
                    st.DriveFree = drive.AvailableFreeSpace;
                    st.DriveSize = drive.TotalSize;
                }
            }
            catch (Exception)
            {
                // Some setups (Wine, network drives) can't tell; the tile just leaves the free space out.
            }
        }
        if (report.Snapshot.Glamourer is { } g)
        {
            st.Designs = g.Designs.Count;
            st.DesignsWithMods = g.Designs.Count(d => d.Mods.Any(a => !a.Remove));
            st.Pictures = g.Designs.Count(d => plugin.Thumbnails.Has(d.Id));
            st.DesignTypes = g.Designs.GroupBy(d => DesignOrganizer.Key(d) ?? "?")
                .Select(x =>
                {
                    var d = x.First();
                    var (icon, color) = DesignLook(d);
                    return (x.Key == "?" ? T("Nothing applied", "No aplica nada") : DesignTypeName(d), icon, color, x.Count());
                })
                .OrderByDescending(x => x.Item4).ToList();
            st.DesignMods = g.Designs.SelectMany(d => d.Mods.Where(a => !a.Remove).Select(a => a.Name).Distinct())
                .GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Select(x => (x.Key, x.Count()))
                .OrderByDescending(x => x.Item2).Take(5).ToList();
        }
        homeStats = st;
        return st;
    }

    private void DrawHomeStats(Report report)
    {
        var st = StatsOf(report);
        ImGui.Spacing();
        Caption(T("At a glance", "De un vistazo"));
        ImGui.Spacing();

        // ---------------------------------------------------------------- tiles
        var full = ImGui.GetContentRegionAvail().X;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var perRow = full < S(620) ? 2 : 4;
        var tileW = MathF.Floor((full - gap * (perRow - 1)) / perRow);
        var tile = 0;
        void NextTile()
        {
            if (tile++ % perRow != 0)
                ImGui.SameLine();
        }

        if (report.Snapshot.Penumbra != null)
        {
            NextTile();
            using (Card(tileW, Teal, false, "hometiles"))
            {
                IconText(FontAwesomeIcon.Hdd, Teal, T("Mods on disk", "Mods en disco"), Muted);
                ImGui.TextColored(Teal, FolderStats.Size(st.Bytes));
                if (st.DriveSize > 0)
                {
                    var used = 1f - (float)st.DriveFree / st.DriveSize;
                    ShareBar(used, used > 0.9f ? Red : used > 0.75f ? Orange : Teal, tileW - CardPad * 2);
                    ImGui.TextColored(Muted, TF("{0} free on {1}", "{0} libres en {1}", FolderStats.Size(st.DriveFree), st.Drive));
                    Tooltip(TF("The drive of Penumbra's mod folder is {0:0}% full ({1} of {2}).", "La unidad de la carpeta de mods de Penumbra está al {0:0}% ({1} de {2}).",
                               used * 100, FolderStats.Size(st.DriveSize - st.DriveFree), FolderStats.Size(st.DriveSize)));
                }
                else if (st.Mods > 0)
                    ImGui.TextColored(Muted, TF("{0} per mod on average", "{0} por mod de media", FolderStats.Size(st.Bytes / st.Mods)));
            }

            NextTile();
            using (Card(tileW, Green, false, "hometiles"))
            {
                IconText(FontAwesomeIcon.ToggleOn, Green, T("Active for you", "Activos para ti"), Muted);
                ImGui.TextColored(Green, $"{st.Enabled} / {st.Mods}");
                ShareBar(st.Mods > 0 ? (float)st.Enabled / st.Mods : 0, Green, tileW - CardPad * 2);
                ImGui.TextColored(Muted, st.Collection != null ? TF("in {0}", "en {0}", st.Collection) : T("no collection for you", "sin colección para ti"));
            }

            NextTile();
            using (Card(tileW, Blue, false, "hometiles"))
            {
                IconText(FontAwesomeIcon.ExchangeAlt, Blue, T("Game files replaced", "Archivos del juego cambiados"), Muted);
                ImGui.TextColored(Blue, st.Files.ToString("N0"));
                ImGui.TextColored(Muted, TF("{0} mods with options · {1} options", "{0} mods con opciones · {1} opciones", st.WithOptions, st.Options));
            }
        }
        if (report.Snapshot.Glamourer != null)
        {
            NextTile();
            using (Card(tileW, GlamourerColor, false, "hometiles"))
            {
                IconText(FontAwesomeIcon.Tshirt, GlamourerColor, T("Designs with mods", "Diseños con mods"), Muted);
                ImGui.TextColored(GlamourerColor, $"{st.DesignsWithMods} / {st.Designs}");
                // Pictures change without a new analysis: counted live (cheap, the thumbnail cache knows).
                st.Pictures = report.Snapshot.Glamourer?.Designs.Count(d => plugin.Thumbnails.Has(d.Id)) ?? 0;
                ShareBar(st.Designs > 0 ? (float)st.Pictures / st.Designs : 0, Pink, tileW - CardPad * 2);
                ImGui.TextColored(Muted, TF("{0} with a wardrobe picture", "{0} con foto en el vestidor", st.Pictures));
            }
        }

        // ---------------------------------------------------------------- panels
        ImGui.Spacing();
        var cols = full < S(620) ? 1 : 2;
        var panelW = MathF.Floor((full - gap * (cols - 1)) / cols);
        var panels = new List<(string Id, FontAwesomeIcon Icon, Vector4 Color, string Title, string Summary, Action Body)>();

        if (report.Snapshot.Penumbra is { } pen)
        {
            if (st.Kinds.Count > 0)
                panels.Add(("kinds", FontAwesomeIcon.ChartBar, Purple, T("What your mods change", "Qué cambian tus mods"),
                            TF("{0} kinds", "{0} tipos", st.Kinds.Count), () =>
                {
                    var most = st.Kinds[0].Count;
                    foreach (var (kind, count) in st.Kinds.Take(7))
                        BarLine(GamePaths.KindName(kind), count.ToString(), (float)count / most, TypeColor(GamePaths.KindName(kind)), panelW);
                    if (st.Kinds.Count > 7)
                        ImGui.TextColored(Muted, TF("…and {0} more kinds", "…y {0} tipos más", st.Kinds.Count - 7));
                }));

            if (st.Heaviest.Count > 0)
                panels.Add(("heavy", FontAwesomeIcon.WeightHanging, Orange, T("Heaviest mods", "Mods más pesados"),
                            FolderStats.Size(st.Heaviest[0].Files.Bytes), () =>
                {
                    var most = st.Heaviest[0].Files.Bytes;
                    foreach (var m in st.Heaviest)
                        if (BarLine(m.Name, FolderStats.Size(m.Files.Bytes), (float)m.Files.Bytes / most, Orange, panelW, m.Dir,
                                    TF("{0}\nClick to open it in Penumbra.", "{0}\nClic para abrirlo en Penumbra.", m.Path)))
                            plugin.Penumbra.OpenMod(m.Dir, m.Name);
                    if (st.BiggestFolder.Bytes > 0)
                        ImGui.TextColored(Muted, TF("Heaviest folder: {0} ({1})", "Carpeta más pesada: {0} ({1})", st.BiggestFolder.Folder, FolderStats.Size(st.BiggestFolder.Bytes)));
                }));

            if (st.Authors.Count > 0)
                panels.Add(("authors", FontAwesomeIcon.PaintBrush, Accent, T("Your favourite creators", "Tus creadores favoritos"), st.Authors[0].Author, () =>
                {
                    var most = st.Authors[0].Count;
                    foreach (var (author, count, bytes) in st.Authors)
                        BarLine(author, TF("{0} mods", "{0} mods", count), (float)count / most, Accent, panelW, null,
                                TF("{0} mods · {1}", "{0} mods · {1}", count, FolderStats.Size(bytes)));
                    if (st.NoAuthor > 0)
                        ImGui.TextColored(Muted, TF("{0} mods don't say who made them", "{0} mods no dicen quién los hizo", st.NoAuthor));
                }));

            if (st.Races.Count > 0 || st.Male + st.Female + st.Unisex > 0)
                panels.Add(("races", FontAwesomeIcon.Users, Pink, T("Races and bodies", "Razas y cuerpos"), $"♂ {st.Male} · ♀ {st.Female}", () =>
                {
                    Chip(TF("{0} male", "{0} masculinos", st.Male), Blue, FontAwesomeIcon.Mars);
                    Chip(TF("{0} female", "{0} femeninos", st.Female), Pink, FontAwesomeIcon.Venus, true);
                    Chip(TF("{0} gear for both", "{0} de ropa para ambos", st.Unisex), Teal, FontAwesomeIcon.VenusMars, true);
                    Tooltip(T("Read from each mod's files (and its name when the files don't tell).", "Leído de los archivos de cada mod (y de su nombre cuando los archivos no lo dicen)."));
                    if (st.Races.Count > 0)
                    {
                        ImGui.Spacing();
                        ImGui.TextColored(Muted, T("Races your hair, face and body mods are for:", "Razas para las que son tus mods de pelo, cara y cuerpo:"));
                        var first = true;
                        foreach (var (race, count) in st.Races)
                        {
                            Chip($"{race} · {count}", Purple, null, !first, "race" + race);
                            first = false;
                        }
                    }
                    var played = plugin.Configuration.PlayedRaces.Count;
                    if (played > 0)
                        ImGui.TextColored(Muted, TF("You play {0} races (Settings).", "Juegas {0} razas (Ajustes).", played));
                }));

            if (st.MostOptions is { } mo && st.MostOptionsCount > 1)
                panels.Add(("facts", FontAwesomeIcon.Star, Teal, T("Fun facts", "Curiosidades"), string.Empty, () =>
                {
                    Fact(FontAwesomeIcon.SlidersH, TF("The mod with most options is {0}: {1} options.", "El mod con más opciones es {0}: {1} opciones.", mo.Name, st.MostOptionsCount));
                    if (st.Mods > 0)
                        Fact(FontAwesomeIcon.BalanceScale, TF("An average mod weighs {0} and changes {1} game files.", "Un mod medio pesa {0} y cambia {1} archivos del juego.",
                                                              FolderStats.Size(st.Bytes / st.Mods), st.Files / st.Mods));
                    Fact(FontAwesomeIcon.LayerGroup, TF("{0} collections, the biggest with {1} mods enabled.", "{0} colecciones, la mayor con {1} mods activos.",
                                                        pen.Collections.Count, pen.Collections.Count == 0 ? 0 : pen.Collections.Max(c => c.Settings.Values.Count(s => s.Enabled))));
                    if (st.Collection != null && st.Mods > st.Enabled)
                        Fact(FontAwesomeIcon.Moon, TF("{0} mods rest in your library without being used by you.", "{0} mods descansan en tu biblioteca sin que los uses.", st.Mods - st.Enabled));
                }));
        }

        if (report.Snapshot.Glamourer != null && st.DesignTypes.Count > 0)
            panels.Add(("designs", FontAwesomeIcon.Swatchbook, GlamourerColor, T("Your designs", "Tus diseños"), TF("{0} designs", "{0} diseños", st.Designs), () =>
            {
                var first = true;
                foreach (var (type, icon, color, count) in st.DesignTypes)
                {
                    Chip($"{type} · {count}", color, icon, !first, "dt" + type);
                    first = false;
                }
                if (st.DesignMods.Count > 0)
                {
                    ImGui.Spacing();
                    ImGui.TextColored(Muted, T("Mods your designs use most:", "Mods que más usan tus diseños:"));
                    var most = st.DesignMods[0].Count;
                    foreach (var (mod, count) in st.DesignMods)
                        BarLine(mod, TF("{0} designs", "{0} diseños", count), (float)count / most, Pink, panelW);
                }
            }));

        // Masonry: each card as tall as its content, placed in the column that is shortest so far (heights from the
        // last frame), so the columns stay even without stretching any card.
        var columns = Enumerable.Range(0, cols).Select(_ => new List<int>()).ToList();
        var filled = new float[cols];
        for (var k = 0; k < panels.Count; k++)
        {
            var c = Array.IndexOf(filled, filled.Min());
            columns[c].Add(k);
            filled[c] += panelHeights.TryGetValue(panels[k].Id, out var ph) ? ph : S(120);
        }
        for (var c = 0; c < cols; c++)
        {
            if (c > 0)
                ImGui.SameLine();
            ImGui.BeginGroup();
            foreach (var k in columns[c])
            {
                var (id, icon, color, title, summary, body) = panels[k];
                HomePanel(id, icon, color, title, summary, panelW, body);
                panelHeights[id] = ImGui.GetItemRectSize().Y + ImGui.GetStyle().ItemSpacing.Y;
            }
            ImGui.Dummy(new Vector2(panelW, 0));
            ImGui.EndGroup();
        }
    }

    /// <summary>Height of each Home panel last frame, to place the next frame's in the shortest column.</summary>
    private readonly Dictionary<string, float> panelHeights = new();

    /// <summary>A Home card with a title that folds it (remembered); folded, it shows a one-line summary.</summary>
    private void HomePanel(string id, FontAwesomeIcon icon, Vector4 color, string title, string summary, float width, Action body)
    {
        var folded = plugin.Configuration.HomeFolded.Contains(id);
        using (Card(width, color))
        {
            using var pid = ImRaii.PushId("panel" + id);
            var p = ImGui.GetCursorScreenPos();
            var inner = width - CardPad * 2;
            var lineH = ImGui.GetTextLineHeight();
            if (ImGui.InvisibleButton("##fold", new Vector2(inner, lineH)))
            {
                if (!plugin.Configuration.HomeFolded.Add(id))
                    plugin.Configuration.HomeFolded.Remove(id);
                plugin.SaveConfig();
            }
            var hovered = ImGui.IsItemHovered();
            Tooltip(folded ? T("Show", "Mostrar") : T("Fold", "Plegar"));
            var dl = ImGui.GetWindowDrawList();
            float iw;
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                iw = ImGui.CalcTextSize(icon.ToIconString()).X;
                dl.AddText(p, ImGui.GetColorU32(color), icon.ToIconString());
                var chevron = (folded ? FontAwesomeIcon.ChevronRight : FontAwesomeIcon.ChevronDown).ToIconString();
                dl.AddText(new Vector2(p.X + inner - ImGui.CalcTextSize(chevron).X, p.Y), ImGui.GetColorU32(hovered ? color : Muted), chevron);
            }
            var tx = p.X + iw + S(8);
            dl.AddText(new Vector2(tx, p.Y), ImGui.GetColorU32(ImGuiCol.Text), title);
            if (folded && summary.Length > 0)
            {
                var sx = tx + ImGui.CalcTextSize(title).X + S(10);
                dl.AddText(new Vector2(sx, p.Y), ImGui.GetColorU32(Muted), Fit(summary, p.X + inner - sx - S(24)));
            }
            if (!folded)
            {
                ImGui.Dummy(new Vector2(0, S(2)));
                body();
            }
        }
    }

    /// <summary>A name, a bar and a value on one line inside a card; true when the name is clicked (with an id).</summary>
    private static bool BarLine(string name, string value, float share, Vector4 color, float cardWidth, string? id = null, string? tip = null)
    {
        var inner = cardWidth - CardPad * 2;
        var nameW = MathF.Floor(inner * 0.42f);
        var valueW = ImGui.CalcTextSize(value).X;
        var barW = Math.Max(S(30), inner - nameW - valueW - S(20));
        var start = ImGui.GetCursorPosX();
        var p = ImGui.GetCursorScreenPos();
        var shown = Fit(name, nameW - S(6));
        var lineH = ImGui.GetTextLineHeight();
        var clicked = false;
        bool hovered;
        if (id != null)
        {
            clicked = ImGui.InvisibleButton($"##bar{id}", new Vector2(nameW - S(6), lineH));
            hovered = ImGui.IsItemHovered();
            ImGui.GetWindowDrawList().AddText(p, ImGui.GetColorU32(hovered ? color : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]), shown);
        }
        else
        {
            ImGui.TextUnformatted(shown);
            hovered = ImGui.IsItemHovered();
        }
        if (hovered && (tip != null || shown != name))
            ImGui.SetTooltip(tip ?? name);
        ImGui.SameLine(start + nameW);
        ShareBar(share, color, barW);
        ImGui.SameLine(start + nameW + barW + S(10));
        ImGui.TextColored(Muted, value);
        return clicked;
    }

    /// <summary>One line of the fun facts: an icon and a wrapped sentence.</summary>
    private static void Fact(FontAwesomeIcon icon, string text)
    {
        Icon(icon, Teal with { W = 0.8f });
        ImGui.SameLine(0, S(8));
        ImGui.TextUnformatted(text);
    }
}
