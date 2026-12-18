using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Body;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>Material layers: wet or oily skin through the skin's material (<see cref="SkinFinish"/>).</summary>
internal sealed partial class MainWindow
{
    private static string FinishName(FinishKind f) => f == FinishKind.Wet ? T("Wet", "Mojado") : T("Oily", "Aceitoso");

    private static string FinishTip(FinishKind f) => f == FinishKind.Wet
        ? T("Tiny drops of water all over the skin (the game's own drop detail), from its material: on any body.",
            "Gotitas de agua por toda la piel (el detalle de gotas del propio juego), desde su material: en cualquier cuerpo.")
        : T("A smooth, glossy oiled skin all over, from its material: on any body.",
            "Piel aceitada, lisa y brillante por todo el cuerpo, desde su material: en cualquier cuerpo.");

    /// <summary>A material layer for a skin, with the mod's values for that finish.</summary>
    private static Layer MaterialLayer(SkinGroup group, FinishKind finish) => new()
    {
        Name = T("Material", "Material") + " · " + FinishName(finish),
        Kind = LayerKind.Material,
        Finish = finish,
        Opacity = SkinFinish.DefaultStrength(finish),
        DetailRepeat = SkinFinish.RepeatFor(group.IsFace),
        GroupKey = group.Key,
        Mode = PlacementMode.Uv,
        Center = new Vector2(0.5f, 0.5f),
        Size = Vector2.Zero,
    };

    /// <summary>The settings of a material layer (in place of a picture's).</summary>
    private void DrawMaterialProperties(Layer l)
    {
        var index = Ed.IndexOf(l);
        using (ImRaii.Disabled(index >= Layers.Count - 1))
            if (Ui.GhostButton("up", FontAwesomeIcon.ArrowUp, T("Move up", "Subir")))
                Ed.Shift(l, +1);
        ImGui.SameLine();
        using (ImRaii.Disabled(index <= 0))
            if (Ui.GhostButton("down", FontAwesomeIcon.ArrowDown, T("Move down", "Bajar")))
                Ed.Shift(l, -1);
        ImGui.SameLine();
        if (Ui.GhostButton("del", FontAwesomeIcon.Trash, T("Delete (Del)", "Borrar (Supr)"), Ui.Danger))
        {
            DeleteLayer(l);
            return;
        }

        var name = l.Name;
        ImGui.SetNextItemWidth(FieldWidth);
        if (ImGui.InputText(T("Name", "Nombre"), ref name, 80))
            l.Name = name;
        if (ImGui.IsItemActivated())
            Ed.Begin();
        if (ImGui.IsItemDeactivatedAfterEdit())
            Ed.End();

        Ui.Section(T("Skin material", "Material de la piel"), FontAwesomeIcon.Tint);
        var finish = (int)l.Finish;
        if (Ui.Segmented("finish", new (FontAwesomeIcon?, string, string?)[]
            {
                (FontAwesomeIcon.Tint, T("Wet", "Mojado"), FinishTip(FinishKind.Wet)),
                (FontAwesomeIcon.Flask, T("Oily", "Aceitoso"), FinishTip(FinishKind.Oily)),
            }, ref finish, true))
            Edit(() =>
            {
                // Each finish starts at the mod's own strength.
                l.Finish = (FinishKind)finish;
                l.Opacity = SkinFinish.DefaultStrength(l.Finish);
            });
        var modRepeat = SkinFinish.RepeatFor(Ws.Group(l.GroupKey)?.IsFace == true);
        SliderEdit(T("Strength", "Intensidad"), l.FinishStrength, 0f, 1f, "%.2f", v => l.FinishStrength = v);
        Tooltip(T("How much of this finish replaces your skin's own material: 0 leaves your material as it is (the layer changes nothing), 1 is the finish as the mod makes it.",
                  "Cuánto de este acabado sustituye al material propio de tu piel: 0 deja tu material como está (la capa no cambia nada), 1 es el acabado tal como lo hace el mod."));
        SliderEdit(T("Detail", "Detalle"), l.Opacity, 0f, 1f, "%.2f", v => l.Opacity = v);
        Tooltip(T("How strongly the fine detail shows on the skin (wet: the drops). The detail is what keeps skin from looking polished: lower is glossier, 0 the glossiest. The mod uses 0.5 for wet and 1 for oily.",
                  "Cuánto se nota el detalle fino en la piel (mojado: las gotas). El detalle es lo que evita que la piel parezca pulida: más bajo brilla más, 0 lo máximo. El mod usa 0,5 para mojado y 1 para aceitoso."));
        SliderEdit(T("Detail repeat", "Repetición del detalle"), l.DetailRepeat, SkinFinish.RepeatMin, SkinFinish.RepeatMax, "%.0f",
                   v => l.DetailRepeat = Math.Clamp(v, SkinFinish.RepeatMin, SkinFinish.RepeatMax), ImGuiSliderFlags.Logarithmic);
        Tooltip(T("How many times the detail repeats over the skin: higher gives smaller, denser drops. The mod uses 200 on the body and 20 on the face.",
                  "Cuántas veces se repite el detalle por la piel: más alto da gotas más pequeñas y densas. El mod usa 200 en el cuerpo y 20 en la cara."));
        if (l.DetailRepeat != modRepeat || l.Opacity != SkinFinish.DefaultStrength(l.Finish) || l.FinishStrength != 1f)
            if (ImGui.SmallButton(T("Back to the mod's values", "Volver a los valores del mod")))
                Edit(() =>
                {
                    l.Opacity = SkinFinish.DefaultStrength(l.Finish);
                    l.DetailRepeat = modRepeat;
                    l.FinishStrength = 1f;
                });

        Ui.Hint(T("Changes only these settings of the skin's own material (whatever body mod it comes from); its textures and everything else are kept. It shows on your character (live preview and the saved mod), not in the window's views.",
                  "Cambia solo estos ajustes del propio material de la piel (venga del mod de cuerpo que venga); sus texturas y todo lo demás se mantienen. Se ve en tu personaje (vista previa en vivo y el mod guardado), no en las vistas de la ventana."));
        if (Ws.Group(l.GroupKey) is { } g)
        {
            if (g.Materials.Count == 0)
                Ui.Status(T("No material of this skin could be read: nothing changes.", "No se pudo leer ningún material de esta piel: no cambia nada."), StatusKind.Warning, true);
            else
                ImGui.TextColored(Muted, TF("Materials: {0}", "Materiales: {0}", string.Join(", ", g.Materials.Select(m => Path.GetFileName(m.GamePath)))));
        }
        if (Layers.LastOrDefault(x => x.Visible && x.Kind == LayerKind.Material && x.GroupKey == l.GroupKey) is { } top && top != l)
            Ui.Status(T("Another material layer above this one wins: a skin uses its topmost visible one.",
                        "Otra capa de material por encima de esta gana: una piel usa la de más arriba que esté visible."), StatusKind.Warning, true);
        ImGui.TextColored(Muted, TF("Values from {0}, used with permission.", "Valores de {0}, usados con permiso.", SkinFinish.Credit));
    }
}
