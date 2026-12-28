using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>The settings kept by the user (opacity, strength, colour, brush…): to use them again, or to start every new layer with them.</summary>
internal sealed partial class MainWindow
{
    private const string SavedLooksMenu = "##savedLooks";
    private string savedLookName = string.Empty;

    private void DrawSavedLooks(IReadOnlyList<Layer> layers)
    {
        if (Ui.MenuButton("savedLooks", FontAwesomeIcon.Bookmark, T("Saved settings", "Ajustes guardados"),
                          T("Keep the opacity, strength, colour and brush you have now, use them again in one click, or start every new one with them.",
                            "Guarda la opacidad, la intensidad, el color y el pincel de ahora, vuelve a usarlos con un clic o empieza con ellos cada vez que añadas otra."),
                          width: ImGui.GetContentRegionAvail().X))
        {
            savedLookName = string.Empty;
            ImGui.OpenPopup(SavedLooksMenu);
        }
        using var menu = Ui.Menu(SavedLooksMenu);
        if (!menu)
            return;

        var width = S(280);
        var use = SavedLook.UseOf(layers);
        var fitting = Cfg.SavedLooks.Where(k => k.Fits(layers)).ToList();
        SavedLook? gone = null;
        if (fitting.Count == 0)
            ImGui.TextColored(Muted, T("Nothing saved for this kind of layer yet.", "Aún no hay nada guardado para este tipo de capa."));
        for (var i = 0; i < fitting.Count; i++)
        {
            var look = fitting[i];
            using var id = ImRaii.PushId(i);
            var row = width;
            if (use is { } u)
            {
                var on = look.NewOnes == u;
                if (Ui.GhostButton("new", FontAwesomeIcon.Star,
                                   on ? TF("{0} start with these settings. Click to stop.", "{0} empiezan con estos ajustes. Clic para dejar de hacerlo.", UseName(u))
                                      : TF("Start with these settings from now on: {0}.", "Empezar con estos ajustes a partir de ahora: {0}.", UseName(u)),
                                   on ? Ui.Shine : Muted with { W = 0.45f }))
                {
                    foreach (var other in Cfg.SavedLooks.Where(k => k.NewOnes == u))
                        other.NewOnes = null;
                    look.NewOnes = on ? null : u;
                    plugin.SaveConfig();
                }
                ImGui.SameLine(0, S(4));
                row -= Ui.IconButtonWidth(FontAwesomeIcon.Star) + S(4);
            }
            ImGui.AlignTextToFramePadding();
            if (ImGui.Selectable(Fit(look.Name, row) + "##use", false, ImGuiSelectableFlags.None, new Vector2(row, 0)))
            {
                Edit(() => UseLook(look, layers, false));
                plugin.SaveConfig();
            }
            Tooltip(T("Click: use it. Right click: delete it.", "Clic: usarlo. Clic derecho: borrarlo."));
            using var ctx = ImRaii.ContextPopupItem("##savedLookMenu");
            if (!ctx)
                continue;
            if (ImGui.Selectable(T("Delete these settings", "Borrar estos ajustes")))
                gone = look;
        }
        if (gone != null)
        {
            Cfg.SavedLooks.Remove(gone);
            plugin.SaveConfig();
        }

        ImGui.Separator();
        var save = Ui.IconButtonWidth(FontAwesomeIcon.Save) + ImGui.GetStyle().ItemSpacing.X;
        ImGui.SetNextItemWidth(width - save);
        ImGui.InputTextWithHint("##savedLookName", T("Name for the settings of now", "Nombre para los ajustes de ahora"), ref savedLookName, 40);
        var enter = ImGui.IsItemDeactivated() && (ImGui.IsKeyPressed(ImGuiKey.Enter, false) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter, false));
        ImGui.SameLine();
        var name = savedLookName.Trim();
        using (ImRaii.Disabled(name.Length == 0))
            if (Ui.IconButton("saveLook", FontAwesomeIcon.Save, T("Save the settings of now. The same name replaces them.", "Guarda los ajustes de ahora. El mismo nombre los sustituye.")) || enter && name.Length > 0)
                SaveLook(name, layers);
    }

    private void SaveLook(string name, IReadOnlyList<Layer> layers)
    {
        var look = SavedLook.Of(name, layers, new SavedBrush
        {
            Tip = Cfg.BrushTip, StampId = Cfg.BrushStampId, Size = Cfg.BrushSize, Softness = Cfg.BrushSoftness, Strength = Cfg.BrushStrength,
            Flow = Cfg.BrushFlow, Taper = Cfg.BrushTaper, Raises = Cfg.BrushRaises, Shine = Cfg.BrushShine, Colour = Cfg.BrushColor,
        });
        var at = Cfg.SavedLooks.FindIndex(k => k.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase) && k.SameKinds(look));
        if (at >= 0)
        {
            look.NewOnes = Cfg.SavedLooks[at].NewOnes;
            Cfg.SavedLooks[at] = look;
        }
        else
            Cfg.SavedLooks.Add(look);
        plugin.SaveConfig();
        savedLookName = string.Empty;
    }

    private static string UseName(LookUse use) => use switch
    {
        LookUse.Scar => T("New scars", "Las cicatrices nuevas"),
        LookUse.Glow => T("New glows", "Los resplandores nuevos"),
        LookUse.PaintedColour => T("New layers of painted colour", "Las capas nuevas de color pintado"),
        LookUse.PaintedRelief => T("New layers of painted relief", "Las capas nuevas de relieve pintado"),
        LookUse.Picture => T("New pictures", "Las imágenes nuevas"),
        _ => T("New relief pictures", "Las imágenes nuevas de relieve"),
    };

    /// <summary>Gives new layers, before they are in the list, the settings chosen for them. False when there are none.</summary>
    private bool StartWithSaved(LookUse use, IReadOnlyList<Layer> added)
    {
        if (Cfg.SavedLooks.FirstOrDefault(k => k.NewOnes == use) is not { } look)
            return false;
        UseLook(look, added, true);
        plugin.SaveConfig();
        return true;
    }

    private void UseLook(SavedLook look, IReadOnlyList<Layer> layers, bool added)
    {
        look.ApplyTo(layers);
        foreach (var l in layers.Where(l => l is { Kind: LayerKind.Color, Glow: > 0 }))
        {
            if (NoGlow(l) != null)
            {
                l.Glow = 0f;
                continue;
            }
            // A skin has one light: a new layer takes the one there is, and one being changed changes it for all.
            var others = SameLight(l).Where(x => x.Id != l.Id).ToList();
            if (added && others.Count > 0)
                (l.GlowColour, l.GlowPower) = (others[^1].GlowColour, others[^1].GlowPower);
            else
                foreach (var x in others)
                    (x.GlowColour, x.GlowPower) = (l.GlowColour, l.GlowPower);
        }
        if (look.Brush is not { } b || !layers.Any(l => l.Painted))
            return;
        Cfg.BrushTip = b.Tip;
        Cfg.BrushStampId = b.StampId;
        Cfg.BrushSize = Math.Clamp(b.Size, MinBrushSize, 300f);
        Cfg.BrushSoftness = b.Softness;
        Cfg.BrushStrength = b.Strength;
        Cfg.BrushFlow = b.Flow;
        Cfg.BrushTaper = b.Taper;
        Cfg.BrushRaises = b.Raises;
        Cfg.BrushShine = b.Shine;
        Cfg.BrushColor = b.Colour;
    }
}
