using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Body;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// Wet skin: a window to add the ready-made wet patterns (Drenched, by Silentbunny) to a skin, and the settings of a
/// layer repeated over the body.
/// </summary>
internal sealed partial class MainWindow
{
    private const string WetPopup = "##wetSkin";
    private string wetShine = "v1";
    /// <summary>The drips' relief: empty for none, or a <see cref="WetSkin.PatternKind.Drops"/> pattern's id.</summary>
    private string wetDrops = string.Empty;
    /// <summary>Repeat the patterns over the body in 3D (any body) instead of painting them as made for TBSE or Bibo+.</summary>
    private bool wetRepeat;
    private bool wetBusy;
    private string? wetError;

    private static string PatternName(WetSkin.Pattern p) => T(p.En, p.Es);

    /// <summary>The UV layout of a skin, from the game path of its mask (or normal) texture.</summary>
    private static WetSkin.BodyLayout LayoutOf(SkinGroup group) => WetSkin.LayoutOf(group.Mask?.GamePath ?? group.Normal?.GamePath);

    /// <summary>
    /// What a pattern is added as on this skin: as made for its layout (on a body of no known layout, as made for TBSE,
    /// which the window warns does not line up), or repeated in 3D.
    /// </summary>
    private static (string File, bool Repeat)? WetFile(WetSkin.Pattern p, WetSkin.BodyLayout layout, bool repeat) =>
        WetSkin.Choose(p, layout == WetSkin.BodyLayout.Other ? WetSkin.BodyLayout.Tbse : layout, repeat);

    private void OpenWetSkin(SkinGroup group)
    {
        wetRepeat = LayoutOf(group) == WetSkin.BodyLayout.Other;
        wetError = null;
        ImGui.OpenPopup(WetPopup);
    }

    private void DrawWetSkinPopup(SkinGroup? group)
    {
        ImGui.SetNextWindowSize(new Vector2(S(430), 0));
        using var popup = ImRaii.Popup(WetPopup);
        if (!popup || group == null)
            return;
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + S(410));
        Ui.Icon(FontAwesomeIcon.Tint, Ui.Shine);
        ImGui.SameLine();
        ImGui.TextUnformatted(T("Wet skin", "Piel mojada"));
        ImGui.TextColored(Muted, T("Shine and drips of water on the skin, painted on its mask texture (and its relief).",
                                   "Brillo y regueros de agua sobre la piel, pintados en su textura de máscara (y en su relieve)."));
        ImGui.Dummy(Ui.S(0, 4));

        var layout = LayoutOf(group);
        var shines = WetSkin.Patterns.Where(p => p.Kind == WetSkin.PatternKind.Shine).ToArray();
        var drops = WetSkin.Patterns.Where(p => p.Kind == WetSkin.PatternKind.Drops).ToArray();

        // ---- pattern
        var shineIndex = Math.Max(0, Array.FindIndex(shines, p => p.Id == wetShine));
        ImGui.SetNextItemWidth(S(240));
        var names = shines.Select(PatternName).ToArray();
        if (ImGui.Combo(T("Pattern", "Patrón"), ref shineIndex, names, names.Length))
            wetShine = shines[shineIndex].Id;
        var dropIndex = Array.FindIndex(drops, p => p.Id == wetDrops) + 1;
        var dropNames = new[] { T("None", "Ninguno") }.Concat(drops.Select(PatternName)).ToArray();
        ImGui.SetNextItemWidth(S(240));
        if (ImGui.Combo(T("Drips in relief", "Gotas en relieve"), ref dropIndex, dropNames, dropNames.Length))
            wetDrops = dropIndex == 0 ? string.Empty : drops[dropIndex - 1].Id;
        Tooltip(T("Also raises the drips on the skin's normal map, so they catch the light. Optional.",
                  "También levanta las gotas en el normal map de la piel, para que cojan la luz. Opcional."));

