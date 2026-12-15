using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SkinStudio.Tutorial;

/// <summary>
/// The guided tour: a bubble beside the highlighted part of the window, step by step, and the offer to take it the
/// first time the window opens. The window says where its parts are with <see cref="Anchor"/> and
/// <see cref="AnchorRect"/>; <see cref="Draw"/> runs after it. In English and Spanish.
/// </summary>
internal sealed class TutorialService
{
    public const string WindowKey = "main.window";

    private static readonly Vector4 Accent = Windows.Ui.Accent;
    private static readonly Vector4 Green = Windows.Ui.Success;
    private static readonly Vector4 Blue = new(0.6f, 0.75f, 1f, 1f);

    private readonly Plugin plugin;
    private readonly Windows.MainWindow window;
    private readonly Dictionary<string, Spot> anchors = new();
    private IReadOnlyList<TourStep>? steps;
    private int step;
    private bool stepEntered;
    private bool focusBubble;
    private bool offering;
    private Vector2 bubbleSize = new(380, 160);

    private readonly record struct Spot(Vector2 Min, Vector2 Max, int Frame);

    public TutorialService(Plugin plugin, Windows.MainWindow window)
    {
        this.plugin = plugin;
        this.window = window;
    }

    public bool Running => steps != null;
    private static float S(float px) => px * ImGuiHelpers.GlobalScale;
    private static float BubbleWidth => S(400);
    private static float Gap => S(14);
    private Configuration Config => plugin.Configuration;

    // ---------------------------------------------------------------- anchors (called by the window while drawing)

    /// <summary>Remembers the rectangle of the last ImGui item under <paramref name="key"/>.</summary>
    public void Anchor(string key) => AnchorRect(key, ImGui.GetItemRectMin(), ImGui.GetItemRectMax());

    /// <summary>Remembers the current window's rectangle.</summary>
    public void AnchorWindow(string key)
    {
        var pos = ImGui.GetWindowPos();
        AnchorRect(key, pos, pos + ImGui.GetWindowSize());
    }

    /// <summary>Remembers a rectangle in screen coordinates (the part of it that is visible).</summary>
    public void AnchorRect(string key, Vector2 min, Vector2 max)
    {
        var dl = ImGui.GetWindowDrawList();
        min = Vector2.Max(min, dl.GetClipRectMin());
        max = Vector2.Min(max, dl.GetClipRectMax());
        if (max.X - min.X < 2 || max.Y - min.Y < 2)
            return;
        anchors[key] = new Spot(min, max, ImGui.GetFrameCount());
    }

    private Spot? Find(string? key) =>
        key != null && anchors.TryGetValue(key, out var a) && a.Frame >= ImGui.GetFrameCount() - 2 ? a : null;

    // ---------------------------------------------------------------- tour

    public void Start()
    {
        steps = TourContent.Build(plugin, window);
        step = 0;
        stepEntered = false;
        focusBubble = true;
        offering = false;
        Config.TourOffered = true;
        plugin.SaveConfig();
        window.IsOpen = true;
    }

    /// <summary>Ends the tour, skipped or finished.</summary>
    public void End()
    {
        steps = null;
        Config.TourOffered = true;
        plugin.SaveConfig();
    }

    /// <summary>Offers the tour the first time the window is open.</summary>
    private void MaybeOffer()
    {
        if (!offering && !Config.TourOffered && window.IsOpen)
        {
            offering = true;
            focusBubble = true;
        }
    }

    // ---------------------------------------------------------------- drawing

    /// <summary>Draws the tour bubble or the offer. Must run after the window.</summary>
    public void Draw()
    {
        if (steps != null)
        {
            DrawStep(steps);
            return;
        }
        MaybeOffer();
        if (offering)
        {
            if (!window.IsOpen)
                offering = false; // asked again next time
            else
                DrawOffer();
        }
    }

