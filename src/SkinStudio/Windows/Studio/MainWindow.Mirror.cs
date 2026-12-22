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

/// <summary>
/// Left ↔ right: the brush and the eraser painting the same spot on the other side of the body at once, and moving or
/// copying a layer to the other side (<see cref="MirrorMap"/> for flat layers, <see cref="Symmetry"/> for stickers).
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>The other side of each skin of the body read last (built the first time it is needed).</summary>
    private readonly Dictionary<string, MirrorMap?> mirrorMaps = new();
    private BodyScan? mirrorScan;

    private MirrorMap? MirrorOf(string groupKey)
    {
        if (!ReferenceEquals(mirrorScan, Ws.Scan))
        {
            mirrorMaps.Clear();
            mirrorScan = Ws.Scan;
        }
        if (mirrorMaps.TryGetValue(groupKey, out var map))
            return map;
        map = Ws.Group(groupKey) is { } g ? MirrorMap.Build(g.Surfaces) : null;
        mirrorMaps[groupKey] = map;
        return map;
    }

    /// <summary>A flat layer on a skin whose two sides share the texture (a face): painting it always shows on both sides.</summary>
    private bool SidesShared(Layer l) => l.Mode == PlacementMode.Uv && MirrorOf(l.GroupKey) is { SidesShareTexture: true };

    // ------------------------------------------------------------------ strokes

    /// <summary>
    /// Where a stroke paints under the brush: the point on the layer's picture (null when the brush is not on it), the
    /// same for the brush's mirror image on the other side, the dab's radius on the picture, and where that mirror
    /// image is on the body (for its outline in the 3D view).
    /// </summary>
    /// <remarks>
    /// On a flat layer in the 3D view the stroke paints on the body instead (<see cref="Dab"/> and
    /// <see cref="MirrorDab"/>, see <see cref="SurfacePaints"/>): over the texture's seams, without cuts.
    /// </remarks>
    private readonly record struct BrushHit(Vector2? St, Vector2? Mirror, Vector2 Radius, Vector3? MirrorWorld = null,
                                            SurfaceDab? Dab = null, SurfaceDab? MirrorDab = null)
    {
        public bool Any => St != null || Mirror != null || Dab != null || MirrorDab != null;
    }

    /// <summary>The second line of a stroke on a flat layer, from the texture position under the brush.</summary>
    private Vector2? MirrorFromUv(Layer l, Projection projection, Vector2 uv, out Vector2 otherUv)
    {
        otherUv = default;
        if (!Cfg.BrushMirror || l.Mode != PlacementMode.Uv || MirrorOf(l.GroupKey) is not { } map || !map.OtherUv(uv, out otherUv))
            return null;
        projection.Map(otherUv, default, default, out var st, out _);
        return st;
    }

    /// <summary>
    /// The second line of a stroke on the body, from the body point under the brush: with “Mirror strokes”, and always
    /// on a sticker painted on both sides (so the eraser also works on its mirror image).
    /// </summary>
    private Vector2? MirrorFromBody(Layer l, Projection projection, Vector3 p, Vector3 n, out Vector3? world)
    {
        world = null;
        if (l.Mode == PlacementMode.Projected)
        {
            if (!Cfg.BrushMirror && !l.Symmetric)
                return null;
            // The sticker is the same on both sides (its mirror image shares the mask), so the reflected point is
            // painted through the sticker itself; no need to find the skin there.
            var rp = Symmetry.Reflect(p);
            world = rp;
            return projection.Map(default, rp, Symmetry.Reflect(n), out var st, out _) ? st : null;
        }
        if (!Cfg.BrushMirror || MirrorOf(l.GroupKey) is not { } map || !map.Other(p, out var op, out _, out var ouv))
            return null;
        world = op;
        projection.Map(ouv, default, default, out var st2, out _);
        return st2;
    }

    private Vector2? lastStrokeSt, lastMirrorSt;
    private SurfaceDab? lastStrokeDab, lastMirrorDab;

    /// <summary>
    /// Paints both lines of a stroke. The brush's line goes on where it comes back onto the layer, as before; the
    /// mirror's line is lifted where it leaves the skin or jumps (its side of the texture is laid out in other pieces),
    /// so it never draws a line across the texture.
    /// </summary>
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
            // Round the back of a limb a wrapped picture ends where it starts: not a line across all of it.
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

    /// <summary>From one end of a picture to the other in one step.</summary>
    private static bool Jumps(Vector2 a, Vector2 b) => MathF.Abs(a.X - b.X) > 0.5f || MathF.Abs(a.Y - b.Y) > 0.5f;

    /// <summary>Both lines of a stroke on the body (<see cref="BrushHit.Dab"/>): the mirror's lifted where it jumps.</summary>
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
        stroke?.Lift(path);
        foreach (var (_, ps) in paintStrokes)
            ps.Lift(path);
    }

    /// <summary>The outline of the brush's mirror image, a little fainter than the brush's.</summary>
    private void DrawMirrorCursor(ImDrawListPtr dl, Vector2 at)
    {
        var col = tool == Tool.Erase ? 0x907F7FFFu : 0x907FFF9Fu;
        dl.AddCircle(at, BrushPixels, 0x60000000, 48, S(3));
        dl.AddCircle(at, BrushPixels, col, 48, S(1.5f));
        dl.AddLine(at - new Vector2(S(4), 0), at + new Vector2(S(4), 0), col, S(1));
        dl.AddLine(at - new Vector2(0, S(4)), at + new Vector2(0, S(4)), col, S(1));
    }

    /// <summary>The mirror image's outline in the 3D view, where it paints.</summary>
    private void DrawMirrorCursor3D(ImDrawListPtr dl, BrushHit hit, Vector2 origin, Vector2 avail)
    {
        if (hit.Mirror == null || hit.MirrorWorld is not { } p || frame == null ||
            !frame.Camera.ToScreen(p, frame.Width, frame.Height, out var sp, out _))
            return;
        DrawMirrorCursor(dl, origin + sp / new Vector2(frame.Width, frame.Height) * avail);
    }

    private void MirrorStrokeToggle()
    {
        var on = Cfg.BrushMirror;
        if (Ui.IconButton("mirrorStroke", FontAwesomeIcon.ArrowsAltH,
                          T("Mirror strokes (M): the brush and the eraser also paint the same spot on the other side of the body (left ↔ right), on the texture and in 3D.",
                            "Trazos en espejo (M): el pincel y el borrador pintan también el mismo sitio en el otro lado del cuerpo (izquierda ↔ derecha), en la textura y en 3D."),
                          on))
        {
            Cfg.BrushMirror = !on;
            plugin.SaveConfig();
        }
    }

    // ------------------------------------------------------------------ the other side

    /// <summary>Buttons that move or copy the layer to the other side of the body, at the same spot.</summary>
    private void DrawOtherSide(Layer l)
    {
        if (l.Fixed)
            return;
        if (Ui.Button(FontAwesomeIcon.ExchangeAlt, T("To the other side", "Al otro lado")))
            MirrorToOtherSide(l, copy: false);
        Tooltip(T("Moves it to the same spot on the other side of the body (left ↔ right), mirrored.",
                  "La lleva al mismo sitio en el otro lado del cuerpo (izquierda ↔ derecha), en espejo."));
        ImGui.SameLine();
        if (Ui.Button(FontAwesomeIcon.Clone, T("Copy to the other side", "Copiar al otro lado")))
            MirrorToOtherSide(l, copy: true);
        Tooltip(l.Mode == PlacementMode.Projected
            ? T("Adds a mirrored copy at the same spot on the other side of the body, as a layer of its own. (“Both sides” below keeps both sides the same instead.)",
                "Añade una copia en espejo en el mismo sitio del otro lado del cuerpo, como capa aparte. (“Ambos lados”, abajo, mantiene en cambio los dos lados iguales.)")
            : T("Adds a mirrored copy at the same spot on the other side of the body, as a layer of its own.",
                "Añade una copia en espejo en el mismo sitio del otro lado del cuerpo, como capa aparte."));
    }

    /// <summary>Moves (or copies) a layer to the same spot on the other side of the body, mirrored. One undo step.</summary>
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
            // Not painted on both sides: the copy is the other side.
            target.Symmetric = false;
            Ed.InsertAbove(l, target);
        }
        else
            Ed.Replace(l, target);
    }
}
