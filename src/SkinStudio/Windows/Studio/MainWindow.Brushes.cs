using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// Picture brushes, as in Photoshop or Procreate: tips imported from the user's own brush files (.abr, .brushset,
/// .sut, pictures, zips of them), a picker with their pictures, each tip's settings (spacing, angle, jitter,
/// scatter…) and a stroke preview that shows what the brush paints before painting.
/// </summary>
internal sealed partial class MainWindow
{
    private const string BrushPickerPopup = "##brushPicker";
    private string brushFilter = string.Empty;
    private string? brushNotice;
    private bool brushNoticeBad;
    /// <summary>The pack shown in the picker (null: all of them).</summary>
    private string? brushPack;
    /// <summary>Tips ticked in the picker (to delete several at once).</summary>
    private readonly HashSet<string> brushTicked = new();
    private bool brushSelecting;
    /// <summary>A delete button pressed once, waiting for the second press (what, and until when).</summary>
    private (string What, long Until)? brushArmed;
    private string? packRenaming;
    private string packNewName = string.Empty;

    private IDalamudTextureWrap? strokePreview;
    private string strokePreviewKey = string.Empty;

    /// <summary>The picture tip in use, when the picture brush is chosen and the tip is in the library.</summary>
    private BrushStamp? CurrentStamp => Cfg.BrushTip == BrushTip.Image ? Ws.Brushes.Find(Cfg.BrushStampId) : null;

    private static string BrushFilter =>
        T("Brushes", "Pinceles") + "{" + string.Join(',', BrushImport.Extensions) + "}";