    private void DrawStep(IReadOnlyList<TourStep> all)
    {
        step = Math.Clamp(step, 0, all.Count - 1);
        var s = all[step];
        if (!stepEntered)
        {
            stepEntered = true;
            window.IsOpen = true;
            window.ShowForTour(s.View);
        }

        var exact = window.IsOpen ? Find(s.Anchor) : null;
        var target = exact ?? (window.IsOpen ? Find(WindowKey) : null);
        if (exact is { } t)
            DrawHighlight(t);

        if (!Begin("###SkinStudioTour", target))
            return;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.TextColored(Accent, FontAwesomeIcon.GraduationCap.ToIconString());
        ImGui.SameLine();
        ImGui.TextDisabled(Text.TF("Guided tour   {0} / {1}", "Visita guiada   {0} / {1}", step + 1, all.Count));
        using (ImRaii.PushColor(ImGuiCol.PlotHistogram, Accent))
            ImGui.ProgressBar((step + 1f) / all.Count, new Vector2(-1, S(4)), string.Empty);
        ImGui.Spacing();
        ImGui.TextColored(Accent, s.Title);
        ImGui.Spacing();
        ImGui.TextWrapped(s.Body);

        if (s.TryIt != null)
        {
            ImGui.Spacing();
            if (s.Done?.Invoke() == true)
                ImGui.TextColored(Green, Text.T("Done! Press Next.", "¡Hecho! Pulsa Siguiente."));
            else
                ImGui.TextColored(Blue, Text.T("Try it: ", "Pruébalo: ") + s.TryIt);
        }
        if (!window.IsOpen)
        {
            ImGui.Spacing();
            ImGui.TextDisabled(Text.T("The Skin Studio window was closed.", "Se cerró la ventana de Skin Studio."));
            ImGui.SameLine();
            if (ImGui.SmallButton(Text.T("Open it again", "Abrirla otra vez")))
                stepEntered = false;
        }
        else if (s.Anchor != null && exact == null && s.Missing != null)
        {
            ImGui.Spacing();
            ImGui.TextDisabled(s.Missing);
        }

        var last = step == all.Count - 1;
        ImGui.Spacing();
        ImGui.Separator();
        using (ImRaii.Disabled(step == 0))
            if (ImGui.Button(Text.T("< Back", "< Atrás")))
            {
                step--;
                stepEntered = false;
            }
        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Button, Accent with { W = 0.45f }).Push(ImGuiCol.ButtonHovered, Accent with { W = 0.6f }))
        {
            if (!last && ImGui.Button(Text.T("Next >", "Siguiente >")))
            {
                step++;
                stepEntered = false;
            }
            else if (last && ImGui.Button(Text.T("Finish", "Terminar")))
                End();
        }
        if (!last)
        {
            var skip = Text.T("Skip tour", "Saltar visita");
            ImGui.SameLine(ImGui.GetWindowContentRegionMax().X - ImGui.CalcTextSize(skip).X - ImGui.GetStyle().FramePadding.X * 2);
            if (ImGui.Button(skip))
                End();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Text.T("Close the tour. Start it again any time with the graduation cap at the top, the settings or /skinstudio tour.", "Cierra la visita. Vuelve a empezarla cuando quieras con el birrete de arriba, los ajustes o /skinstudio tour."));
        }
        Finish();
    }

    private void DrawOffer()
    {
        if (!Begin("###SkinStudioTourOffer", Find(WindowKey)))
            return;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.TextColored(Accent, FontAwesomeIcon.GraduationCap.ToIconString());
        ImGui.SameLine();
        ImGui.TextColored(Accent, Text.T("New to Skin Studio?", "¿Primera vez en Skin Studio?"));
        ImGui.Spacing();
        ImGui.TextWrapped(Text.T("Take the guided tour: it shows every part of the window, step by step, from reading your body to saving your first tattoo as a mod.", "Haz la visita guiada: enseña cada parte de la ventana, paso a paso, desde leer tu cuerpo hasta guardar tu primer tatuaje como mod."));
        ImGui.Spacing();
        ImGui.Separator();
        using (ImRaii.PushColor(ImGuiCol.Button, Accent with { W = 0.45f }).Push(ImGuiCol.ButtonHovered, Accent with { W = 0.6f }))
            if (ImGui.Button(Text.T("Start the tour", "Empezar la visita")))
                Start();
        ImGui.SameLine();
        if (ImGui.Button(Text.T("Not now", "Ahora no")))
        {
            offering = false;
            Config.TourOffered = true;
            plugin.SaveConfig();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Text.T("Start it later with the graduation cap at the top, the settings or /skinstudio tour.", "Empiézala más tarde con el birrete de arriba, los ajustes o /skinstudio tour."));
        Finish();
    }

    /// <summary>Opens the bubble beside the target (or centred), styled as a popup.</summary>
    private bool Begin(string name, Spot? target)
    {
        ImGui.SetNextWindowPos(Place(target), ImGuiCond.Always);
        ImGui.SetNextWindowSizeConstraints(new Vector2(BubbleWidth, 0), new Vector2(BubbleWidth, 2000));
        if (focusBubble)
        {
            ImGui.SetNextWindowFocus();
            focusBubble = false;
        }
        using var style = ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, S(8))
                                .Push(ImGuiStyleVar.WindowBorderSize, Math.Max(1f, S(2)))
                                .Push(ImGuiStyleVar.WindowPadding, new Vector2(S(14), S(12)));
        using var color = ImRaii.PushColor(ImGuiCol.Border, Accent);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove |
                                       ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings |
                                       ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.AlwaysAutoResize;
        if (!ImGui.Begin(name, flags))
        {
            ImGui.End();
            return false;
        }
        // Clicking the window under the bubble would hide it: keep the bubble in front (but behind open menus and popups).
        if (!ImGui.IsWindowFocused() && !ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel))
            ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + BubbleWidth - S(28));
        return true;
    }

    private void Finish()
    {
        ImGui.PopTextWrapPos();
        bubbleSize = ImGui.GetWindowSize();
        ImGui.End();
    }

    /// <summary>Beside the window if there is room (so nothing is covered), else above or below the part, else centred.</summary>
    private Vector2 Place(Spot? target)
    {
        var vp = ImGui.GetMainViewport();
        var min = vp.WorkPos;
        var max = vp.WorkPos + vp.WorkSize;
        if (target is not { } t)
            return min + (vp.WorkSize - bubbleSize) / 2;

        var (wMin, wMax) = Find(WindowKey) is { } w ? (w.Min, w.Max) : (t.Min, t.Max);
        var y = Math.Clamp(t.Min.Y - S(12), min.Y, Math.Max(min.Y, max.Y - bubbleSize.Y));
        if (wMax.X + Gap + bubbleSize.X <= max.X)
            return new Vector2(wMax.X + Gap, y);
        if (wMin.X - Gap - bubbleSize.X >= min.X)
            return new Vector2(wMin.X - Gap - bubbleSize.X, y);

        var x = Math.Clamp(t.Min.X, min.X, Math.Max(min.X, max.X - bubbleSize.X));
        if (t.Max.Y + Gap + bubbleSize.Y <= max.Y)
            return new Vector2(x, t.Max.Y + Gap);
        if (t.Min.Y - Gap - bubbleSize.Y >= min.Y)
            return new Vector2(x, t.Min.Y - Gap - bubbleSize.Y);
        if (t.Max.X + Gap + bubbleSize.X <= max.X)
            return new Vector2(t.Max.X + Gap, y);
        if (t.Min.X - Gap - bubbleSize.X >= min.X)
            return new Vector2(t.Min.X - Gap - bubbleSize.X, y);
        return min + (vp.WorkSize - bubbleSize) / 2;
    }

    private static void DrawHighlight(Spot t)
    {
        var dl = ImGui.GetForegroundDrawList();
        var pulse = Windows.Ui.ReduceMotion ? 0.9f : 0.55f + 0.45f * MathF.Sin((float)ImGui.GetTime() * 4f);
        var pad = new Vector2(S(4), S(4));
        dl.AddRectFilled(t.Min - pad, t.Max + pad, ImGui.GetColorU32(Accent with { W = 0.10f }), S(5));
        dl.AddRect(t.Min - pad, t.Max + pad, ImGui.GetColorU32(Accent with { W = pulse }), S(5), ImDrawFlags.None, S(3));
    }
}