        // ---- how it fits the body
        ImGui.Dummy(Ui.S(0, 4));
        var fit = wetRepeat ? 1 : 0;
        if (Ui.Segmented("wetFit", new (FontAwesomeIcon?, string, string?)[]
            {
                (FontAwesomeIcon.BorderAll, T("As made (TBSE, Bibo+)", "Tal cual (TBSE, Bibo+)"),
                 T("Painted on the texture exactly as the mod Drenched does: only right on the bodies it was painted for, TBSE (male) and Bibo+ (female, also YAB), all races.",
                   "Se pinta en la textura exactamente como el mod Drenched: solo queda bien en los cuerpos para los que se pintó, TBSE (masculino) y Bibo+ (femenino, también YAB), todas las razas.")),
                (FontAwesomeIcon.Cube, T("Repeated in 3D (any body)", "Repetido en 3D (cualquier cuerpo)"),
                 T("A seamless piece of the pattern repeated over the body in 3D, the drips always running down: for female bodies, other body mods and any UV layout.",
                   "Un trozo sin costuras del patrón repetido por el cuerpo en 3D, con las gotas siempre cayendo hacia abajo: para cuerpos femeninos, otros mods de cuerpo y cualquier mapa UV.")),
            }, ref fit))
            wetRepeat = fit == 1;
        Ui.Hint(layout switch
        {
            WetSkin.BodyLayout.Tbse => T("This skin is TBSE: “As made” gives exactly the mod's look.", "Esta piel es TBSE: «Tal cual» da exactamente el aspecto del mod."),
            WetSkin.BodyLayout.Bibo => T("This skin is Bibo+: “As made” gives exactly the mod's look.", "Esta piel es Bibo+: «Tal cual» da exactamente el aspecto del mod."),
            _ => T("This skin is neither TBSE nor Bibo+ (another body mod): use “Repeated in 3D”.", "Esta piel no es TBSE ni Bibo+ (otro mod de cuerpo): usa «Repetido en 3D»."),
        });
        var shine = shines[shineIndex];
        var drop = dropIndex > 0 ? drops[dropIndex - 1] : null;
        var shineFile = WetFile(shine, layout, wetRepeat);
        var dropFile = drop != null && group.Normal != null ? WetFile(drop, layout, wetRepeat) : null;
        string? problem = null;
        if (shineFile == null)
            problem = wetRepeat
                ? T("This pattern follows the TBSE layout and cannot be repeated: choose another one, or “As made”.",
                    "Este patrón sigue el mapa de TBSE y no se puede repetir: elige otro, o «Tal cual».")
                : T("This pattern was only painted for TBSE: choose another one for this body.",
                    "Este patrón solo se pintó para TBSE: elige otro para este cuerpo.");
        else if (group.Mask == null)
            problem = T("This skin's material has no mask texture to paint on.", "El material de esta piel no tiene textura de máscara donde pintar.");
        if (layout == WetSkin.BodyLayout.Other && !wetRepeat && problem == null && shine.Id != "uniform")
            Ui.Status(T("Painted as made for TBSE on another body, the pattern will not line up with this skin.",
                        "Pintado como para TBSE en otro cuerpo, el patrón no encajará con esta piel."), StatusKind.Warning, true);
        if (drop != null && group.Normal == null)
            Ui.Status(T("This skin has no normal map: the drips in relief are left out.", "Esta piel no tiene normal map: se omiten las gotas en relieve."), StatusKind.Warning, true);
        if (problem != null)
            Ui.Status(problem, StatusKind.Warning, true);

