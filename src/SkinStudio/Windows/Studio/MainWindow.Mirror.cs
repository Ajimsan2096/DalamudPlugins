using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SkinStudio.Body;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private Vector2? lastStrokeSt, lastMirrorSt;
    private SurfaceDab? lastStrokeDab, lastMirrorDab;

    private MirrorMap? MirrorOf(string groupKey) => PrepareSkins().Mirrors.GetValueOrDefault(groupKey)?.Value;

    /// <summary>Erasing from the skin has its own, off to begin with: a tattoo is rarely the same on both sides.</summary>
    private bool cleanSkinMirror;

    private bool MirrorStrokes(Layer? l) => l is { Restores: true } ? cleanSkinMirror : Cfg.BrushMirror;

    private void SwitchMirrorStrokes(Layer? l)
    {
        if (l is { Restores: true })
        {
            cleanSkinMirror = !cleanSkinMirror;
            return;
        }
        Cfg.BrushMirror = !Cfg.BrushMirror;
        plugin.SaveConfig();
    }

    private bool SidesShared(Layer l) => l.Mode == PlacementMode.Uv && MirrorOf(l.GroupKey) is { SidesShareTexture: true };

    private readonly record struct BrushHit(Vector2? St, Vector2? Mirror, Vector2 Radius, Vector3? MirrorWorld = null,
                                            SurfaceDab? Dab = null, SurfaceDab? MirrorDab = null)
    {
        public bool Any => St != null || Mirror != null || Dab != null || MirrorDab != null;
    }

    private Vector2? MirrorFromUv(Layer l, Projection projection, Vector2 uv, out Vector2 otherUv)
    {
        otherUv = default;
        if (!MirrorStrokes(l) || l.Mode != PlacementMode.Uv || MirrorOf(l.GroupKey) is not { } map || !map.OtherUv(uv, out otherUv))
            return null;
        projection.Map(otherUv, default, default, out var st, out _);
        return st;
    }

    private Vector2? MirrorFromBody(Layer l, Projection projection, Vector3 p, Vector3 n, out Vector3? world)
    {
        world = null;
        if (l.Mode == PlacementMode.Projected)
        {
            if (!MirrorStrokes(l) && !l.Symmetric)
                return null;
            var rp = Symmetry.Reflect(p);
            world = rp;
            return projection.Map(default, rp, Symmetry.Reflect(n), out var st, out _) ? st : null;
        }
        if (!MirrorStrokes(l) || MirrorOf(l.GroupKey) is not { } map || !map.Other(p, out var op, out _, out var ouv))
            return null;
        world = op;
        projection.Map(ouv, default, default, out var st2, out _);
        return st2;
    }

    private void StrokeAt(BrushHit hit)
    {
        if (hit.Dab != null || hit.MirrorDab != null)
        {
            SurfaceStrokeAt(hit);
            return;
        }
        if (hit.Mirror is { } m)
        {
            var moved = hit.St is { } s0 && lastStrokeSt is { } p0 ? Vector2.Distance(s0, p0) : 0f;
            if (lastMirrorSt is { } w0 && strokeProjection.Wrapped && Jumps(w0, m))
                LiftStroke(1);
            if (lastMirrorSt is { } m0 && Vector2.Distance(m, m0) > moved * 4 + hit.Radius.Length() * 4)
                LiftStroke(1);
        }
        if (hit.St is { } st)
        {
            if (strokeProjection.Wrapped && lastStrokeSt is { } before && Jumps(before, st))
                LiftStroke(0);
            StrokeTo(st, hit.Radius);
            lastStrokeSt = st;
        }
        if (hit.Mirror is { } mirror)
            StrokeTo(mirror, hit.Radius, 1);
        else
            LiftStroke(1);
        lastMirrorSt = hit.Mirror;
    }

    private static bool Jumps(Vector2 a, Vector2 b) => MathF.Abs(a.X - b.X) > 0.5f || MathF.Abs(a.Y - b.Y) > 0.5f;

    private void SurfaceStrokeAt(BrushHit hit)
    {
        if (hit.MirrorDab is { } m)
        {
            var moved = hit.Dab is { } d0 && lastStrokeDab is { } p0 ? Vector3.Distance(d0.Point, p0.Point) : 0f;
            if (lastMirrorDab is { } m0 && Vector3.Distance(m.Point, m0.Point) > moved * 4 + m.Radius * 4)
                LiftStroke(1);
        }
        if (hit.Dab is { } dab)
        {
            SurfaceStrokeTo(dab);
            lastStrokeDab = dab;
        }
        if (hit.MirrorDab is { } mirror)
            SurfaceStrokeTo(mirror, 1);
        else
            LiftStroke(1);
        lastMirrorDab = hit.MirrorDab;
    }

    private void LiftStroke(int path)
    {
        var masks = maskStrokes.ToArray();
        var paint = paintStrokes.Select(p => p.Stroke).ToArray();
        Ws.Strokes.Run(() =>
        {
            foreach (var ms in masks)
                ms.Lift(path);
            foreach (var ps in paint)
                ps.Lift(path);
        });
    }

    private void DrawMirrorCursor(ImDrawListPtr dl, Vector2 at)
    {
        var col = tool == Tool.Erase ? 0x907F7FFFu : CursorColor(0.56f);
        dl.AddCircle(at, BrushPixels, 0x60000000, 48, S(3));
        dl.AddCircle(at, BrushPixels, col, 48, S(1.5f));
        dl.AddLine(at - new Vector2(S(4), 0), at + new Vector2(S(4), 0), col, S(1));
        dl.AddLine(at - new Vector2(0, S(4)), at + new Vector2(0, S(4)), col, S(1));
    }

    private void DrawMirrorCursor3D(ImDrawListPtr dl, BrushHit hit, Vector2 origin, Vector2 avail)
    {
        if (hit.Mirror == null || hit.MirrorWorld is not { } p || frame == null ||
            !frame.Camera.ToScreen(p, frame.Width, frame.Height, out var sp, out _))
            return;
        DrawMirrorCursor(dl, origin + sp / new Vector2(frame.Width, frame.Height) * avail);
    }

    private void MirrorStrokeToggle()
    {
        var on = MirrorStrokes(Ed.Selected);
        var help = T("Mirror strokes (M): the brush and the eraser also paint the same spot on the other side of the body (left ↔ right), on the texture and in 3D.",
                            "Trazos en espejo (M): el pincel y el borrador pintan también el mismo sitio en el otro lado del cuerpo (izquierda ↔ derecha), en la textura y en 3D.");
        if (barNarrow ? Ui.IconButton("mirror", FontAwesomeIcon.ArrowsAltH, help, on) : Ui.IconButtonWithState(FontAwesomeIcon.ArrowsAltH, T("Mirror", "Espejo"), on, help))
            SwitchMirrorStrokes(Ed.Selected);
    }

    private void DrawOtherSide(Layer l)
    {
        if (l.Mode == PlacementMode.Projected)
        {
            var symmetric = l.Symmetric;
            if (ImGui.Checkbox(T("Both sides (mirrored)", "Ambos lados (en espejo)"), ref symmetric))
                Edit(() => l.Symmetric = symmetric);
            Tooltip(T("Also paints its mirror image on the other side of the body (left ↔ right), with the same picture, settings and erased parts. Its outline shows faintly in the 3D view.",
                      "Pinta también su imagen en espejo en el otro lado del cuerpo (izquierda ↔ derecha), con la misma imagen, ajustes y partes borradas. Su contorno se ve tenue en la vista 3D."));
        }
        if (Ui.Button(FontAwesomeIcon.ExchangeAlt, T("Move there", "Mover allí")))
            MirrorToOtherSide(l, copy: false);
        Tooltip(T("Moves it to the same spot on the other side of the body (left ↔ right), mirrored.",
                  "La lleva al mismo sitio en el otro lado del cuerpo (izquierda ↔ derecha), en espejo."));
        var copy = T("Copy there", "Copiar allí");
        Ui.Flow(Ui.ButtonWidth(FontAwesomeIcon.Clone, copy));
        if (Ui.Button(FontAwesomeIcon.Clone, copy))
            MirrorToOtherSide(l, copy: true);
        Tooltip(T("Adds a mirrored copy at the same spot on the other side of the body, as a layer of its own.",
                  "Añade una copia en espejo en el mismo sitio del otro lado del cuerpo, como capa aparte."));
    }

    private void MirrorToOtherSide(Layer l, bool copy)
    {
        var target = copy ? l.Clone() : l.Snapshot();
        if (copy && l.Name.Length > 0)
            target.Name = l.Name + T(" · other side", " · otro lado");
        if (l.Mode == PlacementMode.Projected)
        {
            var m = Symmetry.Mirrored(l);
            target.Origin = m.Origin;
            target.Direction = m.Direction;
            target.Up = m.Up;
            target.Mirror = m.Mirror;
            target.Rotation = m.Rotation;
            target.Bend = m.Bend;
        }
        else if (MirrorOf(l.GroupKey) is { } map && map.MirrorFlat(l, out var center, out var size, out var rotation, out var mirror))
        {
            target.Center = center;
            target.Size = size;
            target.Rotation = rotation;
            target.Mirror = mirror;
            if (mirror != l.Mirror)
                target.Bend = l.FlippedBend;
        }
        else
        {
            Plugin.Notify(T("Its other side could not be found: is its centre on the body?",
                            "No se encontró su otro lado: ¿está su centro sobre el cuerpo?"), true);
            return;
        }
        if (copy)
        {
            target.Symmetric = false;
            Ed.InsertAbove(l, target);
        }
        else
            Ed.Replace(l, target);
    }
}
