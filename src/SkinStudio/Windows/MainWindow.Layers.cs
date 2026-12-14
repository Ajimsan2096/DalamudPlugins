using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private bool viewNormal;

    private static string SlotName(BodySlot slot) => slot switch
    {
        BodySlot.Body => T("Torso", "Torso"),
        BodySlot.Hands => T("Hands", "Manos"),
        BodySlot.Legs => T("Legs", "Piernas"),
        BodySlot.Feet => T("Feet", "Pies"),
        _ => T("Other", "Otro"),
    };

    private static string GroupLabel(SkinGroup g) =>
        string.Join(" + ", g.Slots.Select(SlotName)) + "  ·  " + (g.Diffuse?.FileName ?? g.Normal?.FileName ?? "?");

    private SkinGroup? CurrentGroup
    {
        get
        {
            var scan = Ws.Scan;
            if (scan == null || scan.Groups.Count == 0)
                return null;
            var g = selectedGroup != null ? scan.Groups.FirstOrDefault(x => x.Key == selectedGroup) : null;
            g ??= scan.Groups[0];
            selectedGroup = g.Key;
            return g;
        }
    }

    private void DrawLeft()
    {
        FitNewLayers();

        // ---- skins
        var skinsStart = ImGui.GetCursorScreenPos();
        ImGui.TextColored(Accent, T("Skin", "Piel"));
        var current = CurrentGroup;
        if (Ws.Scan is { } scan)
        {
            foreach (var g in scan.Groups)
            {
                if (ImGui.Selectable(GroupLabel(g) + "##" + g.Key, g == current))
                    selectedGroup = g.Key;
                Tooltip((g.Diffuse != null ? T("Colour: ", "Color: ") + g.Diffuse.GamePath + "\n" : string.Empty) +
                        (g.Normal != null ? T("Normal map: ", "Normal map: ") + g.Normal.GamePath + "\n" : string.Empty) +
                        string.Join("\n", g.Parts.Select(p => SlotName(p.Slot) + ": " + p.ModelSource)));
            }
            var fromGear = scan.Groups.SelectMany(g => g.Parts).Where(p => p.FromGear).Select(p => SlotName(p.Slot)).Distinct().ToList();
            if (fromGear.Count > 0)
            {
                ImGui.PushTextWrapPos();
                ImGui.TextColored(Orange, TF("{0}: only the skin your gear leaves visible (the base body could not be read).",
                                             "{0}: solo la piel que deja ver tu equipo (no se pudo leer el cuerpo base).", string.Join(", ", fromGear)));
                ImGui.PopTextWrapPos();
            }
        }
        else
            ImGui.TextColored(Muted, T("Not read yet.", "Aún no se ha leído."));

        if (Ws.Scan != null)
            Spot("left.skins", skinsStart);
        ImGui.Spacing();
        var kindStart = ImGui.GetCursorScreenPos();
        if (ImGui.RadioButton(T("Colour", "Color"), !viewNormal))
            viewNormal = false;
        ImGui.SameLine();
        if (ImGui.RadioButton(T("Normal map", "Normal map"), viewNormal))
            viewNormal = true;
        if (Ws.Scan != null)
            Tut.AnchorRect("left.kind", kindStart, ImGui.GetItemRectMax());
        Tooltip(T("Which texture of the skin the canvas shows.", "Qué textura de la piel muestra el lienzo."));

        ImGui.Separator();

        // ---- layers
        ImGui.TextColored(Accent, T("Layers", "Capas"));
        using (ImRaii.Disabled(current == null))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Image, T("Picture", "Imagen")))
                AddLayer(LayerKind.Color);
            if (current != null)
                Tut.Anchor("left.addPicture");
            Tooltip(T("Add a picture (tattoo, freckles, make-up…). PNG with transparency works best.",
                      "Añade una imagen (tatuaje, pecas, maquillaje…). Mejor un PNG con transparencia."));
            ImGui.SameLine();
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Mountain, T("Normal map", "Normal map")))
                AddLayer(LayerKind.Normal);
            if (current != null)
                Tut.Anchor("left.addNormal");
            Tooltip(T("Add a normal map (scars, muscles, stitches…): it is blended with the skin's own relief.",
                      "Añade un normal map (cicatrices, músculos, costuras…): se mezcla con el relieve propio de la piel."));
        }
        ImGui.SameLine();
        using (ImRaii.Disabled(!history.CanUndo))
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Undo))
                Undo();
        Tooltip(T("Undo (Ctrl+Z)", "Deshacer (Ctrl+Z)"));
        ImGui.SameLine();
        using (ImRaii.Disabled(!history.CanRedo))
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Redo))
                Redo();
        Tooltip(T("Redo (Ctrl+Y)", "Rehacer (Ctrl+Y)"));
        ImGui.SameLine();
        var anyShown = Cfg.Layers.Any(l => l.Visible);
        using (ImRaii.Disabled(Cfg.Layers.Count == 0))
            if (ImGuiComponents.IconButton(anyShown ? FontAwesomeIcon.EyeSlash : FontAwesomeIcon.Eye))
            {
                Remember();
                foreach (var l in Cfg.Layers)
                    l.Visible = !anyShown;
                Ws.Save();
            }
        Tooltip(anyShown
            ? T("Hide every layer for now, to compare with your skin as it was. Nothing is deleted.",
                "Oculta todas las capas por ahora, para comparar con tu piel como estaba. No se borra nada.")
            : T("Show every layer again.", "Vuelve a mostrar todas las capas."));

        var layersStart = ImGui.GetCursorScreenPos();
        var listHeight = Math.Min(Cfg.Layers.Count, 7) * ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().WindowPadding.Y;
        using (var list = ImRaii.Child("##layers", new Vector2(0, Math.Max(listHeight, ImGui.GetFrameHeight() * 2)), true))
        {
            if (list)
            {
                if (Cfg.Layers.Count == 0)
                    ImGui.TextColored(Muted, T("No layers yet.", "Todavía no hay capas."));
                // Top of the list = drawn last (on top), like in painting programs.
                for (var i = Cfg.Layers.Count - 1; i >= 0; i--)
                    DrawLayerRow(Cfg.Layers[i], i);
            }
        }
        Spot("left.layers", layersStart with { Y = layersStart.Y - ImGui.GetFrameHeightWithSpacing() });

        if (SelectedLayer is { } sel)
            DrawProperties(sel);
    }

    private void DrawLayerRow(Layer l, int index)
    {
        using var id = ImRaii.PushId(l.Id.ToString());
        var visible = l.Visible;
        if (ImGui.Checkbox("##vis", ref visible))
        {
            Remember();
            l.Visible = visible;
            Ws.Save();
        }
        Tooltip(T("Show or hide this layer. A hidden layer is kept, but is neither painted nor saved in the mod.",
                  "Muestra u oculta esta capa. Una capa oculta se conserva, pero no se pinta ni se guarda en el mod."));
        ImGui.SameLine();
        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.TextColored(Muted, (l.Kind == LayerKind.Color ? FontAwesomeIcon.Image : FontAwesomeIcon.Mountain).ToIconString());
        ImGui.SameLine();
        var onOther = l.Mode == PlacementMode.Uv && l.GroupKey != selectedGroup;
        var label = (l.Name.Length > 0 ? l.Name : Path.GetFileName(l.ImagePath)) + (l.Image != null ? string.Empty : l.ImageError != null ? T("  (can't open)", "  (no se puede abrir)") : T("  (loading…)", "  (cargando…)"));
        using (ImRaii.PushColor(ImGuiCol.Text, Muted, onOther))
            if (ImGui.Selectable(label, selectedLayer == l.Id))
            {
                selectedLayer = l.Id;
                if (onOther && Ws.Group(l.GroupKey) != null)
                    selectedGroup = l.GroupKey;
            }
        if (l.ImageError != null)
            Tooltip(l.ImagePath + "\n" + l.ImageError);
        else if (Ws.OffSkin.Contains(l.Id))
            Tooltip(T("Not on the body: nothing is painted.", "No está sobre el cuerpo: no se pinta nada."));
        else if (onOther && Ws.Group(l.GroupKey) is { } g)
            Tooltip(TF("On another skin: {0}", "En otra piel: {0}", GroupLabel(g)));
    }

    private void DrawProperties(Layer l)
    {
        ImGui.Separator();
        var propsStart = ImGui.GetCursorScreenPos();
        using var id = ImRaii.PushId("props" + l.Id);
        ImGui.TextColored(Accent, T("Selected layer", "Capa seleccionada"));

        // Order and actions
        var index = Cfg.Layers.IndexOf(l);
        using (ImRaii.Disabled(index >= Cfg.Layers.Count - 1))
            if (ImGuiComponents.IconButton(FontAwesomeIcon.ArrowUp))
            {
                Remember();
                (Cfg.Layers[index], Cfg.Layers[index + 1]) = (Cfg.Layers[index + 1], Cfg.Layers[index]);
                Ws.Save();
            }
        Tooltip(T("Move up (drawn over the layers below)", "Subir (se pinta encima de las de abajo)"));
        ImGui.SameLine();
        using (ImRaii.Disabled(index <= 0))
            if (ImGuiComponents.IconButton(FontAwesomeIcon.ArrowDown))
            {
                Remember();
                (Cfg.Layers[index], Cfg.Layers[index - 1]) = (Cfg.Layers[index - 1], Cfg.Layers[index]);
                Ws.Save();
            }
        Tooltip(T("Move down", "Bajar"));
        ImGui.SameLine();
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Copy))
        {
            Remember();
            var copy = l.Clone();
            copy.Center += new Vector2(0.03f, 0.03f);
            Cfg.Layers.Insert(index + 1, copy);
            selectedLayer = copy.Id;
            Ws.Save();
        }
        Tooltip(T("Duplicate", "Duplicar"));
        ImGui.SameLine();
        if (ImGuiComponents.IconButton(FontAwesomeIcon.FolderOpen))
            ChangePicture(l);
        Tooltip(T("Change the picture", "Cambiar la imagen") + "\n" + l.ImagePath);
        ImGui.SameLine();
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Trash))
            DeleteLayer(l);
        Tooltip(T("Delete (Del)", "Borrar (Supr)"));

        if (Ws.OffSkin.Contains(l.Id))
            ImGui.TextColored(Orange, T("This layer is not on the body: move it over a tinted part of the texture.",
                                        "Esta capa no está sobre el cuerpo: muévela encima de una zona coloreada de la textura."));

        var w = S(200);
        var name = l.Name;
        ImGui.SetNextItemWidth(w);
        if (ImGui.InputText(T("Name", "Nombre"), ref name, 80))
            l.Name = name;
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.SaveConfig();

        var kind = (int)l.Kind;
        ImGui.SetNextItemWidth(w);
        var kinds = new[] { T("Colour (picture)", "Color (imagen)"), T("Relief (normal map)", "Relieve (normal map)") };
        if (ImGui.Combo(T("Type", "Tipo"), ref kind, kinds, kinds.Length))
            Edit(() => l.Kind = (LayerKind)kind);

        SliderEdit(T("Opacity", "Opacidad"), l.Opacity, 0f, 1f, "%.2f", v => l.Opacity = v);

        if (l.Kind == LayerKind.Color)
        {
            var blend = (int)l.Blend;
            var blends = new[] { T("Normal", "Normal"), T("Multiply", "Multiplicar"), T("Screen", "Trama"), T("Overlay", "Superponer") };
            ImGui.SetNextItemWidth(w);
            if (ImGui.Combo(T("Blend", "Fusión"), ref blend, blends, blends.Length))
                Edit(() => l.Blend = (BlendMode)blend);
            Tooltip(T("Multiply darkens like ink and keeps the skin's shading; Normal paints the picture as it is.",
                      "Multiplicar oscurece como la tinta y conserva el sombreado de la piel; Normal pinta la imagen tal cual."));
            var tint = l.Tint;
            ImGui.SetNextItemWidth(w);
            if (ImGui.ColorEdit4(T("Tint", "Tinte"), ref tint, ImGuiColorEditFlags.AlphaPreviewHalf))
                l.Tint = tint;
            TrackEdit();
        }
        else
        {
            SliderEdit(T("Strength", "Intensidad"), l.Strength, 0f, 2f, "%.2f", v => l.Strength = v);
            var gl = l.OpenGlNormal;
            if (ImGui.Checkbox(T("OpenGL normal map (green up)", "Normal map OpenGL (verde arriba)"), ref gl))
                Edit(() => l.OpenGlNormal = gl);
            Tooltip(T("Turn this on if bumps look like dents (Blender and many sites make OpenGL normal maps).",
                      "Actívalo si los bultos parecen hundidos (Blender y muchas webs hacen normal maps OpenGL)."));
        }

        var mirror = l.Mirror;
        if (ImGui.Checkbox(T("Mirror", "Espejo"), ref mirror))
            Edit(() => l.Mirror = mirror);
        Spot("left.properties", propsStart);

        DrawAdjust(l);
        DrawTools(l);

        var placementStart = ImGui.GetCursorScreenPos();
        DrawPlacement(l, w);
        Spot("left.placement", placementStart);
    }

    private void DrawPlacement(Layer l, float w)
    {
        ImGui.Spacing();
        var mode = (int)l.Mode;
        var modes = new[] { T("On the texture (flat)", "Sobre la textura (plana)"), T("On the body (3D)", "Sobre el cuerpo (3D)") };
        ImGui.SetNextItemWidth(w);
        if (ImGui.Combo(T("Placement", "Colocación"), ref mode, modes, modes.Length) && mode != (int)l.Mode)
        {
            // A layer covering much of the texture is an overlay made for its layout: as a sticker every part of it
            // would land on one spot. Ask first.
            if (mode == (int)PlacementMode.Projected && l.Size.X * l.Size.Y >= 0.25f)
                ImGui.OpenPopup("##overlayToBody");
            else
                SwitchPlacement(l, (PlacementMode)mode);
        }
        if (ImGui.BeginPopup("##overlayToBody"))
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + S(360));
            ImGui.TextColored(Orange, T("This layer covers a large part of the texture.", "Esta capa cubre gran parte de la textura."));
            ImGui.TextWrapped(T("It looks like an overlay made for your body's texture layout: it belongs flat on the texture. As a sticker on the body, the whole picture is projected onto one spot, every tattoo in it at once.\n\nTo put one tattoo from it on the body, crop that tattoo into its own picture and add it as a new layer.",
                                "Parece un overlay hecho para el mapa de textura de tu cuerpo: va plano sobre la textura. Como calcomanía sobre el cuerpo, la imagen entera se proyecta en un solo sitio, con todos sus tatuajes a la vez.\n\nPara poner en el cuerpo un solo tatuaje de ella, recórtalo en su propia imagen y añádelo como capa nueva."));
            ImGui.PopTextWrapPos();
            if (ImGui.Button(T("Keep it flat", "Dejarla plana")))
                ImGui.CloseCurrentPopup();
            ImGui.SameLine();
            if (ImGui.Button(T("Put it on the body anyway", "Ponerla en el cuerpo igualmente")))
            {
                ImGui.CloseCurrentPopup();
                SwitchPlacement(l, PlacementMode.Projected);
            }
            ImGui.EndPopup();
        }
        Tooltip(T("Flat: placed on the texture, follows its UV layout. On the body: projected like a sticker from the 3D view, so it can cross from one part to another without cuts.",
                  "Plana: se coloca sobre la textura y sigue su mapa UV. Sobre el cuerpo: se proyecta como una calcomanía desde la vista 3D, así puede pasar de una parte a otra sin cortes."));

        if (l.Mode == PlacementMode.Projected)
        {
            ImGui.TextColored(Muted, T("Drag it over the body in the 3D view", "Arrástrala por el cuerpo en la vista 3D"));
            var cm = l.WorldSize * 100f;
            ImGui.SetNextItemWidth(w);
            if (ImGui.DragFloat2(T("Size (cm)", "Tamaño (cm)"), ref cm, 0.1f, 0.5f, 200f, "%.1f"))
                l.WorldSize = Vector2.Max(cm / 100f, new Vector2(0.005f));
            TrackEdit();
            RotationSlider(l, w);
            var wrap = l.Wrap;
            if (ImGui.Checkbox(T("Wrap around", "Envolver"), ref wrap))
                Edit(() => l.Wrap = wrap);
            Tooltip(T("Rolls the picture around the arm, leg or waist under it like a band, so it carries on round the back instead of fading at the sides. A picture wider than the limb's girth is cut where its ends meet.",
                      "Enrolla la imagen alrededor del brazo, la pierna o la cintura que tiene debajo, como una banda, para que siga por detrás en vez de desvanecerse por los lados. Si la imagen es más ancha que el contorno, se corta donde se juntan sus extremos."));
            using (ImRaii.Disabled(l.Wrap))
            {
                var depth = l.Depth * 100f;
                ImGui.SetNextItemWidth(w);
                if (ImGui.SliderFloat(T("Depth (cm)", "Profundidad (cm)"), ref depth, 0.5f, 40f, "%.1f"))
                    l.Depth = depth / 100f;
                TrackEdit();
                Tooltip(T("How far in front of and behind its centre it reaches. Lower it if it also paints an arm or the other side.",
                          "Hasta dónde llega por delante y por detrás de su centro. Bájala si también pinta un brazo o el otro lado."));
                var angle = l.MaxAngle;
                ImGui.SetNextItemWidth(w);
                if (ImGui.SliderFloat(T("Wrap angle", "Ángulo de envoltura"), ref angle, 10f, 120f, "%.0f°"))
                    l.MaxAngle = angle;
                TrackEdit();
                Tooltip(T("How far around curves it wraps before fading out.", "Cuánto rodea las curvas antes de desvanecerse."));
            }
            if (ImGui.SmallButton(T("Keep picture proportions", "Proporciones de la imagen")) && l.Image != null)
                Edit(() => l.WorldSize = new Vector2(l.WorldSize.X, l.WorldSize.X * l.Image.Height / l.Image.Width));
            ImGui.SameLine();
            if (ImGui.SmallButton(T("Straighten", "Enderezar")))
                Edit(() =>
                {
                    l.Rotation = 0;
                    l.Up = Vector3.UnitY;
                });
            if (view != View.Body && ImGui.SmallButton(T("Show in 3D", "Ver en 3D")))
                view = View.Body;
            return;
        }

        if (Ws.Scan is { } scan && scan.Groups.Count > 1)
        {
            var gi = Math.Max(0, scan.Groups.FindIndex(g => g.Key == l.GroupKey));
            var labels = scan.Groups.Select(GroupLabel).ToArray();
            ImGui.SetNextItemWidth(w);
            if (ImGui.Combo(T("Skin", "Piel"), ref gi, labels, labels.Length))
                Edit(() => l.GroupKey = scan.Groups[gi].Key);
        }
        ImGui.TextColored(Muted, T("Drag it on the texture", "Arrástrala sobre la textura"));
        var center = l.Center;
        ImGui.SetNextItemWidth(w);
        if (ImGui.DragFloat2(T("Position", "Posición"), ref center, 0.001f, -0.5f, 1.5f, "%.3f"))
            l.Center = center;
        TrackEdit();
        var size = l.Size;
        ImGui.SetNextItemWidth(w);
        if (ImGui.DragFloat2(T("Size", "Tamaño"), ref size, 0.001f, 0.002f, 2f, "%.3f"))
            l.Size = Vector2.Max(size, new Vector2(0.002f));
        TrackEdit();
        RotationSlider(l, w);
        if (ImGui.SmallButton(T("Keep picture proportions", "Proporciones de la imagen")))
            Edit(() => FitAspect(l, l.Size.X));
        ImGui.SameLine();
        if (ImGui.SmallButton(T("Straighten", "Enderezar")))
            Edit(() => l.Rotation = 0);
        ImGui.SameLine();
        if (ImGui.SmallButton(T("Fill the texture", "Llenar la textura")))
            Edit(() =>
            {
                l.Center = new Vector2(0.5f);
                l.Size = Vector2.One;
                l.Rotation = 0;
            });
        Tooltip(T("Covers the whole texture exactly: for overlays made for this body's texture layout.",
                  "Cubre toda la textura exactamente: para overlays hechos para el mapa de textura de este cuerpo."));
    }

    private void RotationSlider(Layer l, float w)
    {
        var deg = l.Rotation * 180f / MathF.PI;
        ImGui.SetNextItemWidth(w);
        if (ImGui.SliderFloat(T("Rotation", "Rotación"), ref deg, -180f, 180f, "%.0f°"))
            l.Rotation = deg * MathF.PI / 180f;
        TrackEdit();
    }

    /// <summary>Flat ↔ on the body, keeping the layer where it is (its centre must be on the body).</summary>
    private void SwitchPlacement(Layer l, PlacementMode mode)
    {
        if (Ws.Scan is not { } scan)
            return;
        Remember();
        bool ok;
        if (mode == PlacementMode.Projected)
            ok = Ws.Group(l.GroupKey) is { } g && Placement.ToProjected(l, g.Surfaces, Vector3.UnitY);
        else
        {
            // The skin with the vertex nearest to the layer's centre.
            var best = scan.Groups.OrderBy(g => g.Surfaces.SelectMany(s => s.Positions).Select(p => Vector3.DistanceSquared(p, l.Origin)).DefaultIfEmpty(float.MaxValue).Min()).FirstOrDefault();
            ok = best != null && Placement.ToUv(l, best.Surfaces, best.Key);
            if (ok)
                selectedGroup = best!.Key;
        }
        if (!ok)
        {
            Undo();
            Plugin.Notify(T("Move the layer over the body first.", "Mueve antes la capa encima del cuerpo."), true);
            return;
        }
        view = mode == PlacementMode.Projected ? View.Body : View.Texture;
        Ws.Save();
    }

    /// <summary>A slider whose drag is one undo step, painted again when it is released.</summary>
    private void SliderEdit(string label, float value, float min, float max, string format, Action<float> set)
    {
        ImGui.SetNextItemWidth(S(200));
        if (ImGui.SliderFloat(label, ref value, min, max, format))
            set(value);
        TrackEdit();
    }

    /// <summary>For the item just drawn: remember the state when editing starts, repaint while it changes, save at the end.</summary>
    private void TrackEdit()
    {
        if (ImGui.IsItemActivated())
            Remember();
        if (ImGui.IsItemEdited())
            Ws.MarkDirty();
        if (ImGui.IsItemDeactivatedAfterEdit())
            Ws.Save();
    }

    private void Edit(Action change)
    {
        Remember();
        change();
        Ws.Save();
    }

    private void DeleteLayer(Layer l)
    {
        Remember();
        Cfg.Layers.Remove(l);
        if (selectedLayer == l.Id)
            selectedLayer = null;
        Ws.Save();
    }

    private string PictureFilter(LayerKind kind) =>
        (kind == LayerKind.Color ? T("Pictures", "Imágenes") : T("Normal maps", "Normal maps")) + "{" + string.Join(',', ImageLoader.Extensions) + "}";

    private string StartFolder =>
        Directory.Exists(Cfg.LastImageFolder) ? Cfg.LastImageFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

    private void AddLayer(LayerKind kind)
    {
        var group = CurrentGroup;
        if (group == null)
            return;
        fileDialog.OpenFileDialog(kind == LayerKind.Color ? T("Add a picture", "Añadir una imagen") : T("Add a normal map", "Añadir un normal map"),
                                  PictureFilter(kind), (ok, files) =>
        {
            if (!ok || files.Count == 0)
                return;
            Cfg.LastImageFolder = Path.GetDirectoryName(files[0]) ?? string.Empty;
            Remember();
            foreach (var file in files)
            {
                var layer = new Layer
                {
                    Name = Path.GetFileNameWithoutExtension(file),
                    ImagePath = file,
                    Kind = kind,
                    Blend = BlendMode.Normal,
                    GroupKey = group.Key,
                    Center = ViewCenter(),
                    Size = Vector2.Zero, // set from the picture's proportions once it is loaded
                };
                if (view == View.Body)
                    PlaceOnBody(layer);
                Cfg.Layers.Add(layer);
                selectedLayer = layer.Id;
                _ = Ws.LoadImage(layer);
            }
            Ws.Save();
        }, 8, StartFolder, true);
    }

    private void ChangePicture(Layer l)
    {
        fileDialog.OpenFileDialog(T("Change the picture", "Cambiar la imagen"), PictureFilter(l.Kind), (ok, files) =>
        {
            if (!ok || files.Count == 0)
                return;
            Cfg.LastImageFolder = Path.GetDirectoryName(files[0]) ?? string.Empty;
            Remember();
            l.ImagePath = files[0];
            l.Image = null;
            _ = Ws.LoadImage(l);
            Ws.Save();
        }, 1, StartFolder, true);
    }

    /// <summary>New layers get their size once their picture is loaded: a quarter of the texture wide, its own proportions.</summary>
    private void FitNewLayers()
    {
        foreach (var l in Cfg.Layers.Where(l => l.Image != null))
        {
            if (l.Mode == PlacementMode.Uv && l.Size == Vector2.Zero)
            {
                FitAspect(l, 0.25f);
                Ws.Save();
            }
            else if (l.Mode == PlacementMode.Projected && l.WorldSize == Vector2.Zero)
            {
                l.WorldSize = new Vector2(0.12f, 0.12f * l.Image!.Height / l.Image.Width);
                l.Depth = Placement.DefaultDepth(l.WorldSize);
                Ws.Save();
            }
        }
    }

    private void FitAspect(Layer l, float width)
    {
        if (l.Image == null)
            return;
        var tex = Ws.Group(l.GroupKey)?.Diffuse?.Image ?? Ws.Group(l.GroupKey)?.Normal?.Image;
        var texAspect = tex != null ? tex.Width / (float)tex.Height : 1f;
        l.Size = new Vector2(width, width * l.Image.Height / l.Image.Width * texAspect);
    }
}
