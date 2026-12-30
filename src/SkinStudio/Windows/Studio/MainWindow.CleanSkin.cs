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
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>Erasing what is part of the skin that is worn: choosing the skin to bring back, and the layers that do it.</summary>
internal sealed partial class MainWindow
{
    /// <summary>Under this it is another skin, or the same texture laid out for another body.</summary>
    private const float MuchAlike = 0.5f;

    private readonly SkinEraser eraser = new();
    private readonly Dictionary<CleanSkin, (IDalamudTextureWrap Skin, IDalamudTextureWrap Changes)> cleanThumbs = new();
    private bool cleanBusy;
    /// <summary>The layers another skin is being chosen for.</summary>
    private readonly HashSet<Guid> cleanReplaces = new();

    private void DisposeCleanSkin()
    {
        eraser.Dispose();
        ForgetCleanThumbs();
    }

    private void ForgetCleanThumbs()
    {
        foreach (var (skin, changes) in cleanThumbs.Values)
        {
            skin.Dispose();
            changes.Dispose();
        }
        cleanThumbs.Clear();
    }

    private static string? CleanSkinProblem(SkinGroup group) =>
        group.IsFace ? T("For the face use “Make-up…”: it has a clean face to paint with.", "Para la cara usa «Maquillaje…»: tiene una cara limpia con la que pintar.")
        : CleanSkinFinder.Fits(group) ? null
        : T("This skin has no texture of that kind to paint on.", "Esta piel no tiene una textura de ese tipo donde pintar.");

