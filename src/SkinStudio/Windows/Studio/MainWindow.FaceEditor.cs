using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// The editor inside the make-up window: the same view, brushes and layers as the main window, with only the face.
/// There is one view and one set of tools, so while it is open the main window leaves them to it.
/// </summary>
internal sealed partial class MainWindow
{
    private bool makeupEditing, inFaceEditor, viewDrawn, makeupGrow, showBefore;
    private Vector2 makeupSize;

    private bool FaceEditing => makeupOpen && makeupEditing && MakeupImport.FaceOf(Ws.Scan) != null;

    private RgbaImage? ShownTexture(SkinTexture tex) => showBefore ? Ws.Painter.Original(tex) : Ws.Painter.Display(tex);

    private static bool IsFaceSkin(SkinGroup g) => g.IsFace || g.Diffuse is { Overlay: true };

    private void DrawMakeupTabs()
    {
        var at = makeupEditing ? 1 : 0;
        if (!Ui.Segmented("mkMode", new (FontAwesomeIcon?, string, string?)[]
            {
                (FontAwesomeIcon.Magic, T("Get make-up", "Sacar maquillaje"), T("Take the make-up out of a mod, a file or your own face.", "Saca el maquillaje de un mod, de un archivo o de tu propia cara.")),
                (FontAwesomeIcon.PaintBrush, T("Edit the face", "Editar la cara"),
                 T("Paint, erase, recolour and soften what is on your face, and see it as you do it.", "Pinta, borra, cambia de color y suaviza lo que hay en tu cara, y míralo mientras lo haces.")),
            }, ref at))
            return;
        if (at == 1)
            OpenFaceEditor();
        else
            makeupEditing = false;
    }

    private void OpenFaceEditor()
    {
        FinishDrags();
        if (makeupEditing)
            return;
        makeupEditing = true;
        makeupGrow = makeupSize.X < S(1100) || makeupSize.Y < S(680);
        view = View.Body;
    }

    private void SelectFaceLayer(Layer l)
    {
        Ed.SelectedId = l.Id;
        selectedLink = null;
        selectedGroup = l.GroupKey;
    }

    /// <summary>What the main window shows in place of the view while it is in the make-up window.</summary>
    private void DrawEditingElsewhere()
    {
        ImGui.Dummy(Ui.S(0, 8));
        Ui.Callout(FontAwesomeIcon.PaintBrush, Ui.Accent, T("You are editing the face in the make-up window", "Estás editando la cara en la ventana de maquillaje"), () =>
        {
            ImGui.TextWrapped(T("The view and the brush are there now. Your layers are the same in both windows.", "La vista y el pincel están ahora allí. Tus capas son las mismas en las dos ventanas."));
            if (ImGui.SmallButton(T("Show that window", "Mostrar esa ventana")))
                makeupRaise = true;
            ImGui.SameLine();
            if (ImGui.SmallButton(T("Edit here", "Editar aquí")))
                makeupEditing = false;
        });
    }

