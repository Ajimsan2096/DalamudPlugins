using DalamudPlugins.Shared.Theme;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Tutorial;

/// <summary>
/// Guided tours (a bubble next to the highlighted part of the window, step by step) and one-time tips.
/// The windows say where their parts are with <see cref="Anchor()"/>; <see cref="Draw"/> runs after them.
/// Everything can be skipped: "Skip tour" in a bubble, "Turn off tips" in a tip, or Settings › Guided tours.
/// </summary>
public sealed class TutorialService
{
    private static float BubbleWidth => S(380);
    private static float Gap => S(14);
    private const string MainKey = "main.window";
    private const string PreviewKey = "preview.window";

    private readonly Plugin plugin;
    private readonly Dictionary<string, Spot> anchors = new();
    private readonly ConcurrentQueue<string> pendingTips = new();
    private readonly ConcurrentDictionary<string, byte> queuedTips = new();

    private string? tourId;
    private int step;
    private bool stepEntered;
    private bool focusBubble;
    private string? tipId;
    /// <summary>Anchor of the step just entered: its window scrolls to it once if it is out of view.</summary>
    private string? scrollTo;
    private Vector2 bubbleSize = new(380, 160);

    private readonly record struct Spot(Vector2 Min, Vector2 Max, int Frame);

    public TutorialService(Plugin plugin) => this.plugin = plugin;

    public bool TourRunning => tourId != null;
    private Configuration Config => plugin.Configuration;

    // ---------------------------------------------------------------- anchors (called by the windows while drawing)

    /// <summary>Remembers the rectangle of the last ImGui item under <paramref name="key"/>.</summary>
    public void Anchor(string key) => Set(key, ImGui.GetItemRectMin(), ImGui.GetItemRectMax());

    /// <summary>Remembers the current window's (or child's) rectangle.</summary>
    public void AnchorWindow(string key)
    {
        var pos = ImGui.GetWindowPos();
        Set(key, pos, pos + ImGui.GetWindowSize());
    }

    /// <summary>Remembers a rectangle given in screen coordinates.</summary>
    public void AnchorRect(string key, Vector2 min, Vector2 max) => Set(key, min, max);

    /// <summary>Like <see cref="AnchorRect"/>, but keeps the first rectangle given this frame (the first row of a list).</summary>
    public void AnchorFirst(string key, Vector2 min, Vector2 max)
    {
        if (!anchors.TryGetValue(key, out var a) || a.Frame != ImGui.GetFrameCount())
            Set(key, min, max);
    }

    /// <summary>Stores the part of the rectangle that is visible (scrolled-out parts are cut); nothing if none is.</summary>
    private void Set(string key, Vector2 min, Vector2 max)
    {
        var dl = ImGui.GetWindowDrawList();
        var clipMin = dl.GetClipRectMin();
        var clipMax = dl.GetClipRectMax();
        if (key == scrollTo)
        {
            scrollTo = null;
            if (min.Y < clipMin.Y || max.Y > clipMax.Y)
                ImGui.SetScrollFromPosY(min.Y - ImGui.GetWindowPos().Y - S(8), 0f);
        }
        min = Vector2.Max(min, clipMin);
        max = Vector2.Min(max, clipMax);
        if (max.X - min.X < 2 || max.Y - min.Y < 2)
            return;
        anchors[key] = new Spot(min, max, ImGui.GetFrameCount());
    }

    private Spot? Find(string? key)
    {
        if (key != null && anchors.TryGetValue(key, out var a) && a.Frame >= ImGui.GetFrameCount() - 2)
            return a;
        return null;
    }

    private static string? WindowKey(TourWindow w) => w switch
    {
        TourWindow.Main => MainKey,
        TourWindow.Preview => PreviewKey,
        _ => null,
    };

    private bool IsOpen(TourWindow w) => w switch
    {
        TourWindow.Main => plugin.MainWin.IsOpen,
        TourWindow.Preview => plugin.PreviewOpen,
        _ => true,
    };

    // ---------------------------------------------------------------- tours

    public bool StartTour(string id)
    {
        var t = TourContent.Get(id);
        if (t == null)
            return false;
        tipId = null;
        tourId = t.Id;
        step = 0;
        stepEntered = false;
        focusBubble = true;
        // Starting a tour answers its offer.
        Config.SeenTips.Add(TourContent.OfferId(t.Id));
        plugin.SaveConfig();
        return true;
    }

