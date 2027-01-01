using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private const string ColourPopup = "colourPicker";

    // The change being made with the mouse or the keyboard: from its first new colour until it is let go.
    private Action? colourDone;
    // Hue and saturation of the open picker: a grey or a black doesn't say them.
    private Vector3 pickedHsv, pickedRgb;
    private Vector4 pickedBefore;
    private bool pickByHsv;
    private string hexTyped = string.Empty;

    /// <summary>A colour of a layer: every change of it can be undone.</summary>
    private void LayerColour(string label, Vector4 value, bool alpha, Action<Vector4> set, float reserve = 0, Layer? from = null) =>
        ColourField(label, value, alpha, set, Ed.Begin, Ed.Live, Ed.End, reserve, from);

    private void LayerColour(string label, Vector3 value, Action<Vector3> set, Layer? from = null) =>
        LayerColour(label, new Vector4(value, 1), false, v => set(Rgb(v)), from: from);

    /// <summary>A colour of the settings.</summary>
    private void SettingColour(string label, Vector4 value, bool alpha, Action<Vector4> set, float reserve = 0) =>
        ColourField(label, value, alpha, set, null, null, plugin.SaveConfig, reserve);

    private static Vector3 Rgb(Vector4 v) => new(v.X, v.Y, v.Z);

    /// <summary>The eyedropper, the colour and its hexadecimal code in a row; the colour opens the wheel and the sliders.</summary>
    private void ColourField(string label, Vector4 value, bool alpha, Action<Vector4> set, Action? begin, Action? live, Action done, float reserve, Layer? from = null)
    {
        void Change(Vector4 v)
        {
            v = Vector4.Clamp(alpha ? v : v with { W = value.W }, Vector4.Zero, Vector4.One);
            if (v == value)
                return;
            if (colourDone == null)
                begin?.Invoke();
            colourDone = done;
            value = v;
            set(v);
            live?.Invoke();
        }

        using var id = ImRaii.PushId(Field(label, reserve));
        var width = ImGui.CalcItemWidth() - Ui.IconButtonWidth(FontAwesomeIcon.EyeDropper) - S(4);
        void Pick() => StartPicking(c =>
        {
            SettleColour(true);
            begin?.Invoke();
            set(new Vector4(c, value.W));
            done();
        }, from);
        DropperButton(Pick);
        ImGui.SameLine(0, S(4));
        // What comes after goes with this group: a tip of the whole field, or a button beside it.
        using (ImRaii.Group())
        {
            var swatch = new Vector2(ImGui.GetFrameHeight() * 1.2f, ImGui.GetFrameHeight());
            if (ImGui.ColorButton("##swatch", value, Look(alpha), swatch))
            {
                pickedBefore = value;
                pickedRgb = Rgb(value);
                pickedHsv = ColourMath.ToHsv(pickedRgb);
                ImGui.OpenPopup(ColourPopup);
            }
            if (ImGui.IsItemHovered())
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.SameLine(0, S(5));
            HexBox(value, alpha, Math.Max(S(30), width - swatch.X - S(5)), Change);
        }

        using var look = Ui.MenuLook();
        using var popup = ImRaii.Popup(ColourPopup);
        if (!popup)
            return;
        Ui.CloseOnEscape();
        DrawPicker(() => value, alpha, Change, Pick);
    }

    private static ImGuiColorEditFlags Look(bool alpha) =>
        ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop | (alpha ? ImGuiColorEditFlags.AlphaPreviewHalf : ImGuiColorEditFlags.NoAlpha);

    private void HexBox(Vector4 value, bool alpha, float width, Action<Vector4> change)
    {
        var text = ColourMath.ToHex(value, alpha);
        ImGui.SetNextItemWidth(width);
        var typed = ImGui.InputText("##hex", ref text, 16, ImGuiInputTextFlags.CharsUppercase | ImGuiInputTextFlags.AutoSelectAll);
        if (ImGui.IsItemActivated())
            hexTyped = string.Empty;
        if (typed)
            hexTyped = text;
        // A short code may be half of a long one: it counts once the box is left.
        var left = ImGui.IsItemDeactivated() && hexTyped.Trim().TrimStart('#').Length == 3;
        if ((typed || left) && ColourMath.TryHex(hexTyped, value, left, out var colour) && ColourMath.ToHex(colour, alpha) != ColourMath.ToHex(value, alpha))
            change(colour);
    }

    private void DrawPicker(Func<Vector4> now, bool alpha, Action<Vector4> change, Action pick)
    {
        if (Rgb(now()) != pickedRgb)
        {
            pickedRgb = Rgb(now());
            pickedHsv = ColourMath.ToHsv(pickedRgb, pickedHsv);
        }
        void SetHsv(Vector3 hsv)
        {
            pickedHsv = hsv;
            pickedRgb = Vector3.Clamp(ColourMath.ToRgb(hsv), Vector3.Zero, Vector3.One);
            change(new Vector4(pickedRgb, now().W));
        }

        var width = S(260);
        var wheel = pickedHsv;
        ImGui.SetNextItemWidth(width);
        if (ImGui.ColorPicker3("##wheel", ref wheel, ImGuiColorEditFlags.PickerHueWheel | ImGuiColorEditFlags.InputHsv | ImGuiColorEditFlags.NoInputs |
                                                     ImGuiColorEditFlags.NoSidePreview | ImGuiColorEditFlags.NoLabel | ImGuiColorEditFlags.NoOptions | ImGuiColorEditFlags.NoAlpha))
            SetHsv(wheel);

        var half = new Vector2(S(36), ImGui.GetFrameHeight());
        if (ImGui.ColorButton("##before", pickedBefore, Look(alpha), half))
            change(pickedBefore);
        Tooltip(T("The colour it had. Click to go back to it.", "El color que tenía. Haz clic para volver a él."));
        ImGui.SameLine(0, 0);
        ImGui.ColorButton("##now", now(), Look(alpha), half);
        Tooltip(T("The colour chosen now.", "El color elegido ahora."));
        ImGui.SameLine(0, S(8));
        HexBox(now(), alpha, width - half.X * 2 - S(8 + 4) - Ui.IconButtonWidth(FontAwesomeIcon.EyeDropper), change);
        Tooltip(T("The hexadecimal code of the colour. Paste one here, with or without #.", "El código hexadecimal del color. Pega uno aquí, con o sin #."));
        ImGui.SameLine(0, S(4));
        DropperButton(() =>
        {
            ImGui.CloseCurrentPopup();
            pick();
        });

        // As wide as the wheel: in a popup, the room there is depends on what is drawn in it.
        using (ImRaii.Child("##modes", new Vector2(width, ImGui.GetFrameHeight()), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoBackground))
        {
            var mode = pickByHsv ? 1 : 0;
            if (Ui.Segmented("mode", new (FontAwesomeIcon?, string, string?)[]
                {
                    (null, "RGB", T("Red, green and blue.", "Rojo, verde y azul.")),
                    (null, "HSV", T("Hue, saturation and brightness.", "Tono, saturación y brillo.")),
                }, ref mode, fill: true))
                pickByHsv = mode == 1;
        }

        var opacity = T("Opacity", "Opacidad");
        var names = pickByHsv
            ? new[] { T("Hue", "Tono"), T("Saturation", "Saturación"), T("Brightness", "Brillo") }
            : new[] { T("Red", "Rojo"), T("Green", "Verde"), T("Blue", "Azul") };
        var column = names.Append(opacity).Max(n => ImGui.CalcTextSize(n).X) + S(8);

        bool Row(string name, ref float v, float max, string format, Func<float, Vector3>? track)
        {
            ImGui.AlignTextToFramePadding();
            var x = ImGui.GetCursorPosX();
            ImGui.TextUnformatted(name);
            LineAt(x + column);
            ImGui.SetNextItemWidth(width - column);
            return Ui.Slider("##" + name, ref v, 0, max, format, ImGuiSliderFlags.AlwaysClamp, track);
        }

        for (var i = 0; i < 3; i++)
        {
            var part = i;
            var from = pickByHsv ? pickedHsv : pickedRgb;
            var max = !pickByHsv ? 255f : i == 0 ? 360f : 100f;
            var v = from[i] * max;
            Vector3 With(float t)
            {
                var c = from;
                c[part] = t;
                return c;
            }
            // The hue is shown in full colour, also for a grey or a black.
            Func<float, Vector3> track = !pickByHsv ? With : part == 0 ? t => ColourMath.ToRgb(new Vector3(t, 1, 1)) : t => ColourMath.ToRgb(With(t));
            if (!Row(names[i], ref v, max, !pickByHsv ? "%.0f" : i == 0 ? "%.0f°" : "%.0f%%", track))
                continue;
            if (pickByHsv)
                SetHsv(With(v / max));
            else
                change(new Vector4(With(v / max), now().W));
        }
        if (!alpha)
            return;
        var solid = now().W * 100;
        if (Row(opacity, ref solid, 100, "%.0f%%", null))
            change(now() with { W = solid / 100 });
    }

    /// <summary>Saves a change of colour once it is let go, also when its control is no longer there.</summary>
    private void SettleColour(bool closing = false)
    {
        if (colourDone == null || !closing && ImGui.IsAnyItemActive())
            return;
        var done = colourDone;
        colourDone = null;
        done();
    }
}
