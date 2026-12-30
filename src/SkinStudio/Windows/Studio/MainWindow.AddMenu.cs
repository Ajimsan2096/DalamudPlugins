using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>One menu with everything that can be added, sorted by how it is made: from a file, from the libraries, or painted by hand.</summary>
internal sealed partial class MainWindow
{
    private const string AddMenu = "##addLayer";

    private void DrawAddButton(SkinGroup? group, float width = 0, bool primary = true)
    {
        using (ImRaii.Disabled(group == null))
            if (Ui.MenuButton("addLayer", FontAwesomeIcon.Plus, T("Add", "Añadir"),
                              group == null ? T("Read your body first.", "Primero lee tu cuerpo.")
                                            : T("Add a layer: a tattoo, relief, shine, make-up, or a blank one to paint on.",
                                                "Añade una capa: un tatuaje, relieve, brillo, maquillaje o una en blanco para pintar."),
                              primary, width))
                ImGui.OpenPopup(AddMenu);
        if (!inFaceEditor)
            Tut.Anchor("left.add");
        DrawAddMenu(group);
    }

    private void DrawAddMenu(SkinGroup? group)
    {
        using var menu = Ui.Menu(AddMenu);
        if (!menu || group == null)
            return;
        var noTexture = T("This skin has no texture of that kind to paint on.", "Esta piel no tiene una textura de ese tipo donde pintar.");
        var column = S(250);
        using (ImRaii.Group())
        {
            Ui.MenuTitle(T("Text, or from a file", "Texto, o desde un archivo"));
            if (Ui.MenuRow(FontAwesomeIcon.Image, T("Picture or tattoo…", "Imagen o tatuaje…"),
                           T("Add a picture (tattoo, freckles, make-up…). PNG with transparency works best. Several files at once make several layers.",
                             "Añade una imagen (tatuaje, pecas, maquillaje…). Mejor un PNG con transparencia. Varios archivos a la vez crean varias capas."),
                           Ui.Ink, width: column))
                AddLayer(LayerKind.Color);
            if (Ui.MenuRow(FontAwesomeIcon.Font, T("Text", "Texto"),
                           T("Write on the skin in any language, with thousands of fonts, colours and effects. The text can be changed at any time.",
                             "Escribe en la piel en cualquier idioma, con miles de fuentes, colores y efectos. El texto se puede cambiar en cualquier momento."),
                           Ui.Ink, "T", problem: group.TextureFor(LayerKind.Color) == null ? noTexture : null, width: column))
                AddText(group);
            if (Ui.MenuRow(FontAwesomeIcon.Mountain, T("Relief (normal map)…", "Relieve (normal map)…"),
                           T("Add a normal map (scars, muscles, stitches…): it is blended with the skin's own relief. A black-and-white height map works too.",
                             "Añade un normal map (cicatrices, músculos, costuras…): se mezcla con el relieve propio de la piel. También sirve un mapa de alturas en blanco y negro."),
                           Ui.Relief, width: column))
                AddLayer(LayerKind.Normal);
            if (Ui.MenuRow(FontAwesomeIcon.Sun, T("Shine (black and white)…", "Brillo (blanco y negro)…"),
                           T("Paint the skin's mask texture with a black-and-white picture: usually how shiny or wet the skin looks there (oil, sweat, scars, lips).",
                             "Pinta la textura de máscara de la piel con una imagen en blanco y negro: normalmente cuánto brilla o qué mojada se ve la piel ahí (aceite, sudor, cicatrices, labios)."),
                           Ui.Shine, problem: group.Mask == null ? NoMask : null, width: column))
                AddLayer(LayerKind.Mask);

            ImGui.Dummy(Ui.S(0, 6));
            Ui.MenuTitle(T("From the libraries", "De las bibliotecas"));
            if (Ui.MenuRow(FontAwesomeIcon.Cross, T("Sigils…", "Sigilos…"),
                           TF("{0} ready-made cybersigilism designs (sharp, thorny linework), as a tattoo or as a raised scar.",
                              "{0} diseños de cybersigilism ya hechos (líneas afiladas y espinosas), como tatuaje o como cicatriz levantada.", Sigils.Count), Ui.Ink, width: column))
                Open(Panel.Sigils);
            if (Ui.MenuRow(FontAwesomeIcon.Tint, T("Wet skin…", "Piel mojada…"),
                           T("Ready-made wet or oily skin: tiny drops all over from the skin's material, and shine and drips of water, on any body (female bodies too).",
                             "Piel mojada o aceitosa ya hecha: gotitas por todo el cuerpo desde el material de la piel, y brillo y regueros de agua, en cualquier cuerpo (también femeninos)."),
                           Ui.Shine, problem: group.Mask == null && group.Materials.Count == 0 ? NoMask : null, width: column))
                OpenWetSkin(group);
            if (Ui.MenuRow(FontAwesomeIcon.Magic, T("Make-up…", "Maquillaje…"),
                           T("Takes the make-up out of a mod (.pmp, .ttmp2, zip, RAR, 7z), of loose face textures or of the face you are wearing, and adds it as layers: soften it, recolour it, erase parts…",
                             "Saca el maquillaje de un mod (.pmp, .ttmp2, zip, RAR, 7z), de texturas de cara sueltas o de la cara que llevas, y lo añade como capas: suavízalo, cambia su color, borra partes…"),
                           Ui.Ink, problem: MakeupImport.FaceOf(Ws.Scan) == null ? T("Your face was not read.", "No se ha leído tu cara.") : null, width: column))
            {
                if (inFaceEditor)
                    makeupEditing = false;
                else
                    OpenMakeup();
            }
        }
        ImGui.SameLine(0, S(18));
        using (ImRaii.Group())
        {
            Ui.MenuTitle(T("Paint by hand", "Pintar a mano"));
            foreach (var (kind, icon, label, tip) in new[]
                     {
                         (LayerKind.Color, FontAwesomeIcon.PaintBrush, T("Colour", "Color"),
                          T("Paint colour on the skin: make-up, freckles, blush, bruises, dirt, your own tattoo.",
                            "Pinta color en la piel: maquillaje, pecas, rubor, moratones, suciedad, tu propio tatuaje.")),
                         (LayerKind.Normal, FontAwesomeIcon.Mountain, T("Relief", "Relieve"),
                          T("Paint bumps and dents on the skin's relief: scars, veins, muscles, wrinkles.",
                            "Pinta bultos y hendiduras en el relieve de la piel: cicatrices, venas, músculos, arrugas.")),
                         (LayerKind.Mask, FontAwesomeIcon.Sun, T("Shine", "Brillo"),
                          T("Paint how shiny the skin is: sweat, oil, wet lips, matte patches.",
                            "Pinta cuánto brilla la piel: sudor, aceite, labios mojados, zonas mate.")),
                     })
                if (Ui.MenuRow(icon, label, tip, KindColor(kind), problem: group.TextureFor(kind) == null ? noTexture : null, width: column))
                    AddPaintLayer(group, kind);

            ImGui.Dummy(Ui.S(0, 6));
            Ui.MenuTitle(T("Paint a ready-made effect", "Pintar un efecto preparado"));
            if (Ui.MenuRow(FontAwesomeIcon.BandAid, T("Scar", "Cicatriz"),
                           T("Three layers painted together by one brush: a raised ridge on the relief, a paler or pinker colour and a slight sheen. Paint the line once and all three follow it.",
                             "Tres capas que pinta a la vez un solo pincel: un relieve levantado, un color más claro o rosado y un ligero brillo. Pintas la línea una vez y las tres la siguen."),
                           Ui.Ink, problem: group.TextureFor(LayerKind.Normal) == null && group.Diffuse is not { Overlay: true } ? noTexture : null, width: column))
                AddScar(group);
            if (Ui.MenuRow(FontAwesomeIcon.Font, T("Scar text", "Texto de cicatriz"),
                           T("Letters as a scar: a name, a date or a word with the scar's colour and raised on the skin's relief. Write it, pick a font and place it like any text.",
                             "Letras como cicatriz: un nombre, una fecha o una palabra con el color de la cicatriz y levantadas en el relieve de la piel. Escríbelo, elige la fuente y colócalo como cualquier texto."),
                           Ui.Ink, problem: group.TextureFor(LayerKind.Color) == null ? noTexture : null, width: column))
                AddScarText(group, ScarBrushes[0].Colour, ScarBrushes[0].Raises);
            if (Ui.MenuRow(FontAwesomeIcon.Lightbulb, T("Glow", "Resplandor"), GlowBlockText(SkinGlow.Block(group)) is { } dark
                               ? dark + "\n" + T("A soft light colour is painted instead, with the airbrush.", "En su lugar se pinta un color claro y suave, con el aerógrafo.")
                               : T("Light that comes out of the skin where you paint, with the airbrush: it also shows in the dark. Its colour and brightness are in the layer.",
                                   "Luz que sale de la piel donde pintas, con el aerógrafo: también se ve a oscuras. Su color y su luminosidad están en la capa."),
                           Ui.Ink, problem: group.TextureFor(LayerKind.Color) == null ? noTexture : null, width: column))
                AddGlow(group);
            if (Ui.MenuRow(FontAwesomeIcon.Eraser, T("Erase from my skin…", "Borrar de mi piel…"),
                           T("Erases a tattoo, or parts of it, that is already in your skin's texture. It looks in the mods you have on for the same skin without it, and the brush brings that skin out where you paint.",
                             "Borra un tatuaje, o partes de él, que ya viene en la textura de tu piel. Busca en los mods que tienes activados la misma piel sin él, y el pincel saca esa piel donde pintas."),
                           Ui.Ink, problem: CleanSkinProblem(group), width: column))
            {
                cleanReplaces.Clear();
                Open(Panel.CleanSkin);
            }
            var noMask = group.TextureFor(LayerKind.Mask) == null ? noTexture : null;
            foreach (var (made, icon, label, name, tip, gloss, darken) in new[]
                     {
                         (LookUse.Wet, FontAwesomeIcon.Tint, T("Wet", "Mojado"), T("Shine · wet", "Brillo · mojado"),
                          T("Wet skin, as the mod Drenched paints it: very shiny and a little darker.", "Piel mojada, como la pinta el mod Drenched: muy brillante y algo más oscura."), WetSkin.DrenchedGloss, 1f),
                         (LookUse.Glossy, FontAwesomeIcon.Star, T("Glossy", "Lustroso"), T("Shine · glossy", "Brillo · lustroso"),
                          T("Strong shine without darkening: oiled or glossy skin, highlights on cheekbones, lips and shoulders.",
                            "Brillo fuerte sin oscurecer: piel aceitada o lustrosa, luces en pómulos, labios y hombros."), WetSkin.DrenchedGloss, 0f),
                         (LookUse.Satin, FontAwesomeIcon.StarHalfAlt, T("Satin", "Satinado"), T("Shine · satin", "Brillo · satinado"),
                          T("A soft sheen: sweat, a dewy look, healthy skin.", "Un brillo suave: sudor, aspecto jugoso, piel sana."), 0.5f, 0f),
                     })
                if (Ui.MenuRow(icon, label, tip, Ui.Shine, problem: noMask, width: column))
                    AddShine(group, made, name, gloss, darken);
            if (Ui.MenuRow(FontAwesomeIcon.Ban, T("Matte", "Mate"), T("Takes the shine away where you paint: powdered or dry skin, a matte T-zone.", "Quita el brillo donde pintas: piel empolvada o seca, zona T mate."),
                           Ui.Shine, problem: noMask, width: column))
                AddMatte(group);
        }
    }

    private static string NoMask => T("This skin's material has no mask texture to paint on.", "El material de esta piel no tiene textura de máscara donde pintar.");
}