    private void DrawFaceEditor(BodyScan scan)
    {
        inFaceEditor = true;
        try
        {
            Shortcuts(panelFocused);
            if (CurrentGroup is not { } shown || !IsFaceSkin(shown))
                selectedGroup = MakeupImport.FaceOf(scan)!.Key;
            DrawEditorBar();
            var viewTop = ImGui.GetCursorScreenPos().Y;
            var side = S(360);
            var gap = ImGui.GetStyle().ItemSpacing.X;
            var room = ImGui.GetContentRegionAvail().X;
            side = MathF.Min(side, room * 0.5f);
            using (var left = ImRaii.Child("##feView", new Vector2(room - side - gap, 0), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
            {
                if (left)
                    DrawView();
            }
            ImGui.SameLine();
            using (ImRaii.PushColor(ImGuiCol.ChildBg, ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg] with { W = 0.30f }))
            using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, S(6)))
            using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Ui.S(8, 8)))
            using (var right = ImRaii.Child("##feSide", Vector2.Zero, false, ImGuiWindowFlags.AlwaysUseWindowPadding))
                if (right)
                    DrawEditorSide(scan);
            PlacePanel(viewTop);
        }
        finally
        {
            inFaceEditor = false;
        }
    }

    private void DrawEditorBar()
    {
        ImGui.SameLine();
        ImGui.TextColored(Muted, "|");
        ImGui.SameLine();
        using (ImRaii.Disabled(!Ed.CanUndo))
            if (Ui.GhostButton("feUndo", FontAwesomeIcon.Undo, T("Undo (Ctrl+Z)", "Deshacer (Ctrl+Z)")))
                Ed.Undo();
        ImGui.SameLine();
        using (ImRaii.Disabled(!Ed.CanRedo))
            if (Ui.GhostButton("feRedo", FontAwesomeIcon.Redo, T("Redo (Ctrl+Y)", "Rehacer (Ctrl+Y)")))
                Ed.Redo();
        ImGui.SameLine();
        Ui.Button(FontAwesomeIcon.EyeSlash, T("Before", "Antes"));
        showBefore = ImGui.IsItemActive();
        Tooltip(T("Hold it down to see the face as it was, without your layers.", "Mantenlo pulsado para ver la cara como estaba, sin tus capas."));
        ImGui.SameLine();
        var live = Cfg.LivePreview;
        if (ImGui.Checkbox(T("On my character", "En mi personaje"), ref live))
            Ws.SetLivePreview(live);
        Tooltip(T("Shows it on your character in the game too, a moment after each change. Nothing is installed.",
                  "Lo muestra también en tu personaje dentro del juego, un momento después de cada cambio. No se instala nada."));
        var save = T("Save as mod", "Guardar como mod");
        var blocker = plugin.Exporter.Blocker;
        Ui.AlignRight(Ui.ButtonWidth(FontAwesomeIcon.Save, save));
        using (ImRaii.Disabled(blocker != null))
            if (Ui.Button(FontAwesomeIcon.Save, save, true))
            {
                openSave = true;
                OpenMain();
            }
        Tooltip(blocker ?? T("Save the result as a Penumbra mod (Ctrl+S).", "Guarda el resultado como mod de Penumbra (Ctrl+S)."));
    }

    private void DrawEditorSide(BodyScan scan)
    {
        var skins = scan.Skins.Where(IsFaceSkin).ToList();
        var keys = skins.Select(g => g.Key).ToHashSet();
        bool OnFace(Layer l) => l.Mode == PlacementMode.Uv ? keys.Contains(l.GroupKey) : l.WorldSize != Vector2.Zero;

        if (skins.Count > 1)
        {
            Ui.Section(T("Skin", "Piel"), FontAwesomeIcon.User, true);
            foreach (var g in skins)
                DrawSkinRow(g, g.Key == selectedGroup);
        }
        DrawMakeupStrengths(keys, skins.Count <= 1);
        DrawEditorLayers(OnFace);

        if (SelectedGroupMembers() is { } group && group.Any(OnFace))
            DrawGroupProperties(group);
        else if (Ed.Selected is { } sel && OnFace(sel))
            DrawProperties(sel, true);
        else if (Layers.Any(OnFace))
            Ui.Hint(T("Choose a layer to paint, erase or recolour it.", "Elige una capa para pintarla, borrarla o cambiar su color."));
    }

    /// <summary>One slider for each part of the make-up: the opacity of its layer.</summary>
    private void DrawMakeupStrengths(HashSet<string> keys, bool first)
    {
        var made = Layers.Reverse().Where(l => l.Makeup is not (MakeupPart.None or MakeupPart.Bare) && keys.Contains(l.GroupKey)).ToList();
        if (made.Count == 0)
            return;
        Ui.Section(T("Make-up strength", "Intensidad del maquillaje"), FontAwesomeIcon.Magic, first);
        var looks = made.GroupBy(LayerGroups.KeyOf).ToList();
        foreach (var look in looks)
        {
            if (looks.Count > 1)
                ImGui.TextColored(Muted, Fit(LayerGroups.NameOf(LayerGroups.Members(Layers, look.Key)), ImGui.GetContentRegionAvail().X));
            foreach (var l in look.OrderBy(l => l.Makeup))
            {
                using var id = ImRaii.PushId(l.Id.ToString());
                if (Ui.IconButton("pick", FontAwesomeIcon.PaintBrush, T("Edit this part", "Editar esta parte"), Ed.SelectedId == l.Id && selectedLink == null))
                {
                    SelectFaceLayer(l);
                    viewKind = l.Kind == LayerKind.Material ? viewKind : l.Kind;
                    if (tool == Tool.Move)
                        tool = Tool.Erase;
                }
                ImGui.SameLine();
                using var hidden = ImRaii.PushColor(ImGuiCol.Text, Muted, !l.Visible);
                SliderEdit(l.Makeup switch
                {
                    MakeupPart.Eyes => T("Eyes", "Ojos"),
                    MakeupPart.Lips => T("Lips", "Labios"),
                    MakeupPart.Shine => T("Shine", "Brillo") + $" ({ChannelName(l.Channel)})",
                    MakeupPart.Relief => T("Relief", "Relieve"),
                    MakeupPart.Face => T("The whole face", "La cara entera"),
                    _ => look.Any(o => o.Makeup is MakeupPart.Eyes or MakeupPart.Lips) ? T("The rest", "El resto") : T("Make-up", "Maquillaje"),
                }, l.Opacity * 100, 0, 100, "%.0f%%", v => l.Opacity = Math.Clamp(v / 100, 0f, 1f));
            }
        }
    }

    private void DrawEditorLayers(Func<Layer, bool> onFace)
    {
        var group = CurrentGroup;
        Ui.Section(T("Layers", "Capas"), FontAwesomeIcon.LayerGroup);
        if (AddButton(FontAwesomeIcon.PaintBrush, T("Paint", "Pintar"), Ui.Ink, null,
                      T("A blank layer over the whole face to paint on with the brush: colour, relief or shine.", "Una capa en blanco sobre toda la cara para pintar con el pincel: color, relieve o brillo.")))
            ImGui.OpenPopup("##newPaint");
        DrawNewPaintPopup(group);
        SameLineIfFits(FontAwesomeIcon.Image, T("Picture", "Imagen"));
        if (AddButton(FontAwesomeIcon.Image, T("Picture", "Imagen"), Ui.Ink, null,
                      T("Add a picture to the face: a tattoo, freckles, an eyeliner… PNG with transparency works best.", "Añade una imagen a la cara: un tatuaje, pecas, un delineado… Mejor un PNG con transparencia.")))
            AddLayer(LayerKind.Color);
        SameLineIfFits(FontAwesomeIcon.Magic, T("Make-up", "Maquillaje"));
        if (AddButton(FontAwesomeIcon.Magic, T("Make-up", "Maquillaje"), Ui.Ink, null,
                      T("Take the make-up out of a mod, a file or your own face.", "Saca el maquillaje de un mod, de un archivo o de tu propia cara.")))
            makeupEditing = false;

        var sections = LayerSections(group).Select(s => s with { Layers = s.Layers.Where(onFace).ToList() }).Where(s => s.Layers.Count > 0).ToList();
        if (sections.Count == 0)
        {
            Ui.Hint(T("Nothing on your face yet. “Paint” starts from your face as it is; “Make-up” brings one from a mod, a file or the one you are wearing.",
                      "Todavía no hay nada en tu cara. “Pintar” empieza desde tu cara tal como está; “Maquillaje” trae uno de un mod, de un archivo o el que llevas puesto."));
            return;
        }
        var rows = sections.Sum(x => RowCount(x) + (sections.Count > 1 ? 1 : 0));
        var height = Math.Clamp(rows, 2, 8) * ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().WindowPadding.Y * 2;
        using (ImRaii.PushColor(ImGuiCol.ChildBg, ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg] with { W = 0.55f }))
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, S(5)))
        using (var list = ImRaii.Child("##feLayers", new Vector2(0, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
            if (list)
            {
                foreach (var section in sections)
                    if (sections.Count == 1 || DrawSectionHeader(section))
                        DrawSectionRows(section);
                if (afterLayerList is { } act)
                {
                    afterLayerList = null;
                    act();
                }
            }
    }
}