    private void LookForCleanSkin(SkinGroup group)
    {
        ForgetCleanThumbs();
        var scan = Ws.Scan!;
        try
        {
            eraser.Look(scan, group, plugin.Penumbra.ModDirectory() ?? string.Empty,
                        plugin.Penumbra.EnabledMods(scan.Collection).Select(m => m.Folder).ToHashSet(StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: no mods from Penumbra to look for clean skin");
            eraser.Look(scan, group, string.Empty, new HashSet<string>());
        }
    }

    private void DrawCleanSkin(SkinGroup? group)
    {
        if (group == null || Ws.Scan is not { } scan)
        {
            Ui.Hint(T("Read your body first.", "Primero lee tu cuerpo."));
            return;
        }
        if (CleanSkinProblem(group) is { } problem)
        {
            Ui.Hint(problem);
            return;
        }
        if (!eraser.Looked(scan, group))
            LookForCleanSkin(group);
        Ui.Hint(T("A tattoo that comes in your skin is part of it, so to erase it the skin that was under it is needed. These are the skins for the same texture in the mods you have on: choose the one without the tattoo. The second picture marks in pink what each one can erase.",
                  "Un tatuaje que viene en tu piel es parte de ella, así que para borrarlo hace falta la piel que había debajo. Estas son las pieles para la misma textura de los mods que tienes activados: elige la que no lleva el tatuaje. La segunda imagen marca en rosa lo que puede borrar cada una."));
        using (ImRaii.Disabled(eraser.Busy))
        {
            if (Ui.Button(FontAwesomeIcon.FolderOpen, T("Open a mod or a picture…", "Abrir un mod o una imagen…"),
                          tooltip: T("If you don't have it on or installed: the body mod (.pmp, .ttmp2, zip…) or its colour texture (.tex, .png, .dds…). Nothing is installed.",
                                     "Si no la tienes activada o instalada: el mod del cuerpo (.pmp, .ttmp2, zip…) o su textura de color (.tex, .png, .dds…). No se instala nada.")))
                OpenCleanSkin();
            Ui.Flow(Ui.ButtonWidth(FontAwesomeIcon.Sync, T("Look again", "Buscar otra vez")));
            if (Ui.Button(FontAwesomeIcon.Sync, T("Look again", "Buscar otra vez")))
                LookForCleanSkin(group);
        }
        if (eraser.Busy)
            Ui.Status(T("Looking through your mods…", "Buscando en tus mods…"), StatusKind.Busy);
        if (eraser.Error is { } error)
            Ui.Status(error, StatusKind.Warning, true);
        var found = eraser.Found;
        if (found.Count == 0 && !eraser.Busy)
            Ui.Callout(FontAwesomeIcon.InfoCircle, Ui.Accent, T("No other skin was found", "No se encontró otra piel"),
                       T("None of the mods you have on has another skin for this texture. Turn on the body mod the tattoo was made on and look again, or open it here. If you can't find it, add a layer to paint by hand and cover the tattoo with the colour of the skin.",
                         "Ninguno de los mods que tienes activados tiene otra piel para esta textura. Activa el mod del cuerpo sobre el que se hizo el tatuaje y busca otra vez, o ábrelo aquí. Si no lo encuentras, añade una capa para pintar a mano y tapa el tatuaje con el color de la piel."));
        ImGui.Dummy(Ui.S(0, 2));
        using var child = ImRaii.Child("##cleanSkins", new Vector2(-1, -1), false);
        if (!child)
            return;
        for (var i = 0; i < found.Count; i++)
        {
            using var id = ImRaii.PushId(i);
            DrawCleanSkinRow(group, found[i].Skin, found[i].PaintedOn);
        }
    }

    private (IDalamudTextureWrap Skin, IDalamudTextureWrap Changes) CleanThumbs(CleanSkin skin)
    {
        static IDalamudTextureWrap Wrap(RgbaImage img) =>
            Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(img.Width, img.Height), img.Pixels, "SkinStudio clean skin");
        return cleanThumbs.TryGetValue(skin, out var both) ? both : cleanThumbs[skin] = (Wrap(skin.Thumb), Wrap(skin.Changes));
    }

    private void DrawCleanSkinRow(SkinGroup group, CleanSkin skin, bool paintedOn)
    {
        var side = S(72);
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, side + S(8));
        bool chosen;
        using (ImRaii.Disabled(cleanBusy))
            chosen = ImGui.Selectable("##skin", false, ImGuiSelectableFlags.None, size);
        var hovered = ImGui.IsItemHovered();
        if (!ImGui.IsItemVisible())
            return;
        var (picture, changes) = CleanThumbs(skin);
        var dl = ImGui.GetWindowDrawList();
        var shown = new Vector2(picture.Width, picture.Height) * (side / Math.Max(picture.Width, picture.Height));
        var corner = at + new Vector2(S(4)) + (new Vector2(side) - shown) / 2;
        dl.AddImage(picture.Handle, corner, corner + shown);
        corner.X += side + S(6);
        dl.AddImage(changes.Handle, corner, corner + shown);
        var x = at.X + side * 2 + S(22);
        var room = at.X + size.X - x - S(6);
        var line = ImGui.GetTextLineHeightWithSpacing();
        var y = at.Y + S(8);
        var name = skin.Mod.Length > 0 ? skin.Mod : T("The game's own skin", "La piel del propio juego");
        dl.AddText(new Vector2(x, y), ImGui.GetColorU32(ImGuiCol.Text), Fit(name, room));
        var detail = skin.Option.Length > 0 ? skin.Option : skin.Mod.Length > 0 ? Path.GetFileName(skin.Colour.Name.Replace('\\', '/')) : string.Empty;
        if (detail.Length > 0)
            dl.AddText(new Vector2(x, y + line), ImGui.GetColorU32(Muted), Fit(detail, room));
        var alike = skin.Same >= MuchAlike;
        var match = paintedOn ? T("Only erases what you painted", "Solo borra lo que pintaste tú") : TF("{0:0} % the same as yours", "Igual a la tuya en un {0:0} %", MathF.Floor(skin.Same * 100f));
        dl.AddText(new Vector2(x, y + line * 2), ImGui.GetColorU32(alike && !paintedOn ? Ui.Accent : Ui.Warning), Fit(match, room));
        if (hovered)
        {
            using var tip = ImRaii.Tooltip();
            var large = new Vector2(picture.Width, picture.Height) * S(1);
            ImGui.Image(picture.Handle, large);
            ImGui.SameLine();
            ImGui.Image(changes.Handle, large);
            using var wrapAt = ImRaii.TextWrapPos(ImGui.GetCursorPosX() + large.X * 2);
            ImGui.TextWrapped(name + (skin.Option.Length > 0 ? "\n" + skin.Option : string.Empty));
            ImGui.TextWrapped(T("Left, that skin. Right, in pink, all it can erase from yours: the tattoo has to be there.",
                                "A la izquierda, esa piel. A la derecha, en rosa, todo lo que puede borrar de la tuya: ahí tiene que salir el tatuaje."));
            ImGui.TextWrapped(paintedOn
                ? T("Your skin comes from a mod you saved with Body Studio, and this is the skin it was painted on. It only takes away what you painted: a tattoo that was already there stays.",
                    "Tu piel sale de un mod que guardaste con Body Studio, y esta es la piel sobre la que lo pintaste. Solo quita lo que pintaste tú: un tatuaje que ya estaba ahí se queda.")
                : alike
                ? T("Most of it is the same as your skin, so what you erase will blend in.", "Casi toda es igual que tu piel, así que lo que borres no se notará.")
                : T("It is quite different from your skin. It can be another skin, which will show at the edges, or be laid out for another body, which will paint it out of place.",
                    "Es bastante distinta de tu piel. Puede ser otra piel, que se notará en los bordes, o estar hecha para otro cuerpo, y entonces quedará fuera de sitio."));
        }
        if (chosen)
            _ = AddCleanSkin(group, skin);
    }