    /// <summary>Ends the tour; skipped or finished, it is not offered again.</summary>
    public void EndTour()
    {
        if (tourId == null)
            return;
        Config.CompletedTours.Add(tourId);
        plugin.SaveConfig();
        tourId = null;
    }

    private void GoTo(Tour tour, int index)
    {
        step = Math.Clamp(index, 0, tour.Steps.Count - 1);
        stepEntered = false;
    }

    private void EnterStep(TourStep s)
    {
        stepEntered = true;
        scrollTo = s.Anchor;
        if (s.Section is { } section)
            plugin.MainWin.ShowForTour(section, s.Sub);
        else if (s.Window == TourWindow.Main)
            plugin.MainWin.IsOpen = true;
    }

    // ---------------------------------------------------------------- tips

    /// <summary>Queues a one-time tip (thread-safe). Ignored if already seen or tips are off.</summary>
    public void ShowTip(string id)
    {
        if (!Config.SeenTips.Contains(id) && queuedTips.TryAdd(id, 0))
            pendingTips.Enqueue(id);
    }

    public void SetTipsEnabled(bool enabled)
    {
        Config.TipsEnabled = enabled;
        if (!enabled)
            tipId = null;
        plugin.SaveConfig();
    }

    /// <summary>Every tip and tour offer will be shown again.</summary>
    public void ResetTips()
    {
        Config.SeenTips.Clear();
        Config.CompletedTours.Clear();
        Config.TipsEnabled = true;
        queuedTips.Clear();
        plugin.SaveConfig();
    }

    private void DismissTip()
    {
        if (tipId == null)
            return;
        Config.SeenTips.Add(tipId);
        plugin.SaveConfig();
        tipId = null;
    }

    private void PickNextTip()
    {
        if (tipId != null || !Config.TipsEnabled)
            return;
        while (pendingTips.TryPeek(out var id))
        {
            var tip = TourContent.GetTip(id);
            if (tip == null || Config.SeenTips.Contains(id))
            {
                Drop(id);
                continue;
            }
            // A tip about a window waits until it is open.
            if (!IsOpen(tip.Window))
                break;
            Drop(id);
            tipId = id;
            focusBubble = true;
            return;
        }

        // Offer the tour of the section on screen: the main tour first, then the tour of each section the first time.
        var main = plugin.MainWin;
        if (!main.IsOpen || plugin.PreviewOpen)
            return;
        var offer = TourContent.OfferId(TourContent.MainTourId);
        if (Config.SeenTips.Contains(offer) || Config.CompletedTours.Contains(TourContent.MainTourId))
        {
            if (TourContent.TourFor(main.CurrentTab) is not { } id || id == TourContent.MainTourId || Config.CompletedTours.Contains(id))
                return;
            offer = TourContent.OfferId(id);
            if (Config.SeenTips.Contains(offer) || !main.SectionReady)
                return;
        }
        tipId = offer;
        focusBubble = true;
    }

    private void Drop(string id)
    {
        pendingTips.TryDequeue(out _);
        queuedTips.TryRemove(id, out _);
    }

    // ---------------------------------------------------------------- drawing

    /// <summary>Draws the current tour bubble or tip. Must run after the plugin's windows.</summary>
    public void Draw()
    {
        if (tourId != null)
        {
            if (TourContent.Get(tourId) is { } tour)
                DrawTourStep(tour);
            else
                tourId = null;
            return;
        }
        PickNextTip();
        if (tipId == null)
            return;
        var tip = TourContent.GetTip(tipId);
        if (tip == null || !Config.TipsEnabled)
        {
            tipId = null;
            return;
        }
        // The offer of a section's tour goes away (unanswered) when you go to another section.
        if (tip.OfferTour is { } offered && offered != TourContent.MainTourId && TourContent.TourFor(plugin.MainWin.CurrentTab) != offered)
        {
            tipId = null;
            return;
        }
        if (!IsOpen(tip.Window))
        {
            // The window was closed: an offer comes back next time; a tip waits in the queue again.
            if (tip.OfferTour == null)
                ShowTip(tip.Id);
            tipId = null;
            return;
        }
        DrawTip(tip);
    }

