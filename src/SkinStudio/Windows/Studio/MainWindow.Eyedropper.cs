using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility.Raii;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private const int LoupeCells = 11;
    private const string DropperWindow = "###SkinStudioEyedropper";

    /// <summary>A colour being picked: who gets it and, when it is the colour of a layer's own picture, which layer.</summary>
    private sealed record Picking(Action<Vector3> Take, Layer? From);

    /// <summary>A view of the body or of its texture: its colours are read from the texture, without the light, the lines or the handles drawn over it.</summary>
    private readonly record struct PickView(Vector2 Origin, Vector2 Size, uint Window, (uint Id, Vector2 Pos, Vector2 Size) Viewport, Func<Vector2, Layer?, Vector3?> Colour);

    /// <summary>A few pixels of the screen, as they were drawn in some frame.</summary>
    private sealed record Peek(uint Viewport, int Left, int Top, int Frame, RgbaImage Image);

    private Picking? picking;
    private PickView? pickView;
    private Peek? peek;
    private Task<Peek>? peekTask;
    // Where and when it was clicked, until the pixels of then arrive.
    private (Vector2 Mouse, int Frame, long Since)? pickClick;

    private void StartPicking(Action<Vector3> take, Layer? from = null)
    {
        picking = new Picking(take, from);
        peek = null;
        pickClick = null;
    }

    private void StopPicking()
    {
        picking = null;
        peek = null;
        pickClick = null;
    }

    /// <summary>The eyedropper of the keyboard: for the colour of what is painted in the selected layer, or its tint.</summary>
    private void PickForSelected()
    {
        if (Ed.Selected is not { } sel)
            return;
        if (PaintedWith(sel).FirstOrDefault(x => x is { Kind: LayerKind.Color, Painted: true, Restores: false }) is not { } l)
        {
            if (sel is { Kind: LayerKind.Color, Text: null, Restores: false })
                StartPicking(c => Edit(() => sel.Tint = new Vector4(c, sel.Tint.W)));
            return;
        }
        StartPicking(c =>
        {
            void Paint()
            {
                SetPaintValue(l, new Vector4(c, PaintColor(l).W));
                if (l.TintMode == TintMode.Replace)
                    l.Tint = new Vector4(c, l.Tint.W);
            }
            if (l.PaintValue != null || l.TintMode == TintMode.Replace)
                Edit(Paint);
            else
                Paint();
            plugin.SaveConfig();
        });
    }

    private void DropperButton(Action start)
    {
        if (Ui.GhostButton("dropper", FontAwesomeIcon.EyeDropper,
                           T("Eyedropper: takes the exact colour of what you click, in the texture, on the body, in the game or in any window of it.",
                             "Cuentagotas: toma el color exacto de donde hagas clic, en la textura, en el cuerpo, en el juego o en cualquiera de sus ventanas.")))
            start();
    }

    /// <summary>The view being drawn lets its colours be picked.</summary>
    private void CanPickHere(Vector2 origin, Vector2 size, Func<Vector2, Layer?, Vector3?> colour)
    {
        var place = ImGui.GetWindowViewport();
        pickView = new PickView(origin, size, RootOf(ImGuiP.GetCurrentWindow()), (place.ID, place.Pos, place.Size), colour);
    }

    private static uint RootOf(ImGuiWindowPtr w) => w.RootWindow.IsNull ? w.ID : w.RootWindow.ID;

    private Vector3? CanvasColour(SkinGroup group, SkinTexture tex, Vector2 mouse, Layer? from)
    {
        var uv = ToUv(mouse);
        if (from is { Mode: PlacementMode.Uv, Image: { } own } && from.GroupKey == group.Key && from.Size != Vector2.Zero &&
            new Projection(from).Map(uv, default, default, out var st, out _) && Eyedropper.At(own, st) is { } inked)
            return inked;
        return Ws.Painter.Display(tex) is { } img ? Eyedropper.At(img, uv) : null;
    }

    private Vector3? BodyColour(Vector2 mouse, Vector2 origin, Vector2 avail, Layer? from)
    {
        if (frame == null || Ws.Scan is not { } scan || !FramePixel(mouse, origin, avail, out var x, out var y))
            return null;
        var o = y * frame.Width + x;
        if (from is { Mode: PlacementMode.Projected, Image: { } own } && from.WorldSize != Vector2.Zero &&
            BodyProjection(from).Map(default, frame.PositionAt(o), frame.NormalAt(o), out var st, out _) && Eyedropper.At(own, st) is { } inked)
            return inked;
        var skin = frame.SkinAt(o);
        return skin >= 0 && skin < scan.Groups.Count && scan.Groups[skin].Diffuse is { } tex && Ws.Painter.Display(tex) is { } img ? Eyedropper.At(img, frame.UvAt(o)) : null;
    }

    /// <summary>Over everything while a colour is picked, so that the click reaches nothing else.</summary>
    private void DrawEyedropper()
    {
        var seen = pickView;
        pickView = null;
        if (picking is not { } now)
            return;
        var main = ImGui.GetMainViewport();
        var at = ImGui.GetIO().MousePos;
        // A window taken out of the game has its own place on the screen.
        var (id, pos, size) = seen is { } v && Inside(at, v.Viewport.Pos, v.Viewport.Size) ? v.Viewport : (main.ID, main.Pos, main.Size);

        ImGui.SetNextWindowViewport(id);
        ImGui.SetNextWindowPos(pos);
        ImGui.SetNextWindowSize(size);
        ImGui.SetNextWindowFocus();
        using var style = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero).Push(ImGuiStyleVar.WindowBorderSize, 0f).Push(ImGuiStyleVar.WindowMinSize, Vector2.One);
        if (ImGui.Begin(DropperWindow, ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoNav))
        {
            Ui.TakeKeyboard();
            var clicked = ImGui.InvisibleButton("##pick", size);
            var cancel = ImGui.IsMouseClicked(ImGuiMouseButton.Right) || ImGui.IsKeyPressed(ImGuiKey.Escape, false);
            if (cancel)
                StopPicking();
            else if (Inside(at, pos, size) || pickClick != null)
                PickUnder(now, seen, id, pos, size, at, clicked);
        }
        ImGui.End();
    }

    private void PickUnder(Picking now, PickView? seen, uint viewport, Vector2 pos, Vector2 size, Vector2 mouse, bool clicked)
    {
        if (pickClick is { } before)
            mouse = before.Mouse;
        mouse = new Vector2(MathF.Floor(mouse.X), MathF.Floor(mouse.Y));
        ReadPixels(viewport, mouse - pos, size);

        var view = seen is { } v && Inside(mouse, v.Origin, v.Size) && TopWindowAt(mouse) == v.Window ? seen : null;
        Vector3? Colour(int dx, int dy)
        {
            var p = mouse + new Vector2(dx, dy);
            if (view is { } shown && Inside(p, shown.Origin, shown.Size) && shown.Colour(p + new Vector2(0.5f), now.From) is { } exact)
                return exact;
            return peek is { } screen && screen.Viewport == viewport
                ? Eyedropper.Pixel(screen.Image, (int)(p.X - pos.X) - screen.Left, (int)(p.Y - pos.Y) - screen.Top) : null;
        }

        var ofView = view is { } w ? w.Colour(mouse + new Vector2(0.5f), now.From) : null;
        if (clicked && pickClick == null)
        {
            if (ofView is { } exact)
            {
                Take(exact);
                return;
            }
            pickClick = (mouse, ImGui.GetFrameCount(), Environment.TickCount64);
        }
        else if (pickClick is { } click)
        {
            // Only pixels read after the click: the loupe was still moving in the ones before.
            if (peek is { } read && read.Frame > click.Frame && Colour(0, 0) is { } c)
            {
                Take(c);
                return;
            }
            if (Environment.TickCount64 - click.Since > 2000)
            {
                StopPicking();
                Plugin.Notify(T("The colour could not be read there.", "No se pudo leer el color ahí."), true);
                return;
            }
        }
        DrawLoupe(mouse, pos, size, Colour);

        void Take(Vector3 colour)
        {
            StopPicking();
            now.Take(colour);
        }
    }

    /// <summary>The pixels round the mouse, large, and the colour in the middle with its code. Away from the mouse, or it would be read too.</summary>
    private static void DrawLoupe(Vector2 mouse, Vector2 pos, Vector2 size, Func<int, int, Vector3?> colour)
    {
        var dl = ImGui.GetWindowDrawList();
        var cell = MathF.Max(6, MathF.Round(S(10)));
        var side = cell * LoupeCells;
        var middle = colour(0, 0);
        var code = middle is { } m ? ColourMath.ToHex(new Vector4(m, 1), false) : "…";
        var help = T("Click: take it · Esc: cancel", "Clic: tomarlo · Esc: cancelar");
        var line = ImGui.GetTextLineHeight();
        var pad = S(6);
        var box = new Vector2(MathF.Max(side, ImGui.CalcTextSize(help).X) + pad * 2, side + line * 2 + pad * 4);
        var away = S(24) + LoupeCells;
        var at = mouse + new Vector2(away);
        if (at.X + box.X > pos.X + size.X)
            at.X = mouse.X - away - box.X;
        if (at.Y + box.Y > pos.Y + size.Y)
            at.Y = mouse.Y - away - box.Y;
        at = new Vector2(MathF.Round(at.X), MathF.Round(at.Y));

        dl.AddRectFilled(at, at + box, 0xF0181818, S(7));
        dl.AddRect(at, at + box, 0x60FFFFFF, S(7));
        var grid = new Vector2(MathF.Round(at.X + (box.X - side) / 2), at.Y + pad);
        for (var y = 0; y < LoupeCells; y++)
            for (var x = 0; x < LoupeCells; x++)
            {
                var from = grid + new Vector2(x, y) * cell;
                var shown = colour(x - LoupeCells / 2, y - LoupeCells / 2);
                dl.AddRectFilled(from, from + new Vector2(cell), shown is { } c ? ImGui.ColorConvertFloat4ToU32(new Vector4(c, 1)) : 0xFF303030);
            }
        var centre = grid + new Vector2(LoupeCells / 2) * cell;
        dl.AddRect(centre - Vector2.One, centre + new Vector2(cell + 1), 0xFF000000, 0, ImDrawFlags.None, S(3));
        dl.AddRect(centre - Vector2.One, centre + new Vector2(cell + 1), 0xFFFFFFFF, 0, ImDrawFlags.None, S(1.5f));

        var row = new Vector2(at.X + pad, grid.Y + side + pad);
        if (middle is { } chosen)
        {
            dl.AddRectFilled(row, row + new Vector2(line * 2, line), ImGui.ColorConvertFloat4ToU32(new Vector4(chosen, 1)), S(3));
            dl.AddRect(row, row + new Vector2(line * 2, line), 0x80FFFFFF, S(3));
        }
        dl.AddText(row + new Vector2(line * 2 + pad, 0), 0xFFFFFFFF, code);
        dl.AddText(row + new Vector2(0, line + pad), 0xFFB0B0B0, help);
    }

    private void ReadPixels(uint viewport, Vector2 at, Vector2 size)
    {
        if (peekTask is { IsCompleted: true } done)
        {
            peekTask = null;
            if (done.IsCompletedSuccessfully)
                peek = done.Result;
            else if (done.Exception != null)
                DiagLog.Warning(done.Exception, "Body Studio: could not read the colours of the screen");
        }
        if (peekTask != null)
            return;
        int w = (int)size.X, h = (int)size.Y;
        var (left, top) = Eyedropper.Square((int)at.X, (int)at.Y, LoupeCells, w, h);
        var args = new ImGuiViewportTextureArgs
        {
            ViewportId = viewport,
            Uv0 = new Vector2(left / (float)w, top / (float)h),
            Uv1 = new Vector2(Math.Min(1f, (left + LoupeCells) / (float)w), Math.Min(1f, (top + LoupeCells) / (float)h)),
        };
        var frameNow = ImGui.GetFrameCount();
        peekTask = Read();

        async Task<Peek> Read()
        {
            using var wrap = await Plugin.TextureProvider.CreateFromImGuiViewportAsync(args, "SkinStudio eyedropper").ConfigureAwait(false);
            return new Peek(viewport, left, top, frameNow, await ImageLoader.Read(wrap).ConfigureAwait(false));
        }
    }

    private static bool Inside(Vector2 p, Vector2 from, Vector2 size) => p.X >= from.X && p.Y >= from.Y && p.X < from.X + size.X && p.Y < from.Y + size.Y;

    /// <summary>The window that is seen at a place, under the eyedropper's own.</summary>
    private static uint TopWindowAt(Vector2 p)
    {
        var own = ImGuiP.GetCurrentWindow().ID;
        var windows = ImGui.GetCurrentContext().Windows;
        for (var i = windows.Size - 1; i >= 0; i--)
        {
            ImGuiWindowPtr w = windows[i];
            if (w.ID == own || !w.WasActive || w.Hidden || (w.Flags & ImGuiWindowFlags.NoInputs) == ImGuiWindowFlags.NoInputs || !Inside(p, w.Pos, w.Size))
                continue;
            return RootOf(w);
        }
        return 0;
    }
}