    private void OpenCleanSkin() =>
        fileDialog.OpenFileDialog(T("Open a skin without the tattoo", "Abrir una piel sin el tatuaje"), T("Mods and pictures", "Mods e imágenes") + "{" + string.Join(',', ModPack.Extensions) + "}", (ok, files) =>
        {
            if (!ok || files.Count == 0)
                return;
            Cfg.LastImageFolder = Path.GetDirectoryName(files[0]) ?? string.Empty;
            eraser.Open(files);
        }, 4, StartFolder, true);

    private async Task AddCleanSkin(SkinGroup group, CleanSkin skin)
    {
        if (cleanBusy)
            return;
        cleanBusy = true;
        try
        {
            var scan = Ws.Scan;
            var ready = await eraser.Prepare(skin);
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                if (ready.Count == 0 || Ws.Scan != scan)
                    return;
                var title = T("Clean skin", "Piel limpia") + (skin.Mod.Length > 0 ? " · " + skin.Mod : string.Empty);
                // Choosing another skin keeps what was already painted.
                var before = Layers.Where(l => l.Restores && l.GroupKey == group.Key && cleanReplaces.Contains(l.Id)).ToList();
                var painted = before.FirstOrDefault(l => l.Kind == LayerKind.Color) ?? before.FirstOrDefault();
                var added = ready.Select(r => CleanSkinFinder.LayerOf(group, r.Kind, title + " · " + r.Kind switch
                {
                    LayerKind.Color => T("colour", "color"),
                    LayerKind.Normal => T("relief", "relieve"),
                    _ => T("shine", "brillo"),
                }, r.File, r.Width, r.Height)).ToList();
                var name = LayerGroups.NextName(Layers, title);
                var link = added.Count > 1 ? Guid.NewGuid().ToString("N") : string.Empty;
                foreach (var l in added)
                    (l.LinkId, l.LinkName) = (link, added.Count > 1 ? name : string.Empty);
                foreach (var l in added.Where(_ => painted != null))
                    l.Mask = painted!.Mask?.Clone();
                if (before.Count > 0)
                {
                    Ed.Exchange(before.Select((l, i) => (l.Id, i == 0 ? (IReadOnlyList<Layer>)added : Array.Empty<Layer>())).ToList());
                    Ed.Selected = added[^1];
                }
                // Under everything else: tattoos added here stay on the clean skin.
                else
                    Ed.AddBelow(added);
                foreach (var l in added)
                    _ = Ws.Pictures.Load(l);
                selectedGroup = group.Key;
                if (added.Count > 1)
                    SelectGroup(link, added);
                else
                    selectedLink = null;
                cleanSkinMirror = false;
                SetTool(Tool.Brush);
                viewKind = LayerKind.Color;
                Close(Panel.CleanSkin);
                Plugin.Notify(T("Paint over the tattoo with the brush: the clean skin comes out where you paint. The eraser brings the tattoo back.",
                                "Pinta sobre el tatuaje con el pincel: la piel limpia aparece donde pintas. El borrador devuelve el tatuaje."), false);
            });
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: could not add clean skin");
            await Plugin.Framework.RunOnFrameworkThread(() =>
                Plugin.Notify(TF("That skin could not be added: {0}", "No se pudo añadir esa piel: {0}", ex.GetBaseException().Message), true));
        }
        finally
        {
            cleanBusy = false;
        }
    }

    /// <summary>The layers of clean skin that one brush stroke uncovers at the same time.</summary>
    private List<Layer> RestoredTogether(Layer l)
    {
        var all = l.LinkId.Length == 0 ? new List<Layer> { l } : Layers.Where(o => o == l || o.Restores && o.Image != null && o.LinkId == l.LinkId && o.GroupKey == l.GroupKey).ToList();
        return all.Where(o => o.Visible).ToList() is { Count: > 0 } visible ? visible : all;
    }

    private void DrawCleanSkinBrush(Layer l)
    {
        Ui.Hint(tool == Tool.Erase
            ? T("The eraser brings back the skin as it was, tattoo included.", "El borrador devuelve la piel como estaba, con el tatuaje.")
            : T("Paint over the tattoo with the brush: the clean skin comes out where you paint. The eraser brings the tattoo back.",
                "Pinta sobre el tatuaje con el pincel: la piel limpia aparece donde pintas. El borrador devuelve el tatuaje."));
        var layers = RestoredTogether(l);
        if (Ui.Button(FontAwesomeIcon.Undo, T("Start again", "Empezar de nuevo"), tooltip: T("Puts back all you erased from the skin.", "Devuelve todo lo que borraste de la piel.")))
            Edit(() => layers.ForEach(CleanSkinFinder.Hide));
        Ui.Flow(Ui.ButtonWidth(FontAwesomeIcon.Eraser, T("Erase everything", "Borrar todo")));
        if (Ui.Button(FontAwesomeIcon.Eraser, T("Erase everything", "Borrar todo"),
                      tooltip: T("Shows the clean skin on the whole body. Then use the eraser to keep only what you want.", "Muestra la piel limpia en todo el cuerpo. Después usa el borrador para conservar solo lo que quieras.")))
            Edit(() => layers.ForEach(x => x.Mask = null));
        Ui.Flow(Ui.ButtonWidth(FontAwesomeIcon.ExchangeAlt, T("Another skin…", "Otra piel…")));
        if (Ui.Button(FontAwesomeIcon.ExchangeAlt, T("Another skin…", "Otra piel…"),
                      tooltip: T("If the tattoo doesn't go away, that skin has it too: choose another. What you painted stays.", "Si el tatuaje no se va, es que esa piel también lo tiene: elige otra. Lo que pintaste se conserva.")))
        {
            Open(Panel.CleanSkin);
            cleanReplaces.Clear();
            cleanReplaces.UnionWith(Layers.Where(x => x == l || x.Restores && l.LinkId.Length > 0 && x.LinkId == l.LinkId).Select(x => x.Id));
        }
    }

    private void DrawCleanSkinLook(IReadOnlyList<Layer> layers)
    {
        var start = ImGui.GetCursorScreenPos();
        foreach (var l in layers.Reverse())
        {
            using var id = ImRaii.PushId("clean" + l.Id);
            var label = l.Kind switch
            {
                LayerKind.Color => T("Colour strength", "Intensidad del color"),
                LayerKind.Normal => T("Relief", "Relieve"),
                _ => T("Shine", "Brillo"),
            };
            SliderEdit(label, l.Opacity, 0f, 1f, "%.2f", v => l.Opacity = v);
        }
        if (layers.FirstOrDefault(l => l.Kind == LayerKind.Color) is { } colour)
        {
            Ui.Section(T("Match your skin", "Igualarla a tu piel"), FontAwesomeIcon.Palette);
            Ui.Hint(T("If the edges show because it is not quite the same tone.", "Por si se notan los bordes porque el tono no es del todo igual."));
            SliderEdit(T("Brightness", "Luminosidad"), colour.Brightness, -0.5f, 0.5f, "%.2f", v => colour.Brightness = v);
            SliderEdit(T("Saturation", "Saturación"), colour.Saturation, -1f, 1f, "%.2f", v => colour.Saturation = v);
            SliderEdit(T("Contrast", "Contraste"), colour.Contrast, -0.5f, 0.5f, "%.2f", v => colour.Contrast = v);
            SliderEdit(T("Hue", "Tono"), colour.Hue, -30f, 30f, "%.0f°", v => colour.Hue = v);
        }
        Spot("inspector.look", start);
    }
}
