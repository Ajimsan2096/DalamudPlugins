using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>The "Adjust" section of the selected layer: colour, fades, a colour made transparent and aged ink.</summary>
internal sealed partial class MainWindow
{
    private void DrawAdjust(Layer l)
    {
        var start = ImGui.GetCursorScreenPos();
        var changed = l.Hue != 0 || l.Saturation != 0 || l.Brightness != 0 || l.Contrast != 0 || l.EdgeFade != 0 || l.FadeAmount != 0 || l.RemoveColor || l.Age != 0;
        ImGui.Dummy(Ui.S(0, 4));
        var open = ImGui.CollapsingHeader(T("Adjust: colour, fades, background", "Ajustes: color, desvanecidos, fondo") + (changed ? " •" : string.Empty) + "###adjust");
        Tooltip(T("Colour, fades, a background colour made transparent and aged ink. The picture file is never changed.",
                  "Color, desvanecidos, un color de fondo hecho transparente y tinta envejecida. El archivo de la imagen nunca se cambia."));
        if (open)
        {
            using var indent = ImRaii.PushIndent(S(6));
            if (l.Kind == LayerKind.Color)
            {
                SliderEdit(T("Hue", "Tono"), l.Hue, -180f, 180f, "%.0f°", v => l.Hue = v);
                SliderEdit(T("Saturation", "Saturación"), l.Saturation, -1f, 1f, "%.2f", v => l.Saturation = v);
                SliderEdit(T("Brightness", "Brillo"), l.Brightness, -1f, 1f, "%.2f", v => l.Brightness = v);
                SliderEdit(T("Contrast", "Contraste"), l.Contrast, -1f, 1f, "%.2f", v => l.Contrast = v);
            }

            SliderEdit(T("Soft edges", "Bordes suaves"), l.EdgeFade, 0f, 0.5f, "%.2f", v => l.EdgeFade = v);
            Tooltip(T("Fades the picture out towards its edges, so it has no hard border.", "Desvanece la imagen hacia sus bordes, para que no tenga un borde duro."));
            SliderEdit(T("Fade", "Desvanecer"), l.FadeAmount, 0f, 1f, "%.2f", v => l.FadeAmount = v);
            Tooltip(T("Fades the picture out across it, for a tattoo that dissolves into the skin.", "Desvanece la imagen de un lado a otro, para un tatuaje que se disuelve en la piel."));
            if (l.FadeAmount > 0)
            {
                ImGui.SetNextItemWidth(FieldWidth);
                var angle = l.FadeAngle;
                if (ImGui.SliderFloat(T("Fade towards", "Desvanecer hacia"), ref angle, -180f, 180f, "%.0f°"))
                    l.FadeAngle = angle;
                TrackEdit();
                Tooltip(T("0°: towards the bottom of the picture; 90°: towards its left; 180°: the top; −90°: the right.",
                          "0°: hacia abajo de la imagen; 90°: hacia su izquierda; 180°: arriba; −90°: la derecha."));
            }

            var remove = l.RemoveColor;
            if (ImGui.Checkbox(T("Remove a background colour", "Quitar un color de fondo"), ref remove))
                Edit(() => l.RemoveColor = remove);
            Tooltip(T("Makes one colour of the picture transparent: the white (or black) background of a tattoo.",
                      "Hace transparente un color de la imagen: el fondo blanco (o negro) de un tatuaje."));
            if (l.RemoveColor)
            {
                var key = l.KeyColor;
                if (ImGui.ColorEdit3(T("Colour to remove", "Color a quitar"), ref key, ImGuiColorEditFlags.NoInputs))
                    l.KeyColor = key;
                TrackEdit();
                ImGui.SameLine();
                if (ImGui.SmallButton(T("White", "Blanco")))
                    Edit(() => l.KeyColor = Vector3.One);
                ImGui.SameLine();
                if (ImGui.SmallButton(T("Black", "Negro")))
                    Edit(() => l.KeyColor = Vector3.Zero);
                if (l.Kind == LayerKind.Normal)
                {
                    ImGui.SameLine();
                    if (ImGui.SmallButton(T("Flat", "Plano")))
                        Edit(() =>
                        {
                            l.KeyColor = NormalMath.FlatColor;
                            l.KeyTolerance = NormalMath.FlatTolerance;
                        });
                    Tooltip(T("The flat blue of a normal map: only the relief stays.", "El azul plano de un normal map: solo queda el relieve."));
                }
                SliderEdit(T("Tolerance", "Tolerancia"), l.KeyTolerance, 0f, 0.6f, "%.2f", v => l.KeyTolerance = v);
                Tooltip(T("How close to that colour a pixel must be to go. Raise it if a halo is left around the tattoo.",
                          "Lo parecido que tiene que ser un píxel a ese color para quitarse. Súbela si queda un halo alrededor del tatuaje."));
            }

            SliderEdit(T("Aged ink", "Tinta envejecida"), l.Age, 0f, 1f, "%.2f", v => l.Age = v);
            Tooltip(T("Softer, greyer and a little blurred, like a tattoo of many years.", "Más suave, gris y algo borrosa, como un tatuaje de muchos años."));

            if (changed && Ui.Button(FontAwesomeIcon.Undo, T("Reset adjustments", "Restablecer ajustes")))
                Edit(() =>
                {
                    l.Hue = l.Saturation = l.Brightness = l.Contrast = l.EdgeFade = l.FadeAmount = l.FadeAngle = l.Age = 0;
                    l.RemoveColor = false;
                });
        }
        Spot("left.adjust", start);
    }
}