        // ---- add
        ImGui.Dummy(Ui.S(0, 4));
        var download = new[] { shineFile, dropFile }.Where(f => f != null && !Ws.Wet.Has(f.Value.File)).ToList();
        using (ImRaii.Disabled(wetBusy || problem != null))
            if (Ui.Button(FontAwesomeIcon.Plus, T("Add to this skin", "Añadir a esta piel"), true) && shineFile is { } addShine)
                _ = AddWetSkin(group, (shine, addShine.File, addShine.Repeat), drop != null && dropFile is { } addDrop ? (drop, addDrop.File, addDrop.Repeat) : null);
        if (download.Count > 0 && !wetBusy)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, T("(downloads the pattern the first time, full size)", "(descarga el patrón la primera vez, a tamaño completo)"));
        }
        if (wetBusy)
        {
            ImGui.SameLine();
            if (Ws.Wet.Progress is { } progress)
                ImGui.ProgressBar(progress, new Vector2(S(140), ImGui.GetTextLineHeight()), T("Downloading…", "Descargando…"));
            else
                Ui.Spinner(Ui.Shine);
        }
        if (wetError != null)
            Ui.Status(wetError, StatusKind.Error, true);

        ImGui.Dummy(Ui.S(0, 4));
        ImGui.TextColored(Muted, TF("Patterns: {0}. Used with permission; free mods only, with credit.",
                                    "Patrones: {0}. Usados con permiso; solo en mods gratuitos, con crédito.", WetSkin.Credit));
        ImGui.PopTextWrapPos();
    }

    /// <summary>Downloads the patterns if needed, then adds a wet shine layer (and a drips relief layer) to the skin.</summary>
    private async Task AddWetSkin(SkinGroup group, (WetSkin.Pattern P, string File, bool Repeat) shine, (WetSkin.Pattern P, string File, bool Repeat)? drops)
    {
        wetBusy = true;
        wetError = null;
        try
        {
            var shinePath = await Ws.Wet.Get(shine.File);
            var dropsPath = drops is { } d ? await Ws.Wet.Get(d.File) : null;
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                var added = new List<Layer> { WetLayer(group, shine.P, shinePath, shine.Repeat) };
                if (drops is { } dr && dropsPath != null)
                    added.Add(WetLayer(group, dr.P, dropsPath, dr.Repeat));
                Ed.Add(added);
                foreach (var layer in added)
                    _ = Ws.Pictures.Load(layer);
                tool = Tool.Move;
            });
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Skin Studio: could not get a wet skin pattern");
            wetError = TF("Could not download the pattern: {0}", "No se pudo descargar el patrón: {0}", ex.Message);
        }
        finally
        {
            wetBusy = false;
        }
    }

    /// <summary>A layer covering the whole skin with a ready-made pattern: wet shine on the mask, or drips on the relief.</summary>
    private static Layer WetLayer(SkinGroup group, WetSkin.Pattern p, string path, bool repeat) => new()
    {
        Name = (p.Kind == WetSkin.PatternKind.Shine ? T("Wet skin", "Piel mojada") : T("Wet drips", "Gotas")) + " · " + PatternName(p),
        ImagePath = path,
        Kind = p.Kind == WetSkin.PatternKind.Shine ? LayerKind.Mask : LayerKind.Normal,
        Paint = MaskPaint.Wet,
        Opacity = p.Opacity,
        GroupKey = group.Key,
        Mode = PlacementMode.Uv,
        Center = new Vector2(0.5f, 0.5f),
        Size = Vector2.One,
        Tiled = repeat,
        PatternId = p.Id,
    };

    /// <summary>The placement of a layer covering its whole skin: how big one repeat is, or where it came from.</summary>
    private void DrawFixedPlacement(Layer l, float w)
    {
        Ui.Section(l.Tiled ? T("Repeated over the body", "Repetido por el cuerpo") : T("Placement", "Colocación"), l.Tiled ? FontAwesomeIcon.Cube : FontAwesomeIcon.BorderAll);
        if (l.Tiled)
        {
            Ui.Hint(T("The picture repeats over the whole skin in 3D, its bottom always towards the feet, with no seams between parts. Use the eraser and brush to choose where it shows.",
                      "La imagen se repite por toda la piel en 3D, con su parte de abajo siempre hacia los pies y sin costuras entre partes. Usa el borrador y el pincel para elegir dónde se ve."));
            var cm = l.TileSize * 100f;
            ImGui.SetNextItemWidth(w);
            if (ImGui.SliderFloat(T("Repeat size (cm)", "Tamaño de repetición (cm)"), ref cm, Layer.TileSizeMin * 100f, Layer.TileSizeMax * 100f, "%.0f", ImGuiSliderFlags.Logarithmic))
                l.TileSize = Math.Clamp(cm / 100f, Layer.TileSizeMin, Layer.TileSizeMax);
            TrackEdit();
            Tooltip(T("Width of one repeat of the picture on the body. Smaller: finer, denser drops.",
                      "Ancho de una repetición de la imagen sobre el cuerpo. Más pequeño: gotas más finas y densas."));
        }
        else
            Ui.Hint(T("Painted on the whole texture as it was made (for the TBSE or Bibo+ body layout). Use the eraser and brush to choose where it shows.",
                      "Se pinta sobre toda la textura tal como se hizo (para el mapa del cuerpo TBSE o Bibo+). Usa el borrador y el pincel para elegir dónde se ve."));
        if (WetSkin.Find(l.PatternId) != null)
            ImGui.TextColored(Muted, TF("Pattern: {0}", "Patrón: {0}", WetSkin.Credit));
        if (l.PatternId.Length == 0)
        {
            var tiled = l.Tiled;
            if (ImGui.Checkbox(T("Repeat over the body in 3D", "Repetir por el cuerpo en 3D"), ref tiled))
                Edit(() => SetTiled(l, tiled));
        }
    }

    /// <summary>Repeats a flat layer over its whole skin in 3D, or puts it back as a picture placed on the texture.</summary>
    private static void SetTiled(Layer l, bool tiled)
    {
        l.Tiled = tiled;
        l.Center = new Vector2(0.5f, 0.5f);
        l.Rotation = 0;
        l.Size = tiled ? Vector2.One : new Vector2(0.25f, 0.25f);
        l.Mask = null; // what was erased was on the picture, not on the skin
    }
}
