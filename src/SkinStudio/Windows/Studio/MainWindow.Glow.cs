using System;
using System.Collections.Generic;
using System.Linq;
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
    private static string? GlowBlockText(GlowBlock block) => block switch
    {
        GlowBlock.None => null,
        GlowBlock.Fur => T("A Hrothgar's skin can't give off light: the game uses that place for the fur.",
                           "La piel de un Hrothgar no puede emitir luz: el juego usa ese sitio para el pelaje."),
        GlowBlock.NoRelief => T("This skin can't give off light: it has no normal map of its own, which is where the light goes.",
                                "Esta piel no puede emitir luz: no tiene un normal map propio, que es donde va la luz."),
        _ => T("This skin can't give off light: its material could not be read.", "Esta piel no puede emitir luz: no se pudo leer su material."),
    };

    /// <summary>The skins the layer may be painted on; a layer placed in 3D can be on any.</summary>
    private IEnumerable<SkinGroup> GlowSkins(Layer l) =>
        l.Mode == PlacementMode.Uv ? Ws.Group(l.GroupKey) is { } g ? new[] { g } : Array.Empty<SkinGroup>() : Ws.Scan?.Groups ?? Enumerable.Empty<SkinGroup>();

    /// <summary>Why no skin of the layer can have light, or null when one can.</summary>
    private string? NoGlow(Layer l)
    {
        var blocks = GlowSkins(l).Select(SkinGlow.Block).ToList();
        return blocks.Count == 0 || blocks.Contains(GlowBlock.None) ? null : GlowBlockText(blocks.Contains(GlowBlock.Fur) ? GlowBlock.Fur : blocks[0]);
    }

    private List<Layer> SameLight(Layer l)
    {
        if (Ws.Scan is not { } scan)
            return new List<Layer> { l };
        // The layer of a new effect is not in the list yet.
        var all = Layers.Contains(l) ? Layers.ToList() : Layers.Append(l).ToList();
        var ids = TextureJob.SameLight(scan.Skins, all, l);
        return all.Where(x => ids.Contains(x.Id)).ToList();
    }

    /// <summary>Turns the light on, in the colour its skin already has, if any.</summary>
    private void StartGlow(Layer l)
    {
        l.Glow = 1f;
        if (SameLight(l).LastOrDefault(x => x.Id != l.Id) is { } other)
            (l.GlowColour, l.GlowPower) = (other.GlowColour, other.GlowPower);
        else if (GlowSkins(l).Select(SkinGlow.Own).FirstOrDefault(o => o != null) is { } own)
            (l.GlowColour, l.GlowPower) = (own.Colour, own.Power);
    }

    private void DrawGlow(Layer l)
    {
        var blocked = NoGlow(l);
        var on = l.Glow > 0;
        using (ImRaii.Disabled(blocked != null && !on))
            if (ImGui.Checkbox(T("Gives off light", "Emite luz"), ref on))
                Edit(() =>
                {
                    if (on)
                        StartGlow(l);
                    else
                        l.Glow = 0f;
                });
        Tooltip(blocked ?? T("The skin really gives off light where this layer is, also in the dark: glowing tattoos, runes, freckles, veins. It follows the layer: moving, erasing, mirroring or hiding it does the same to the light.",
                             "La piel emite luz de verdad donde está esta capa, también a oscuras: tatuajes, runas, pecas o venas que brillan. Sigue a la capa: moverla, borrarla, reflejarla u ocultarla hace lo mismo con la luz."));
        if (!on || l.Glow <= 0)
            return;

        using var indent = ImRaii.PushIndent(S(16));
        if (blocked != null)
            Ui.Status(blocked, StatusKind.Warning, true);
        var from = (int)l.GlowFrom;
        if (Ui.Segmented("glowFrom", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, T("All of it", "Toda"), T("All that the layer paints gives off light, whatever its colour. For tattoos and for what you paint.",
                                                 "Todo lo que pinta la capa emite luz, sea del color que sea. Para tatuajes y para lo que pintas.")),
                (null, T("Light parts", "Partes claras"), T("Light by how light the picture is: white gives off all of it, black none. For pictures with outlines and shadows.",
                                                          "Luz según lo clara que es la imagen: el blanco la emite entera y el negro nada. Para imágenes con contornos y sombras.")),
            }, ref from, fill: true))
            Edit(() => l.GlowFrom = (GlowSource)from);
        SliderEdit(T("Amount of light", "Cantidad de luz"), l.Glow, 0.02f, 1f, "%.2f", v => l.Glow = Math.Clamp(v, 0.02f, 1f));
        Tooltip(T("How much light this layer gives off, next to the others on the same skin. The layer's opacity counts too.",
                  "Cuánta luz emite esta capa frente a las demás de la misma piel. La opacidad de la capa también cuenta."));
        var only = l.GlowOnly;
        if (ImGui.Checkbox(T("Only the light, without its colour", "Solo la luz, sin su color"), ref only))
            Edit(() => l.GlowOnly = only);
        Tooltip(T("Doesn't paint the picture on the skin: only the light is seen, which stands out in the dark.",
                  "No pinta la imagen en la piel: solo se ve la luz, que destaca a oscuras."));

        var colour = l.GlowColour;
        if (ImGui.ColorEdit3(Field(T("Light colour", "Color de la luz")), ref colour))
            foreach (var x in SameLight(l))
                x.GlowColour = colour;
        TrackEdit();
        Tooltip(OneLight);
        SliderEdit(T("Brightness", "Luminosidad"), l.GlowPower, Layer.GlowPowerMin, Layer.GlowPowerMax, "%.2f", v =>
        {
            foreach (var x in SameLight(l))
                x.GlowPower = Math.Clamp(v, Layer.GlowPowerMin, Layer.GlowPowerMax);
        }, ImGuiSliderFlags.Logarithmic);
        Tooltip(T("How bright the light is: 1 is the plain colour, and the higher it goes the more intense it gets.",
                  "Lo intensa que es la luz: 1 es el color tal cual y, cuanto más alto, más intensa.") + "\n\n" + OneLight);
        Ui.Hint(T("See it in the 3D view and on your character. How bright it looks in game also depends on the time of day and the graphics settings.",
                  "Se ve en la vista 3D y en tu personaje. Lo que se nota en el juego depende también de la hora y de los ajustes gráficos."));
        if (LosesLipstick(l))
            Ui.Status(T("Your face loses the lipstick from the character editor while it gives off light: the game keeps both in the same place. Paint the lips here instead.",
                        "Tu cara pierde el pintalabios del editor de personaje mientras emite luz: el juego guarda las dos cosas en el mismo sitio. Pinta aquí los labios en su lugar."), StatusKind.Warning, true);
    }

    private static string OneLight =>
        T("The game gives each skin a single light: this changes it for every layer that lights up the same skin.",
          "El juego da a cada piel una sola luz: esto la cambia en todas las capas que iluminan la misma piel.");

    private bool LosesLipstick(Layer l) =>
        Ws.Scan is { Colors.LipOpacity: > 0 } scan && scan.Groups.FirstOrDefault(g => g.Key == scan.MainFaceKey) is { } face && SkinGlow.Own(face) == null
        && (l.Mode != PlacementMode.Uv || l.GroupKey == face.Key) && Ws.Painter.Light(face) != null;

    private void AddGlow(SkinGroup group) => AddEffect(group, LayerKind.Color, T("Glow", "Resplandor"), l =>
    {
        l.Blend = BlendMode.Screen;
        l.PaintValue = GlowColour;
        Cfg.BrushTip = BrushTip.Airbrush;
        if (SkinGlow.Block(group) == GlowBlock.None)
            StartGlow(l);
        StartWithSaved(LookUse.Glow, new[] { l });
    });
}
