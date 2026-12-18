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
            Ui.Hint(T("Import brushes from your painting programs: Photoshop (.abr), Procreate (.brushset, .brush), Clip Studio (.sut), plain pictures (PNG, JPG, ZBrush alphas) or zips of them. They stay in your Skin Studio folder.",
                      "Importa pinceles de tus programas de dibujo: Photoshop (.abr), Procreate (.brushset, .brush), Clip Studio (.sut), imágenes (PNG, JPG, alphas de ZBrush) o zips con ellos. Se guardan en tu carpeta de Skin Studio."));
            ImportBrushesButton();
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
                ImGui.TextUnformatted(stamp.Source);
            if (Ui.Button(FontAwesomeIcon.ThLarge, T("Brushes…", "Pinceles…")))
                ImGui.OpenPopup(BrushPickerPopup);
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
                _ = ImportBrushes(files);
            }, 32, StartFolder, true);
        Tooltip(T("Photoshop .abr, Procreate .brushset and .brush, Clip Studio .sut, pictures and zips. RAR and 7z files have to be extracted first.",
                  "Photoshop .abr, Procreate .brushset y .brush, Clip Studio .sut, imágenes y zips. Los RAR y 7z hay que extraerlos antes."));
    }

    private async Task ImportBrushes(List<string> files)
    {
        try
        {
            var (added, problems) = await Ws.Brushes.Import(files);
            if (added.Count > 0)
            {
                Cfg.BrushTip = BrushTip.Image;
                Cfg.BrushStampId = added[0].Id;
                plugin.SaveConfig();
            }
            var lines = new List<string>
            {
                added.Count == 0 ? T("No brush could be imported.", "No se pudo importar ningún pincel.") : TF("{0} brushes imported.", "{0} pinceles importados.", added.Count),
            };
            lines.AddRange(problems.Take(6).Select(ProblemText));
            if (problems.Count > 6)
                lines.Add(TF("…and {0} more.", "…y {0} más.", problems.Count - 6));
            brushNotice = string.Join("\n", lines);
            brushNoticeBad = added.Count == 0;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Skin Studio: brush import failed");
            brushNotice = T("The brushes could not be imported: ", "No se pudieron importar los pinceles: ") + ex.Message;
            brushNoticeBad = true;
        }
    }

    private static string ProblemText(BrushProblem p) => p.Kind switch
    {
        BrushProblemKind.ClipStudio => TF("{0}: no picture tip in it (a round Clip Studio brush; use the round tip).",
                                          "{0}: no lleva punta de imagen (un pincel redondo de Clip Studio; usa la punta redonda).", p.File),
        BrushProblemKind.Archive => TF("{0}: RAR and 7z files can't be opened; extract it and import what's inside.",
                                       "{0}: los RAR y 7z no se pueden abrir; extráelo e importa lo que lleva dentro.", p.File),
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

    /// <summary>The picker: every imported tip as a picture, a filter, import, and per tip duplicate and delete.</summary>
    private void DrawBrushPicker()
    {
        ImGui.SetNextWindowSizeConstraints(Ui.S(300, 200), Ui.S(560, 640));
        using var popup = ImRaii.Popup(BrushPickerPopup);
        if (!popup)
            return;
        var lib = Ws.Brushes;
        ImGui.SetNextItemWidth(S(180));
        ImGui.InputTextWithHint("##brushFilter", T("Find a brush", "Buscar un pincel"), ref brushFilter, 64);
        ImGui.SameLine();
        ImportBrushesButton();
        var list = lib.Tips.Where(t => brushFilter.Length == 0 || t.Name.Contains(brushFilter, StringComparison.OrdinalIgnoreCase)
                                                             || t.Source.Contains(brushFilter, StringComparison.OrdinalIgnoreCase)).ToList();
        var side = S(52);
        var gap = S(4);
        var perRow = Math.Max(1, (int)((S(500) + gap) / (side + gap)));
        using (var child = ImRaii.Child("##tips", new Vector2(perRow * (side + gap), Math.Min(S(420), (list.Count + perRow - 1) / perRow * (side + gap) + gap)), false))
        {
            if (child)
            {
                BrushStamp? remove = null;
                string? group = null;
                var col = 0;
                foreach (var t in list)
                {
                    // A new file starts a new row, so each pack stays together.
                    if (t.Source != group)
                    {
                        group = t.Source;
                        if (col > 0)
                            ImGui.NewLine();
                        using (ImRaii.PushColor(ImGuiCol.Text, Ui.Muted))
                            ImGui.TextUnformatted(group);
                        col = 0;
                    }
                    if (col > 0)
                        ImGui.SameLine(0, gap);
                    using var id = ImRaii.PushId(t.Id);
                    var pos = ImGui.GetCursorScreenPos();
                    if (ImGui.InvisibleButton("##t", new Vector2(side)))
                    {
                        Cfg.BrushStampId = t.Id;
                        Cfg.BrushTip = BrushTip.Image;
                        plugin.SaveConfig();
                        ImGui.CloseCurrentPopup();
                    }
                    DrawThumb(ImGui.GetWindowDrawList(), t, pos, side, ImGui.IsItemHovered(), t.Id == Cfg.BrushStampId);
                    if (ImGui.IsItemHovered())
                        Tooltip($"{t.Name}\n{t.Source} · {t.Width}×{t.Height}\n" + T("Right click: duplicate or delete.", "Clic derecho: duplicar o borrar."));
                    using (var ctx = ImRaii.ContextPopupItem("##tipMenu"))
                    {
                        if (ctx)
                        {
                            ImGui.TextUnformatted(t.Name);
                            ImGui.Separator();
                            if (ImGui.Selectable(T("Duplicate (to keep other settings)", "Duplicar (para guardar otros ajustes)")))
                                Cfg.BrushStampId = lib.Duplicate(t, t.Name + " 2").Id;
                            if (ImGui.Selectable(T("Delete", "Borrar")))
                                remove = t;
                        }
                    }
                    col = (col + 1) % perRow;
                }
                if (remove != null)
                    lib.Remove(remove);
            }
        }
        if (list.Count == 0)
            Ui.Hint(T("No brush matches.", "Ningún pincel coincide."));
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
        var key = $"{brush.Tip}|{brush.Hardness:0.00}|{brush.Flow:0.00}|{(stamp == null ? "" : Newtonsoft.Json.JsonConvert.SerializeObject(stamp))}";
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