    private void DrawTourStep(Tour tour)
    {
        step = Math.Clamp(step, 0, tour.Steps.Count - 1);
        var s = tour.Steps[step];
        if (!stepEntered)
            EnterStep(s);

        var windowOpen = IsOpen(s.Window);
        var exact = windowOpen ? Find(s.Anchor) : null;
        var target = exact ?? (windowOpen ? Find(WindowKey(s.Window)) : null);
        if (target is { } t)
            DrawHighlight(t);

        if (!Begin("###MCTourBubble", target))
            return;

        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.TextColored(Accent, tour.Icon.ToIconString());
        ImGui.SameLine();
        ImGui.TextColored(Muted, TF("Guided tour: {0}   {1} / {2}", "Visita guiada: {0}   {1} / {2}", tour.Name, step + 1, tour.Steps.Count));
        using (ImRaii.PushColor(ImGuiCol.PlotHistogram, Accent))
            ImGui.ProgressBar((step + 1f) / tour.Steps.Count, new Vector2(-1, S(4)), string.Empty);
        ImGui.Spacing();
        ImGui.TextColored(Accent, s.Title);
        ImGui.Spacing();
        ImGui.TextWrapped(s.Body);

        if (s.TryIt != null)
        {
            ImGui.Spacing();
            if (s.Done?.Invoke(plugin) == true)
                ImGui.TextColored(Green, T("Done! Press Next.", "¡Hecho! Pulsa Siguiente."));
            else
                ImGui.TextColored(Blue, T("Try it: ", "Pruébalo: ") + s.TryIt);
        }

        if (!windowOpen)
        {
            ImGui.Spacing();
            ImGui.TextColored(Orange, T("The window for this step was closed.", "Se ha cerrado la ventana de este paso."));
            ImGui.SameLine();
            if (ImGui.SmallButton(T("Open it again", "Volver a abrirla")))
                stepEntered = false;
        }
        else if (s.Anchor != null && exact == null)
        {
            ImGui.Spacing();
            var elsewhere = s.Section is { } section && plugin.MainWin.CurrentTab != section;
            ImGui.TextColored(Muted, elsewhere
                ? T("This part is in another section.", "Esta parte está en otra sección.")
                : T("This part appears when there is something to show (after an analysis, with Penumbra and Glamourer loaded).",
                    "Esta parte aparece cuando hay algo que mostrar (tras un análisis, con Penumbra y Glamourer cargados)."));
            if (elsewhere)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton(T("Show me", "Enséñamela")))
                    stepEntered = false;
            }
        }

        var last = step == tour.Steps.Count - 1;
        if (last && tour.Id == TourContent.MainTourId)
            DrawMoreTours();

        ImGui.Spacing();
        ImGui.Separator();
        using (ImRaii.Disabled(step == 0))
        {
            if (ImGui.Button(T("< Back", "< Atrás")))
                GoTo(tour, step - 1);
        }
        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(Accent, 0.45f)).Push(ImGuiCol.ButtonHovered, PluginTheme.Fill(Accent, 0.6f)))
        {
            if (!last)
            {
                if (ImGui.Button(T("Next >", "Siguiente >")))
                    GoTo(tour, step + 1);
            }
            else if (ImGui.Button(T("Finish", "Terminar")))
            {
                EndTour();
            }
        }

        if (!last)
        {
            var skip = T("Skip tour", "Saltar visita");
            ImGui.SameLine(ImGui.GetWindowContentRegionMax().X - ImGui.CalcTextSize(skip).X - ImGui.GetStyle().FramePadding.X * 2);
            if (ImGui.Button(skip))
                EndTour();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(T("Close the tour. Start it again any time with /curator tour, Settings › Guided tours or the graduation cap next to a section's title.",
                                   "Cierra la visita. Vuelve a empezarla cuando quieras con /curator tour, Ajustes › Visitas guiadas o el birrete junto al título de una sección."));
        }
        End();
    }

    /// <summary>At the end of the main tour: a button for the tour of each section.</summary>
    private void DrawMoreTours()
    {
        ImGui.Spacing();
        ImGui.TextColored(Muted, T("Tours of each section:", "Visitas de cada sección:"));
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        var first = true;
        foreach (var other in TourContent.Tours.Where(t => t.Id != TourContent.MainTourId))
        {
            var label = (Config.CompletedTours.Contains(other.Id) ? "✓ " : string.Empty) + other.Name;
            var w = ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2;
            if (!first && ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + w <= right)
                ImGui.SameLine();
            first = false;
            if (ImGui.SmallButton($"{label}##tour{other.Id}"))
            {
                EndTour();
                StartTour(other.Id);
                return;
            }
        }
    }

    private void DrawTip(Tip t)
    {
        var target = Find(t.Anchor) ?? Find(WindowKey(t.Window));
        if (t.Anchor != null && Find(t.Anchor) is { } a)
            DrawHighlight(a);

        if (!Begin("###MCTip", target))
            return;

        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.TextColored(Accent, (t.OfferTour != null ? FontAwesomeIcon.GraduationCap : FontAwesomeIcon.Lightbulb).ToIconString());
        ImGui.SameLine();
        ImGui.TextColored(Muted, T("Mod Curator tip", "Consejo de Mod Curator"));
        ImGui.TextColored(Accent, t.Title);
        ImGui.Spacing();
        ImGui.TextWrapped(t.Body);
        ImGui.Spacing();
        ImGui.Separator();

        using (ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(Accent, 0.45f)).Push(ImGuiCol.ButtonHovered, PluginTheme.Fill(Accent, 0.6f)))
        {
            if (t.OfferTour != null)
            {
                if (ImGui.Button(T("Start the tour", "Empezar la visita")))
                {
                    var id = t.OfferTour;
                    DismissTip();
                    StartTour(id);
                }
            }
            else if (ImGui.Button(T("Got it", "Entendido")))
            {
                DismissTip();
            }
        }
        if (t.OfferTour != null)
        {
            ImGui.SameLine();
            if (ImGui.Button(T("Not now", "Ahora no")))
                DismissTip();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(T("Start it later with the graduation cap next to the section's title, /curator tour or Settings › Guided tours.",
                                   "Empiézala más tarde con el birrete junto al título de la sección, /curator tour o Ajustes › Visitas guiadas."));
        }

        var off = T("Turn off tips", "Desactivar consejos");
        ImGui.SameLine(ImGui.GetWindowContentRegionMax().X - ImGui.CalcTextSize(off).X - ImGui.GetStyle().FramePadding.X * 2);
        if (ImGui.Button(off))
        {
            DismissTip();
            SetTipsEnabled(false);
            Plugin.ChatGui.Print(T("Tips turned off. Turn them back on in Settings › Guided tours (or /curator tips on).",
                                   "Consejos desactivados. Vuelve a activarlos en Ajustes › Visitas guiadas (o /curator tips on)."), "Mod Curator");
        }
        End();
    }

    /// <summary>Opens the bubble window next to the target (or centred), styled as a popup.</summary>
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

    private void End()
    {
        ImGui.PopTextWrapPos();
        bubbleSize = ImGui.GetWindowSize();
        ImGui.End();
    }

    /// <summary>Beside the target's window if there is room (so nothing is covered), else above/below the element, else centred.</summary>
    private Vector2 Place(Spot? target)
    {
        var vp = ImGui.GetMainViewport();
        var min = vp.WorkPos;
        var max = vp.WorkPos + vp.WorkSize;
        if (target is not { } t)
            return min + (vp.WorkSize - bubbleSize) / 2;

        var win = WindowRectAround(t);
        var y = Math.Clamp(t.Min.Y - S(12), min.Y, Math.Max(min.Y, max.Y - bubbleSize.Y));
        if (win.Max.X + Gap + bubbleSize.X <= max.X)
            return new Vector2(win.Max.X + Gap, y);
        if (win.Min.X - Gap - bubbleSize.X >= min.X)
            return new Vector2(win.Min.X - Gap - bubbleSize.X, y);

        // No room beside the window: next to the element, inside the window.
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

    /// <summary>The plugin window that contains the element (so the bubble goes beside it, not on top of it).</summary>
    private (Vector2 Min, Vector2 Max) WindowRectAround(Spot t)
    {
        foreach (var key in new[] { PreviewKey, MainKey })
        {
            if (Find(key) is { } w && t.Min.X >= w.Min.X - 1 && t.Max.X <= w.Max.X + 1 &&
                t.Min.Y >= w.Min.Y - 1 && t.Max.Y <= w.Max.Y + 1)
                return (w.Min, w.Max);
        }
        return (t.Min, t.Max);
    }

    private static void DrawHighlight(Spot t)
    {
        var dl = ImGui.GetForegroundDrawList();
        var pulse = 0.55f + 0.45f * MathF.Sin((float)ImGui.GetTime() * 4f);
        var pad = new Vector2(S(4), S(4));
        dl.AddRectFilled(t.Min - pad, t.Max + pad, ImGui.GetColorU32(Accent with { W = 0.10f }), S(5));
        dl.AddRect(t.Min - pad, t.Max + pad, ImGui.GetColorU32(Accent with { W = pulse }), S(5), ImDrawFlags.None, S(3));
    }
}
