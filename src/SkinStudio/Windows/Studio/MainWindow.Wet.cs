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
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private const string WetPopup = "##wetSkin";
    private string wetShine = "v1";
    private string wetDrops = string.Empty;
    private bool wetRepeat;
    private FinishKind? wetFinish = FinishKind.Wet;
    private bool wetBusy;
    private string? wetError;

    private static string PatternName(WetSkin.Pattern p) => T(p.En, p.Es);

    private static WetSkin.BodyLayout LayoutOf(SkinGroup group) => WetSkin.LayoutOfAny(group.Mask?.GamePath, group.Normal?.GamePath, group.Diffuse?.GamePath);

    private static (string File, bool Repeat)? WetFile(WetSkin.Pattern p, WetSkin.BodyLayout layout, bool repeat) =>
        WetSkin.Choose(p, layout == WetSkin.BodyLayout.Other ? WetSkin.BodyLayout.Tbse : layout, repeat);

    private void OpenWetSkin(SkinGroup group)
    {
        var layout = LayoutOf(group);
        wetRepeat = layout == WetSkin.BodyLayout.Other;
        if (layout != WetSkin.BodyLayout.Other)
        {
            wetFinish = null;
            wetDrops = string.Empty;
        }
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
        ImGui.Dummy(Ui.S(0, 4));

        var finish = wetFinish is { } f ? (int)f + 1 : 0;
        ImGui.TextUnformatted(T("Material", "Material"));
        ImGui.SameLine();
        if (Ui.Segmented("wetFinish", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, T("None", "Ninguno"), T("Leave the skin's material as it is.", "Deja el material de la piel como está.")),
                (FontAwesomeIcon.Tint, T("Wet", "Mojado"), FinishTip(FinishKind.Wet)),
                (FontAwesomeIcon.Flask, T("Oily", "Aceitoso"), FinishTip(FinishKind.Oily)),
            }, ref finish, true))
            wetFinish = finish == 0 ? null : (FinishKind)(finish - 1);
        if (wetFinish != null && group.Materials.Count == 0)
            Ui.Status(T("No material of this skin could be read: the material is left out.", "No se pudo leer ningún material de esta piel: se omite el material."), StatusKind.Warning, true);
        ImGui.Dummy(Ui.S(0, 4));

        var layout = LayoutOf(group);
        var shines = WetSkin.Patterns.Where(p => p.Kind == WetSkin.PatternKind.Shine).ToArray();
        var drops = WetSkin.Patterns.Where(p => p.Kind == WetSkin.PatternKind.Drops).ToArray();

        var shineIndex = Array.FindIndex(shines, p => p.Id == wetShine) + 1;
        ImGui.SetNextItemWidth(S(240));
        var names = new[] { T("None", "Ninguno") }.Concat(shines.Select(PatternName)).ToArray();
        if (ImGui.Combo(T("Pattern", "Patrón"), ref shineIndex, names, names.Length))
            wetShine = shineIndex == 0 ? string.Empty : shines[shineIndex - 1].Id;
        Ui.Hint(T("Exactly like the mod Drenched: a pattern alone, with no drips in relief and no material (those two are extras). V6 is only drops; in the other patterns the drops sit among the streaks.",
                  "Exactamente como el mod Drenched: solo un patrón, sin gotas en relieve y sin material (esos dos son extras). V6 son solo gotas; en los otros patrones las gotas quedan entre los regueros."));
        var dropIndex = Array.FindIndex(drops, p => p.Id == wetDrops) + 1;
        var dropNames = new[] { T("None", "Ninguno") }.Concat(drops.Select(PatternName)).ToArray();
        ImGui.SetNextItemWidth(S(240));
        if (ImGui.Combo(T("Drips in relief", "Gotas en relieve"), ref dropIndex, dropNames, dropNames.Length))
            wetDrops = dropIndex == 0 ? string.Empty : drops[dropIndex - 1].Id;
        Tooltip(T("Also raises the drips on the skin's normal map, so they catch the light. Optional.",
                  "También levanta las gotas en el normal map de la piel, para que cojan la luz. Opcional."));

        var shine = shineIndex > 0 ? shines[shineIndex - 1] : null;
        var drop = dropIndex > 0 ? drops[dropIndex - 1] : null;

        ImGui.Dummy(Ui.S(0, 4));
        var fit = wetRepeat ? 1 : 0;
        using (ImRaii.Disabled(shine == null && drop == null))
        if (Ui.Segmented("wetFit", new (FontAwesomeIcon?, string, string?)[]
            {
                (FontAwesomeIcon.BorderAll, T("As made (TBSE, Bibo+)", "Tal cual (TBSE, Bibo+)"),
                 T("Painted on the texture where the mod Drenched puts it: only right on the bodies it was painted for, TBSE (male) and Bibo+ (female, also YAB), all races.",
                   "Se pinta en la textura donde lo pone el mod Drenched: solo queda bien en los cuerpos para los que se pintó, TBSE (masculino) y Bibo+ (femenino, también YAB), todas las razas.")),
                (FontAwesomeIcon.Cube, T("Repeated in 3D (any body)", "Repetido en 3D (cualquier cuerpo)"),
                 T("A seamless piece of the pattern repeated over the body in 3D, the drips always running down: for female bodies, other body mods and any UV layout.",
                   "Un trozo sin costuras del patrón repetido por el cuerpo en 3D, con las gotas siempre cayendo hacia abajo: para cuerpos femeninos, otros mods de cuerpo y cualquier mapa UV.")),
            }, ref fit))
            wetRepeat = fit == 1;
        Ui.Hint(group.IsFace
            ? T("The face: use “Repeated in 3D” for the patterns and drips.", "La cara: usa «Repetido en 3D» para los patrones y las gotas.")
            : layout switch
        {
            WetSkin.BodyLayout.Tbse => T("This skin is TBSE: “As made” places the drops exactly as the mod does.", "Esta piel es TBSE: «Tal cual» pone las gotas exactamente como el mod."),
            WetSkin.BodyLayout.Bibo => T("This skin is Bibo+: “As made” places the drops exactly as the mod does.", "Esta piel es Bibo+: «Tal cual» pone las gotas exactamente como el mod."),
            _ => T("This skin is neither TBSE nor Bibo+ (another body mod): use “Repeated in 3D”.", "Esta piel no es TBSE ni Bibo+ (otro mod de cuerpo): usa «Repetido en 3D»."),
        });
        var shineFile = shine != null ? WetFile(shine, layout, wetRepeat) : null;
        var dropFile = drop != null && group.Normal != null ? WetFile(drop, layout, wetRepeat) : null;
        var material = wetFinish != null && group.Materials.Count > 0 ? wetFinish : null;
        string? problem = null;
        if (shine == null && dropFile == null && material == null)
            problem = T("Choose a material, a pattern or drips to add.", "Elige un material, un patrón o gotas para añadir.");
        else if (shine != null && shineFile == null)
            problem = wetRepeat
                ? T("This pattern follows the TBSE layout and cannot be repeated: choose another one, or “As made”.",
                    "Este patrón sigue el mapa de TBSE y no se puede repetir: elige otro, o «Tal cual».")
                : T("This pattern was only painted for TBSE: choose another one for this body.",
                    "Este patrón solo se pintó para TBSE: elige otro para este cuerpo.");
        else if (shine != null && group.Mask == null)
            problem = T("This skin's material has no mask texture to paint on.", "El material de esta piel no tiene textura de máscara donde pintar.");
        if (layout == WetSkin.BodyLayout.Other && !wetRepeat && problem == null && shine != null && shine.Id != "uniform")
            Ui.Status(T("Painted as made for TBSE on another body, the pattern will not line up with this skin.",
                        "Pintado como para TBSE en otro cuerpo, el patrón no encajará con esta piel."), StatusKind.Warning, true);
        if (drop != null && group.Normal == null)
            Ui.Status(T("This skin has no normal map: the drips in relief are left out.", "Esta piel no tiene normal map: se omiten las gotas en relieve."), StatusKind.Warning, true);
        if (problem != null)
            Ui.Status(problem, StatusKind.Warning, true);

        ImGui.Dummy(Ui.S(0, 4));
        var download = new[] { shineFile, dropFile }.Where(f => f != null && !Ws.Wet.Has(f.Value.File)).ToList();
        using (ImRaii.Disabled(wetBusy || problem != null))
            if (Ui.Button(FontAwesomeIcon.Plus, T("Add to this skin", "Añadir a esta piel"), true))
                _ = AddWetSkin(group, material,
                               shine != null && shineFile is { } addShine ? (shine, addShine.File, addShine.Repeat) : null,
                               drop != null && dropFile is { } addDrop ? (drop, addDrop.File, addDrop.Repeat) : null);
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
        ImGui.TextColored(Muted, TF("Material: values from {0}, used with permission.", "Material: valores de {0}, usados con permiso.", SkinFinish.Credit));
        ImGui.PopTextWrapPos();
    }

    private async Task AddWetSkin(SkinGroup group, FinishKind? finish, (WetSkin.Pattern P, string File, bool Repeat)? shine, (WetSkin.Pattern P, string File, bool Repeat)? drops)
    {
        wetBusy = true;
        wetError = null;
        try
        {
            var shinePath = shine is { } s ? await Ws.Wet.Get(s.File) : null;
            var dropsPath = drops is { } d ? await Ws.Wet.Get(d.File) : null;
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                var target = Ws.Group(group.Key) ?? CurrentGroup ?? group;
                var added = new List<Layer>();
                if (finish is { } f)
                    added.Add(MaterialLayer(target, f));
                if (shine is { } sh && shinePath != null)
                    added.Add(WetLayer(target, sh.P, shinePath, sh.Repeat));
                if (drops is { } dr && dropsPath != null)
                    added.Add(WetLayer(target, dr.P, dropsPath, dr.Repeat));
                var replaced = WetLayersOn(target, added);
                if (added.Count > 0)
                    selectedLink = LayerGroups.NewGroup(Layers.Except(replaced), added, T("Wet skin", "Piel mojada"));
                Ed.Swap(replaced, added);
                foreach (var layer in added.Where(l => l.ImagePath.Length > 0))
                    _ = Ws.Pictures.Load(layer);
                tool = Tool.Move;
            });
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: could not get a wet skin pattern");
            wetError = TF("Could not download the pattern: {0}", "No se pudo descargar el patrón: {0}", ex.Message);
        }
        finally
        {
            wetBusy = false;
        }
    }

    private List<Layer> WetLayersOn(SkinGroup group, IReadOnlyCollection<Layer> added) =>
        Layers.Where(l => l.GroupKey == group.Key && added.Any(a => a.Kind == l.Kind) &&
                          (l.Kind == LayerKind.Material || l.PatternId.Length > 0 && l.Paint == MaskPaint.Wet))
              .ToList();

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
        WetGloss = WetSkin.DrenchedGloss,
        WetDarken = WetSkin.DarkenFor(p),
    };

    private void DrawFixedPlacement(Layer l, float w)
    {
        if (l.Painted)
            return;
        var start = ImGui.GetCursorScreenPos();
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
        Spot("left.placement", start);
    }

    private static void SetTiled(Layer l, bool tiled)
    {
        l.Tiled = tiled;
        l.Center = new Vector2(0.5f, 0.5f);
        l.Rotation = 0;
        l.Size = tiled ? Vector2.One : new Vector2(0.25f, 0.25f);
        l.Mask = null;
    }
}
