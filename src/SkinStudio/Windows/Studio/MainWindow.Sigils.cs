using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// Cybersigilism: a window of the ready-made sigil designs (<see cref="Sigils"/>). A click adds one as a picture layer,
/// as a tattoo (black ink) or as a scar (pale pink, raised on the relief).
/// </summary>
internal sealed partial class MainWindow
{
    private const string SigilPopup = "##sigils";
    /// <summary>The side of a thumbnail's box, in pixels of the picture.</summary>
    private const int SigilThumb = 96;
    /// <summary>The tallest a sigil is drawn for a layer, and its widest.</summary>
    private const int SigilHeight = 1024, SigilMaxWidth = 2048;

    private readonly Dictionary<int, IDalamudTextureWrap> sigilThumbs = new();
    /// <summary>0: tattoo, 1: scar.</summary>
    private int sigilAs;

    private void DisposeSigils()
    {
        foreach (var wrap in sigilThumbs.Values)
            wrap.Dispose();
        sigilThumbs.Clear();
    }

    /// <summary>The thumbnail of design <paramref name="index"/>, made a few per frame so opening the window doesn't stall.</summary>
    private IDalamudTextureWrap? SigilThumbOf(int index, ref int budget)
    {
        if (sigilThumbs.TryGetValue(index, out var wrap))
            return wrap;
        if (budget <= 0)
            return null;
        budget--;
        var aspect = Sigils.Aspect(index);
        var img = Sigils.Draw(index, aspect > 1 ? (int)(SigilThumb / aspect) : SigilThumb);
        // White ink here: the window tints it (black for a tattoo, pink for a scar).
        for (var p = 0; p < img.Pixels.Length; p += 4)
            img.Pixels[p] = img.Pixels[p + 1] = img.Pixels[p + 2] = 255;
        wrap = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(img.Width, img.Height), img.Pixels, "SkinStudio sigil");
        sigilThumbs[index] = wrap;
        return wrap;
    }

    private void DrawSigilPopup(SkinGroup? group)
    {
        ImGui.SetNextWindowSize(new Vector2(S(560), S(520)));
        using var popup = ImRaii.Popup(SigilPopup);
        if (!popup || group == null)
            return;
        Ui.Icon(FontAwesomeIcon.Cross, Ui.Ink);
        ImGui.SameLine();
        ImGui.TextUnformatted(TF("Cybersigilism · {0} designs", "Cybersigilism · {0} diseños", Sigils.Count));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + S(540));
        ImGui.TextColored(Muted, T("Sharp, thorny linework: spines, gothic crosses, wings, bands, crescents and curls. Click one to add it as a layer, then move, turn and scale it like any picture.",
                                   "Líneas afiladas y espinosas: columnas, cruces góticas, alas, brazaletes, medias lunas y espirales. Haz clic en uno para añadirlo como capa y luego muévelo, gíralo y escálalo como cualquier imagen."));
        ImGui.PopTextWrapPos();
        var hasRelief = group.TextureFor(LayerKind.Normal) != null;
        Ui.Segmented("sigilAs", new (FontAwesomeIcon?, string, string?)[]
        {
            (FontAwesomeIcon.PenNib, T("Tattoo", "Tatuaje"), T("Black ink. Change its colour with the layer's tint.", "Tinta negra. Cambia su color con el tinte de la capa.")),
            (FontAwesomeIcon.BandAid, T("Scar", "Cicatriz"),
             hasRelief
                 ? T("Pale pink and raised on the skin's relief, like a healed cut. Its colour and height can be changed in the layer.",
                     "Rosa pálido y levantado en el relieve de la piel, como un corte curado. Su color y su altura se cambian en la capa.")
                 : T("Pale pink. This skin has no relief texture, so it can't be raised.", "Rosa pálido. Esta piel no tiene textura de relieve, así que no se puede levantar.")),
        }, ref sigilAs);
        ImGui.Dummy(Ui.S(0, 2));

        using var child = ImRaii.Child("##sigilGrid", new Vector2(-1, -1), false);
        if (!child)
            return;
        var cell = S(80);
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var perRow = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + gap) / (cell + gap)));
        var budget = 8;
        var draw = ImGui.GetWindowDrawList();
        var skin = ImGui.GetColorU32(sigilAs == 1 ? new Vector4(0.78f, 0.62f, 0.55f, 1) : new Vector4(0.93f, 0.86f, 0.80f, 1));
        var ink = ImGui.GetColorU32(sigilAs == 1 ? new Vector4(0.98f, 0.80f, 0.78f, 1) : new Vector4(0.06f, 0.05f, 0.05f, 1));
        for (var i = 0; i < Sigils.Count; i++)
        {
            if (i % perRow != 0)
                ImGui.SameLine();
            var at = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton($"##sigil{i}", new Vector2(cell)))
            {
                AddSigil(group, i, sigilAs == 1);
                ImGui.CloseCurrentPopup();
            }
            var hovered = ImGui.IsItemHovered();
            if (!ImGui.IsItemVisible())
                continue;
            draw.AddRectFilled(at, at + new Vector2(cell), skin, S(4));
            if (hovered)
                draw.AddRect(at, at + new Vector2(cell), ImGui.GetColorU32(ImGuiCol.ButtonHovered), S(4), ImDrawFlags.None, S(2));
            if (SigilThumbOf(i, ref budget) is { } wrap)
            {
                var fit = (cell - S(8)) / MathF.Max(wrap.Width, wrap.Height);
                var size = new Vector2(wrap.Width, wrap.Height) * fit;
                var min = at + (new Vector2(cell) - size) / 2;
                draw.AddImage(wrap.Handle, min, min + size, Vector2.Zero, Vector2.One, ink);
            }
            if (hovered)
                Tooltip(TF("Design {0}", "Diseño {0}", i + 1));
        }
    }

    /// <summary>
    /// Adds design <paramref name="index"/> as a picture layer: written once as a PNG in the plugin's folder (so the
    /// project keeps it like any picture), placed where the view is looking, the move tool ready.
    /// </summary>
    private void AddSigil(SkinGroup group, int index, bool scar)
    {
        string file;
        try
        {
            var dir = Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "sigils");
            Directory.CreateDirectory(dir);
            file = Path.Combine(dir, $"cybersigil_{index + 1:000}.png");
            if (!File.Exists(file))
            {
                var height = (int)MathF.Min(SigilHeight, SigilMaxWidth / Sigils.Aspect(index));
                PngWriter.Write(file, Sigils.Draw(index, height));
            }
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Couldn't write a sigil");
            Plugin.Notify(T("Couldn't save the design's picture in the plugin's folder.", "No se pudo guardar la imagen del diseño en la carpeta del plugin."), true);
            return;
        }
        var layer = new Layer
        {
            Name = scar ? TF("Scar · sigil {0}", "Cicatriz · sigilo {0}", index + 1) : TF("Sigil {0}", "Sigilo {0}", index + 1),
            ImagePath = file,
            Kind = LayerKind.Color,
            Blend = BlendMode.Normal,
            GroupKey = group.Key,
            Center = ViewCenter(),
            Size = Vector2.Zero, // set from the picture's proportions once it is loaded
        };
        if (scar)
        {
            // Pale pink in place of the black ink, and the lines raised on the relief.
            layer.Tint = ScarColour with { W = 1 };
            layer.TintMode = TintMode.Replace;
            layer.Opacity = 0.6f;
            if (group.TextureFor(LayerKind.Normal) != null)
            {
                layer.InkRelief = 1.2f;
                layer.ReliefFrom = ReliefSource.Detail;
            }
        }
        if (view == View.Body)
            PlaceOnBody(layer);
        Ed.Add(layer);
        _ = Ws.Pictures.Load(layer);
        tool = Tool.Move;
    }
}