    /// <summary>The picture tip row: the tip in use, the picker, import.</summary>
    private void DrawStampPicker()
    {
        var lib = Ws.Brushes;
        var stamp = CurrentStamp;
        if (lib.Tips.Count == 0)
        {
            Ui.Hint(T("Import brushes from your painting programs: Photoshop (.abr), Procreate (.brushset, .brush), Clip Studio (.sut), plain pictures (PNG, JPG, ZBrush alphas) or zips of them. They stay in your Body Studio folder.",
                      "Importa pinceles de tus programas de dibujo: Photoshop (.abr), Procreate (.brushset, .brush), Clip Studio (.sut), imágenes (PNG, JPG, alphas de ZBrush) o zips con ellos. Se guardan en tu carpeta de Body Studio."));
            ImportBrushesButton();
            ImGui.SameLine();
            TextBrushButton();
            DrawBrushNotice();
            return;
        }
        if (stamp == null)
        {
            stamp = lib.Tips[0];
            Cfg.BrushStampId = stamp.Id;
        }
        var side = S(40);
        var pos = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton("##tipNow", new Vector2(side, side)))
            ImGui.OpenPopup(BrushPickerPopup);
        DrawThumb(ImGui.GetWindowDrawList(), stamp, pos, side, ImGui.IsItemHovered());
        Tooltip(T("Choose another brush", "Elegir otro pincel"));
        ImGui.SameLine();
        using (ImRaii.Group())
        {
            ImGui.TextUnformatted(stamp.Name);
            using (ImRaii.PushColor(ImGuiCol.Text, Ui.Muted))
                ImGui.TextUnformatted(stamp.Pack.Length > 0 && stamp.Pack != Path.GetFileNameWithoutExtension(stamp.Source) ? $"{stamp.Pack} · {stamp.Source}" : stamp.Source);
            if (Ui.Button(FontAwesomeIcon.ThLarge, T("Brushes…", "Pinceles…")))
                ImGui.OpenPopup(BrushPickerPopup);
            ImGui.SameLine();
            TextBrushButton();
        }
        DrawBrushPicker();
        DrawBrushNotice();
    }

    private void ImportBrushesButton()
    {
        using var off = ImRaii.Disabled(Ws.Brushes.Importing);
        if (Ui.Button(FontAwesomeIcon.FileImport, Ws.Brushes.Importing ? T("Importing…", "Importando…") : T("Import brushes", "Importar pinceles")))
            fileDialog.OpenFileDialog(T("Import brushes", "Importar pinceles"), BrushFilter, (ok, files) =>
            {
                if (!ok || files.Count == 0)
                    return;
                Cfg.LastImageFolder = Path.GetDirectoryName(files[0]) ?? string.Empty;
                _ = ImportBrushes(Ws.Brushes.Import(files));
            }, 64, StartFolder, true);
        Tooltip(T("Photoshop .abr, Procreate .brushset and .brush, Clip Studio .sut, pictures, and zip, RAR or 7z files of them (no need to extract). Each file becomes a pack.",
                  "Photoshop .abr, Procreate .brushset y .brush, Clip Studio .sut, imágenes, y archivos zip, RAR o 7z con ellos (sin extraer). Cada archivo es un paquete."));
        ImGui.SameLine();
        if (Ui.Button(FontAwesomeIcon.FolderOpen, T("Import a folder", "Importar una carpeta")))
            fileDialog.OpenFolderDialog(T("Import a folder of brushes", "Importar una carpeta de pinceles"), (ok, folder) =>
            {
                if (!ok || string.IsNullOrEmpty(folder))
                    return;
                Cfg.LastImageFolder = folder;
                _ = ImportBrushes(Ws.Brushes.ImportFolder(folder));
            }, StartFolder);
        Tooltip(T("Every brush file in a folder: each subfolder becomes a pack with its name (the folder the brush sorting tool makes, for example). Brushes already imported are skipped.",
                  "Todos los pinceles de una carpeta: cada subcarpeta es un paquete con su nombre (por ejemplo, la carpeta que crea la herramienta para ordenar pinceles). Los ya importados se saltan."));
    }

    private async Task ImportBrushes(Task<BrushLibrary.ImportResult> import)
    {
        try
        {
            var (added, already, problems) = await import;
            if (added.Count > 0)
            {
                Cfg.BrushTip = BrushTip.Image;
                Cfg.BrushStampId = added[0].Id;
                brushPack = added[0].Pack;
                plugin.SaveConfig();
            }
            var lines = new List<string>
            {
                added.Count == 0 && already == 0
                    ? T("No brush could be imported.", "No se pudo importar ningún pincel.")
                    : TF("{0} brushes imported in {1} packs.", "{0} pinceles importados en {1} paquetes.", added.Count, added.Select(t => t.Pack).Distinct().Count()),
            };
            if (already > 0)
                lines.Add(TF("{0} were already in the library and were skipped.", "{0} ya estaban en la biblioteca y se saltaron.", already));
            lines.AddRange(problems.Take(6).Select(ProblemText));
            if (problems.Count > 6)
                lines.Add(TF("…and {0} more.", "…y {0} más.", problems.Count - 6));
            brushNotice = string.Join("\n", lines);
            brushNoticeBad = added.Count == 0 && already == 0;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Body Studio: brush import failed");
            brushNotice = T("The brushes could not be imported: ", "No se pudieron importar los pinceles: ") + ex.Message;
            brushNoticeBad = true;
        }
    }

    private static string ProblemText(BrushProblem p) => p.Kind switch
    {
        BrushProblemKind.ClipStudio => TF("{0}: no picture tip in it (a round Clip Studio brush; use the round tip).",
                                          "{0}: no lleva punta de imagen (un pincel redondo de Clip Studio; usa la punta redonda).", p.File),
        BrushProblemKind.Archive => TF("{0}: the archive could not be opened (damaged, or it has a password): {1}",
                                       "{0}: no se pudo abrir el archivo comprimido (dañado o con contraseña): {1}", p.File, p.Detail),
        BrushProblemKind.AbrVersion => TF("{0}: a Photoshop brush file of a version that isn't read ({1}).",
                                          "{0}: un archivo de pinceles de Photoshop de una versión que no se lee ({1}).", p.File, p.Detail),
        BrushProblemKind.AbrNoPictures => TF("{0}: only Photoshop's round (computed) brushes, no picture tips.",
                                             "{0}: solo pinceles redondos (calculados) de Photoshop, sin puntas de imagen.", p.File),
        BrushProblemKind.ProcreateBuiltIn => TF("{0}: {1} brushes use Procreate's own built-in shapes, which aren't in the file.",
                                                "{0}: {1} pinceles usan formas propias de Procreate, que no van en el archivo.", p.File, p.Detail),
        _ => TF("{0}: could not be read ({1}).", "{0}: no se pudo leer ({1}).", p.File, p.Detail),
    };

    private void DrawBrushNotice()
    {
        if (brushNotice == null)
            return;
        using (ImRaii.PushColor(ImGuiCol.Text, brushNoticeBad ? Ui.Warning : Ui.Muted))
            ImGui.TextWrapped(brushNotice);
        if (ImGui.IsItemClicked())
            brushNotice = null;
        Tooltip(T("Click to hide.", "Clic para ocultar."));
    }

    private void DrawThumb(ImDrawListPtr dl, BrushStamp t, Vector2 pos, float side, bool hot, bool on = false)
    {
        dl.AddRectFilled(pos, pos + new Vector2(side), ImGui.GetColorU32(hot ? new Vector4(0.24f, 0.25f, 0.3f, 1f) : new Vector4(0.13f, 0.13f, 0.16f, 1f)), S(4));
        if (Ws.Brushes.Thumb(t) is { } wrap)
            dl.AddImage(wrap.Handle, pos + new Vector2(S(3)), pos + new Vector2(side - S(3)));
        if (on)
            dl.AddRect(pos, pos + new Vector2(side), ImGui.GetColorU32(Ui.Accent), S(4), ImDrawFlags.None, S(2));
    }

    /// <summary>A delete button that asks for a second press within a few seconds. True on the second press.</summary>
    private bool ConfirmButton(string what, string label, string confirm, string tip)
    {
        var armed = brushArmed is { } a && a.What == what && a.Until > Environment.TickCount64;
        if (Ui.Button(FontAwesomeIcon.Trash, armed ? confirm : label, tint: Ui.Danger))
        {
            if (armed)
            {
                brushArmed = null;
                return true;
            }
            brushArmed = (what, Environment.TickCount64 + 4000);
        }
        Tooltip(armed ? T("Press again to delete. Deleted brushes can be imported again from their files.", "Pulsa otra vez para borrar. Los pinceles borrados se pueden volver a importar de sus archivos.") : tip);
        return false;
    }

    /// <summary>
    /// The picker: packs on the left, their tips as pictures on the right; search, import (files or a folder),
    /// and delete one tip, the ticked ones, a pack or everything.
    /// </summary>
    private void DrawBrushPicker()
    {
        ImGui.SetNextWindowSizeConstraints(Ui.S(520, 300), Ui.S(900, 760));
        using var popup = ImRaii.Popup(BrushPickerPopup);
        if (!popup)
            return;
        var lib = Ws.Brushes;
        var packs = lib.Packs();
        if (brushPack != null && packs.All(p => p.Pack != brushPack))
            brushPack = null;
        brushTicked.RemoveWhere(id => lib.Find(id) == null);

        ImGui.SetNextItemWidth(S(180));
        ImGui.InputTextWithHint("##brushFilter", T("Find a brush", "Buscar un pincel"), ref brushFilter, 64);
        ImGui.SameLine();
        ImportBrushesButton();
        DrawBrushNotice();

        // ---- packs
        var listH = S(400);
        using (var left = ImRaii.Child("##packs", new Vector2(S(190), listH), true))
        {
            if (left)
            {
                if (ImGui.Selectable(TF("All brushes ({0})", "Todos los pinceles ({0})", lib.Tips.Count), brushPack == null))
                    brushPack = null;
                ImGui.Separator();
                foreach (var (pack, list) in packs)
                {
                    using var pid = ImRaii.PushId("pack" + pack);
                    if (packRenaming == pack)
                    {
                        ImGui.SetNextItemWidth(-1);
                        if (ImGui.IsWindowAppearing() || !ImGui.IsAnyItemActive())
                            ImGui.SetKeyboardFocusHere();
                        if (ImGui.InputText("##rename", ref packNewName, 80, ImGuiInputTextFlags.EnterReturnsTrue))
                        {
                            lib.RenamePack(pack, packNewName);
                            if (brushPack == pack)
                                brushPack = packNewName.Trim();
                            packRenaming = null;
                        }
                        if (ImGui.IsItemDeactivated())
                            packRenaming = null;
                        continue;
                    }
                    if (ImGui.Selectable($"{(pack.Length > 0 ? pack : "?")}  ({list.Count})", brushPack == pack))
                        brushPack = pack;
                    using var ctx = ImRaii.ContextPopupItem("##packMenu");
                    if (ctx)
                    {
                        if (ImGui.Selectable(T("Rename", "Renombrar")))
                        {
                            packRenaming = pack;
                            packNewName = pack;
                        }
                        if (ImGui.Selectable(TF("Delete this pack ({0} brushes)", "Borrar este paquete ({0} pinceles)", list.Count)))
                            lib.Remove(list);
                    }
                }
            }
        }
        ImGui.SameLine();

        // ---- tips
        var shown = lib.Tips.Where(t => (brushPack == null || t.Pack == brushPack) &&
                                        (brushFilter.Length == 0 || t.Name.Contains(brushFilter, StringComparison.OrdinalIgnoreCase) ||
                                         t.Pack.Contains(brushFilter, StringComparison.OrdinalIgnoreCase) ||
                                         t.Source.Contains(brushFilter, StringComparison.OrdinalIgnoreCase)))
                            .OrderBy(t => t.Pack, StringComparer.CurrentCultureIgnoreCase).ToList();
        var side = S(56);
        var gap = S(4);
        var gridW = S(480);
        using (var right = ImRaii.Child("##tips", new Vector2(gridW, listH), true))
        {
            if (right)
            {
                var perRow = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + gap) / (side + gap)));
                BrushStamp? remove = null;
                string? group = null;
                var col = 0;
                foreach (var t in shown)
                {
                    // With every pack shown, each starts with its name on a new row.
                    if (brushPack == null && t.Pack != group)
                    {
                        group = t.Pack;
                        if (col > 0)
                            ImGui.NewLine();
                        using (ImRaii.PushColor(ImGuiCol.Text, Ui.Accent))
                            ImGui.TextUnformatted(group.Length > 0 ? group : "?");
                        col = 0;
                    }
                    if (col > 0)
                        ImGui.SameLine(0, gap);
                    using var id = ImRaii.PushId(t.Id);
                    var pos = ImGui.GetCursorScreenPos();
                    var ticked = brushTicked.Contains(t.Id);
                    if (ImGui.InvisibleButton("##t", new Vector2(side)))
                    {
                        if (brushSelecting || ImGui.GetIO().KeyCtrl)
                        {
                            if (!brushTicked.Remove(t.Id))
                                brushTicked.Add(t.Id);
                        }
                        else
                        {
                            Cfg.BrushStampId = t.Id;
                            Cfg.BrushTip = BrushTip.Image;
                            plugin.SaveConfig();
                            ImGui.CloseCurrentPopup();
                        }
                    }
                    var dl = ImGui.GetWindowDrawList();
                    DrawThumb(dl, t, pos, side, ImGui.IsItemHovered(), t.Id == Cfg.BrushStampId);
                    if (ticked)
                    {
                        dl.AddRect(pos, pos + new Vector2(side), ImGui.GetColorU32(Ui.Danger), S(4), ImDrawFlags.None, S(2.5f));
                        using (ImRaii.PushFont(UiBuilder.IconFont))
                            dl.AddText(pos + new Vector2(S(4), S(2)), ImGui.GetColorU32(Ui.Danger), FontAwesomeIcon.CheckSquare.ToIconString());
                    }
                    if (ImGui.IsItemHovered())
                        Tooltip($"{t.Name}\n{t.Pack} · {t.Source} · {t.Width}×{t.Height}\n" +
                                T("Click: use it. Ctrl+click: tick it. Right click: more.", "Clic: usarlo. Ctrl+clic: marcarlo. Clic derecho: más."));
                    using (var ctx = ImRaii.ContextPopupItem("##tipMenu"))
                    {
                        if (ctx)
                        {
                            ImGui.TextUnformatted(t.Name);
                            ImGui.Separator();
                            if (ImGui.Selectable(T("Duplicate (to keep other settings)", "Duplicar (para guardar otros ajustes)")))
                                Cfg.BrushStampId = lib.Duplicate(t, t.Name + " 2").Id;
                            if (ImGui.Selectable(ticked ? T("Untick", "Desmarcar") : T("Tick", "Marcar")))
                            {
                                if (!brushTicked.Remove(t.Id))
                                    brushTicked.Add(t.Id);
                            }
                            if (ImGui.Selectable(T("Delete", "Borrar")))
                                remove = t;
                        }
                    }
                    col = (col + 1) % perRow;
                }
                if (remove != null)
                    lib.Remove(remove);
                if (shown.Count == 0)
                    Ui.Hint(lib.Tips.Count == 0 ? T("No brushes yet: import some above.", "Aún no hay pinceles: importa algunos arriba.")
                                                : T("No brush matches.", "Ningún pincel coincide."));
            }
        }

        // ---- ticking and deleting
        if (ImGui.Checkbox(T("Tick to delete", "Marcar para borrar"), ref brushSelecting) && !brushSelecting)
            brushTicked.Clear();
        Tooltip(T("While on, a click ticks a brush instead of using it (Ctrl+click always ticks).", "Mientras está activo, un clic marca un pincel en vez de usarlo (Ctrl+clic siempre marca)."));
        ImGui.SameLine();
        if (Ui.Button(FontAwesomeIcon.CheckDouble, T("Tick all shown", "Marcar todos los visibles")))
        {
            brushSelecting = true;
            brushTicked.UnionWith(shown.Select(t => t.Id));
        }
        if (brushTicked.Count > 0)
        {
            ImGui.SameLine();
            if (Ui.Button(FontAwesomeIcon.Times, T("Untick", "Desmarcar")))
                brushTicked.Clear();
            ImGui.SameLine();
            if (ConfirmButton("ticked", TF("Delete ticked ({0})", "Borrar marcados ({0})", brushTicked.Count),
                              TF("Sure? Delete {0}", "¿Seguro? Borrar {0}", brushTicked.Count),
                              T("Deletes the ticked brushes.", "Borra los pinceles marcados.")))
            {
                lib.Remove(lib.Tips.Where(t => brushTicked.Contains(t.Id)).ToList());
                brushTicked.Clear();
            }
        }
        if (brushPack != null && packs.FirstOrDefault(p => p.Pack == brushPack) is { Tips: { } packTips })
        {
            if (ConfirmButton("pack", TF("Delete pack ({0})", "Borrar paquete ({0})", packTips.Count),
                              TF("Sure? Delete {0}", "¿Seguro? Borrar {0}", packTips.Count),
                              T("Deletes every brush of this pack.", "Borra todos los pinceles de este paquete.")))
                lib.Remove(packTips);
            ImGui.SameLine();
        }
        using (ImRaii.Disabled(lib.Tips.Count == 0))
            if (ConfirmButton("all", T("Delete all brushes", "Borrar todos los pinceles"),
                              TF("Sure? Delete all {0}", "¿Seguro? Borrar los {0}", lib.Tips.Count),
                              T("Empties the brush library.", "Vacía la biblioteca de pinceles.")))
            {
                lib.Remove(lib.Tips.ToList());
                brushTicked.Clear();
            }
    }

    // ------------------------------------------------------------------ tip settings

    /// <summary>The settings of the picture tip in use, like Photoshop's brush settings.</summary>
    private void DrawStampSettings(BrushStamp t, float w)
    {
        if (!ImGui.CollapsingHeader(T("Brush settings", "Ajustes del pincel") + "##stampSettings"))
            return;
        var changed = false;
        void Slider(string label, string help, float value, float min, float max, string format, Action<float> set, ImGuiSliderFlags flags = ImGuiSliderFlags.None)
        {
            ImGui.SetNextItemWidth(w);
            if (ImGui.SliderFloat(label, ref value, min, max, format, flags))
                set(value);
            changed |= ImGui.IsItemDeactivatedAfterEdit();
            Tooltip(help);
        }
        Slider(T("Spacing", "Espaciado"), T("Distance between two prints of the tip, as a share of its size: low for a solid line, above 1 for separate prints.",
                                            "Distancia entre dos impresiones de la punta, en proporción a su tamaño: bajo para una línea continua, más de 1 para impresiones sueltas."),
               t.Spacing, 0.02f, 3f, "%.2f", v => t.Spacing = v, ImGuiSliderFlags.Logarithmic);
        Slider(T("Angle", "Ángulo"), T("Turns the tip.", "Gira la punta."), t.Angle, -180f, 180f, "%.0f°", v => t.Angle = v);
        var follow = t.FollowStroke;
        if (ImGui.Checkbox(T("Follow the stroke", "Seguir el trazo"), ref follow))
        {
            t.FollowStroke = follow;
            changed = true;
        }
        Tooltip(T("The tip turns with the direction you paint in: chains, braids, stitches and lace follow the line.",
                  "La punta gira con la dirección en la que pintas: cadenas, trenzas, puntadas y encaje siguen la línea."));
        ImGui.SameLine();
        var flip = t.FlipJitter;
        if (ImGui.Checkbox(T("Random flip", "Volteo al azar"), ref flip))
        {
            t.FlipJitter = flip;
            changed = true;
        }
        Tooltip(T("Each print may be flipped left to right, so repeats look less alike.", "Cada impresión puede voltearse, para que las repeticiones se parezcan menos."));
        Slider(T("Angle jitter", "Variación de ángulo"), T("Turns each print at random: 1 any angle (leaves, petals, sparkles).", "Gira cada impresión al azar: 1 cualquier ángulo (hojas, pétalos, destellos)."),
               t.AngleJitter, 0f, 1f, "%.2f", v => t.AngleJitter = v);
        Slider(T("Size jitter", "Variación de tamaño"), T("Makes each print smaller at random.", "Hace cada impresión más pequeña al azar."),
               t.SizeJitter, 0f, 1f, "%.2f", v => t.SizeJitter = v);
        Slider(T("Scatter", "Dispersión"), T("Throws each print off the line, across it, up to this many tip sizes.", "Aparta cada impresión de la línea, a los lados, hasta estos tamaños de punta."),
               t.Scatter, 0f, 2f, "%.2f", v => t.Scatter = v);
        var count = t.Count;
        ImGui.SetNextItemWidth(w);
        if (ImGui.SliderInt(T("Count", "Cantidad"), ref count, 1, 16))
            t.Count = count;
        changed |= ImGui.IsItemDeactivatedAfterEdit();
        Tooltip(T("Prints laid at each step; with scatter, a spray of them (stars, dust, freckles).", "Impresiones en cada paso; con dispersión, una lluvia de ellas (estrellas, polvo, pecas)."));
        Slider(T("Opacity jitter", "Variación de opacidad"), T("Makes each print fainter at random.", "Hace cada impresión más tenue al azar."),
               t.OpacityJitter, 0f, 1f, "%.2f", v => t.OpacityJitter = v);
        if (Ui.Button(FontAwesomeIcon.Undo, T("Plain stamp", "Sello simple")))
        {
            t.Spacing = 0.25f;
            t.Angle = t.AngleJitter = t.SizeJitter = t.Scatter = t.OpacityJitter = 0;
            t.Count = 1;
            t.FollowStroke = t.FlipJitter = false;
            changed = true;
        }
        Tooltip(T("Back to a plain line of prints: no jitter, no scatter.", "Vuelve a una línea simple de impresiones: sin variación ni dispersión."));
        if (changed)
            Ws.Brushes.Save();
    }

    // ------------------------------------------------------------------ stroke preview

    /// <summary>An S-shaped stroke painted with the brush as it is now set, like the preview of Photoshop's brush settings.</summary>
    private void DrawStrokePreview(float width)
    {
        var stamp = CurrentStamp;
        var brush = BrushNow() with { Seed = 7, Strength = 1f };
        var key = $"{brush.Tip}|{brush.Hardness:0.00}|{brush.Flow:0.00}|{brush.Taper:0.00}|{(stamp == null ? "" : Newtonsoft.Json.JsonConvert.SerializeObject(stamp))}";
        const int pw = 320, ph = 84;
        if (key != strokePreviewKey || strokePreview == null)
        {
            strokePreviewKey = key;
            var img = new RgbaImage { Width = pw, Height = ph, Pixels = new byte[pw * ph * 4] };
            var stroke = new PaintStroke(img, brush, Vector4.One, false);
            var radius = new Vector2(13f / pw, 13f / ph);
            for (var i = 0; i <= 120; i++)
            {
                var x = i / 120f;
                var st = new Vector2(0.07f + x * 0.86f, 0.5f - 0.28f * MathF.Sin(x * MathF.Tau));
                stroke.To(st, radius);
            }
            stroke.Finish();
            strokePreview?.Dispose();
            strokePreview = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(pw, ph), img.Pixels, "SkinStudio brush preview");
        }
        var size = new Vector2(width, width * ph / pw);
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + size, ImGui.GetColorU32(new Vector4(0.1f, 0.1f, 0.12f, 1f)), S(4));
        dl.AddImage(strokePreview.Handle, pos, pos + size);
        ImGui.Dummy(size);
        Tooltip(T("What one stroke of this brush paints (at full strength).", "Lo que pinta un trazo de este pincel (a toda fuerza)."));
    }

    private void DisposeBrushPreview()
    {
        strokePreview?.Dispose();
        strokePreview = null;
    }
}
