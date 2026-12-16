using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>How each vertex of a mesh follows the skeleton: up to 4 or 8 bones per vertex, by name, with weights.</summary>
public sealed class VertexSkin
{
    /// <summary>The bones the mesh uses (its bone table): <see cref="Indices"/> point into it.</summary>
    public required string[] Bones { get; init; }
    /// <summary>Bones per vertex (4, or 8 in models with eight weights).</summary>
    public required int Influences { get; init; }
    /// <summary>Vertex count × <see cref="Influences"/> indices into <see cref="Bones"/>.</summary>
    public required byte[] Indices { get; init; }
    /// <summary>Vertex count × <see cref="Influences"/> weights (0–1).</summary>
    public required float[] Weights { get; init; }
}

/// <summary>A bone's position, rotation and scale (Havok's qs-transform).</summary>
public readonly record struct BoneTransform(Vector3 Translation, Quaternion Rotation, Vector3 Scale)
{
    public static readonly BoneTransform Identity = new(Vector3.Zero, Quaternion.Identity, Vector3.One);

    /// <summary>As a matrix for row vectors (scale, then rotation, then translation).</summary>
    public Matrix4x4 Matrix => Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(Rotation)) * Matrix4x4.CreateTranslation(Translation);
}

/// <summary>One bone of a captured skeleton.</summary>
/// <param name="Reference">Its rest pose, relative to its parent.</param>
/// <param name="Local">Its pose this frame as the animation set it, relative to its parent.</param>
/// <param name="Model">Its pose this frame in the character's space, after plugins such as Customize+ changed it (null when not known).</param>
public sealed record PoseBone(string Name, int Parent, BoneTransform Reference, BoneTransform Local, BoneTransform? Model);

/// <summary>One part of your character's skeleton (body, face, hair…) as it was this frame.</summary>
public sealed record PosePartial(string Name, List<PoseBone> Bones);

/// <summary>Your character's skeleton as it was when the body was read.</summary>
public sealed class CharacterPose
{
    public required List<PosePartial> Partials { get; init; }
    /// <summary>Customize+ is loaded: when its changes can't be told apart from the animation, the whole pose is used.</summary>
    public bool CustomizePlus { get; init; }
}

/// <summary>How the face was shaped.</summary>
public enum FaceShape
{
    /// <summary>As the model is made (no pose, or Customize+ off).</summary>
    AsModelled,
    /// <summary>With only the changes made over the animation (Customize+), the expression left out.</summary>
    CustomizePlus,
    /// <summary>As the game showed it when read: Customize+ and the expression of that moment.</summary>
    Live,
}

/// <summary>
/// Shapes the face like your character's: the face model is made in the rest pose, and Customize+ changes its bones
/// (jaw, cheeks, nose, the head's size…). Everything is taken relative to the head (j_kao), so where the head is and
/// how the body stands don't move the face away from the body it is shown on.
/// </summary>
public static class FacePose
{
    public const string Head = "j_kao";
    /// <summary>A bone moved by less than this (metres, or scale and rotation units) counts as not changed.</summary>
    public const float Tolerance = 1e-3f;

    private sealed class Partial
    {
        public required PosePartial Source { get; init; }
        public required Matrix4x4[] Rest { get; init; }
        public required Matrix4x4[] Anim { get; init; }
        public required Matrix4x4[] Live { get; init; }
        public required int HeadIndex { get; init; }
    }

    /// <summary>Per bone name, how it moves vertices from the model's shape to your character's; empty when nothing changes.</summary>
    /// <param name="bones">The bones the face uses (others are left out of the decision).</param>
    /// <param name="details">If given, what was found for each bone that was left out.</param>
    public static (Dictionary<string, Matrix4x4> Skinning, FaceShape Shape) Solve(CharacterPose? pose, IEnumerable<string> bones, List<string>? details = null)
    {
        var result = new Dictionary<string, Matrix4x4>(StringComparer.OrdinalIgnoreCase);
        if (pose == null || pose.Partials.Count == 0)
            return (result, FaceShape.AsModelled);
        var partials = pose.Partials.Select(Build).Where(p => p.HeadIndex >= 0).ToList();
        if (partials.Count == 0)
            return (result, FaceShape.AsModelled);
        // The head in the model's space: from the first skeleton that has it (the body's).
        var head = Rigid(partials[0].Rest[partials[0].HeadIndex]);
        Matrix4x4.Invert(head, out var headInv);
        // A size given to the whole character (its height in Customize+) reaches the head through the neck: left out,
        // as the body is shown as it is made. The head's own size (and the face's) stays.
        var neck = partials[0].Source.Bones[partials[0].HeadIndex].Parent;
        var bodyScale = neck >= 0 ? Size(partials[0].Live[neck]) / MathF.Max(Size(partials[0].Anim[neck]), 1e-6f) : 1f;
        var unscale = bodyScale > 1e-3f && MathF.Abs(bodyScale - 1) > Tolerance ? Matrix4x4.CreateScale(1 / bodyScale) : Matrix4x4.Identity;

        // Each bone from the skeleton it belongs to: a skeleton's own bones before the copies other skeletons hang from.
        var used = new List<(string Name, Matrix4x4 Bind, Matrix4x4 Anim, Matrix4x4 Live)>();
        foreach (var name in bones.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var found = partials.Select(p => (P: p, I: p.Source.Bones.FindIndex(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase))))
                                .Where(x => x.I >= 0).OrderBy(x => x.P.Source.Bones[x.I].Parent < 0 ? 1 : 0).FirstOrDefault();
            if (found.P == null)
                continue;
            var p = found.P;
            used.Add((name, Relative(p.Rest, found.I, p.HeadIndex), Relative(p.Anim, found.I, p.HeadIndex), Relative(p.Live, found.I, p.HeadIndex) * unscale));
        }
        if (used.Count == 0)
            return (result, FaceShape.AsModelled);

        // Changes over the animation (what Customize+ writes) are taken alone; when there are none to see, the whole
        // pose of that moment is the only way to show Customize+ (it may have changed the animation's pose itself).
        var shape = used.Any(u => !Near(u.Anim, u.Live)) ? FaceShape.CustomizePlus
                  : pose.CustomizePlus && used.Any(u => !Near(u.Bind, u.Live)) ? FaceShape.Live
                  : FaceShape.AsModelled;
        if (shape == FaceShape.AsModelled)
            return (result, shape);
        // A bone that would move too far, grow or shrink too much or turn too much is left as it is made: a value
        // read wrong (or a bone the game drives some other way) must not tear the face apart. Customize+'s change
        // alone first, then the whole pose of that moment.
        var rejected = new List<string>();
        foreach (var (name, rest, anim, live) in used)
        {
            Matrix4x4.Invert(rest, out var restInv);
            var candidates = new List<Matrix4x4>();
            if (shape == FaceShape.CustomizePlus && Matrix4x4.Invert(anim, out var animInv))
                candidates.Add(live * animInv * rest); // the change in the bone's own frame, put on the rest pose
            candidates.Add(live);
            var chosen = candidates.Select(t => (Ok: Plausible(t * restInv, out var why), Why: why, T: t)).ToList();
            if (chosen.FirstOrDefault(c => c.Ok) is { Ok: true } good)
                result[name] = headInv * restInv * good.T * head;
            else
            {
                rejected.Add(name);
                details?.Add($"  bone {name} left as modelled: {string.Join("; ", chosen.Select(c => c.Why))}");
            }
        }
        // Most bones wrong: the pose was not read right, so none of it is used.
        if (rejected.Count * 2 > used.Count)
        {
            details?.Add($"  {rejected.Count} of {used.Count} bones could not be used: the face is shown as modelled");
            return (new Dictionary<string, Matrix4x4>(StringComparer.OrdinalIgnoreCase), FaceShape.AsModelled);
        }
        return (result, shape);
    }

    /// <summary>The most a bone may move (metres), grow or shrink (times) and turn (radians) and still be used.</summary>
    public const float MaxMove = 0.05f, MaxScale = 2f, MaxTurn = 1.05f;

    /// <summary>Whether a bone's change (in its own frame) is one Customize+ or a face could make.</summary>
    private static bool Plausible(Matrix4x4 change, out string why)
    {
        why = string.Empty;
        if (!float.IsFinite(change.M11 + change.M12 + change.M13 + change.M21 + change.M22 + change.M23 + change.M31 + change.M32 + change.M33 + change.M41 + change.M42 + change.M43))
        {
            why = "not a number";
            return false;
        }
        if (!Matrix4x4.Decompose(change, out var scale, out var rotation, out var translation))
        {
            why = "not a transform";
            return false;
        }
        var turn = 2 * MathF.Acos(Math.Clamp(MathF.Abs(rotation.W), 0f, 1f));
        var size = MathF.Max(MathF.Max(MathF.Abs(scale.X), MathF.Abs(scale.Y)), MathF.Abs(scale.Z));
        var small = MathF.Min(MathF.Min(MathF.Abs(scale.X), MathF.Abs(scale.Y)), MathF.Abs(scale.Z));
        why = $"move {translation.Length():0.###} m, scale {small:0.##}–{size:0.##}, turn {turn * 180 / MathF.PI:0}°";
        return translation.Length() <= MaxMove && size <= MaxScale && small >= 1 / MaxScale && turn <= MaxTurn;
    }

    /// <summary>The surface moved by <paramref name="skinning"/> (see <see cref="Solve"/>); itself when nothing moves it.</summary>
    public static BakeSurface Apply(BakeSurface surface, VertexSkin? skin, IReadOnlyDictionary<string, Matrix4x4> skinning)
    {
        if (skin == null || skinning.Count == 0)
            return surface;
        var count = surface.Positions.Length;
        if (skin.Indices.Length < count * skin.Influences || skin.Weights.Length < count * skin.Influences)
            return surface;
        var bones = new Matrix4x4?[skin.Bones.Length];
        var normalBones = new Matrix4x4[skin.Bones.Length];
        var moved = false;
        for (var b = 0; b < skin.Bones.Length; b++)
            if (skinning.TryGetValue(skin.Bones[b], out var m))
            {
                bones[b] = m;
                normalBones[b] = Matrix4x4.Invert(m, out var inv) ? Matrix4x4.Transpose(inv) : m;
                moved = true;
            }
        if (!moved)
            return surface;
        var pos = new Vector3[count];
        var nrm = new Vector3[count];
        for (var v = 0; v < count; v++)
        {
            Vector3 p = Vector3.Zero, n = Vector3.Zero;
            var total = 0f;
            for (var k = 0; k < skin.Influences; k++)
            {
                var w = skin.Weights[v * skin.Influences + k];
                if (w <= 0)
                    continue;
                var bi = skin.Indices[v * skin.Influences + k];
                total += w;
                if (bi < bones.Length && bones[bi] is { } m)
                {
                    p += Vector3.Transform(surface.Positions[v], m) * w;
                    n += Vector3.TransformNormal(surface.Normals[v], normalBones[bi]) * w;
                }
                else
                {
                    p += surface.Positions[v] * w;
                    n += surface.Normals[v] * w;
                }
            }
            if (total <= 0)
            {
                pos[v] = surface.Positions[v];
                nrm[v] = surface.Normals[v];
                continue;
            }
            pos[v] = p / total;
            nrm[v] = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : surface.Normals[v];
        }
        return new BakeSurface { Positions = pos, Normals = nrm, Uvs = surface.Uvs, Indices = surface.Indices, Skin = skin, Uvs2 = surface.Uvs2 };
    }

    private static Partial Build(PosePartial p)
    {
        var n = p.Bones.Count;
        var rest = new Matrix4x4[n];
        var anim = new Matrix4x4[n];
        var live = new Matrix4x4[n];
        // Parents first, in whatever order the skeleton lists its bones (a loop or a bad index makes a root).
        var done = new bool[n];
        void Compose(int i, int depth)
        {
            if (done[i])
                return;
            var b = p.Bones[i];
            var parent = b.Parent >= 0 && b.Parent < n && b.Parent != i && depth < n ? b.Parent : -1;
            if (parent >= 0)
                Compose(parent, depth + 1);
            rest[i] = parent < 0 ? b.Reference.Matrix : b.Reference.Matrix * rest[parent];
            anim[i] = parent < 0 ? b.Local.Matrix : b.Local.Matrix * anim[parent];
            done[i] = true;
        }
        for (var i = 0; i < n; i++)
            Compose(i, 0);
        // Customize+ writes the pose in the character's space; without it, that space is the animation's.
        for (var i = 0; i < n; i++)
            live[i] = p.Bones[i].Model?.Matrix ?? anim[i];
        return new Partial { Source = p, Rest = rest, Anim = anim, Live = live,
                             HeadIndex = p.Bones.FindIndex(b => string.Equals(b.Name, Head, StringComparison.OrdinalIgnoreCase)) };
    }

    /// <summary>A bone relative to the head's position and rotation (its scale stays with the bone).</summary>
    private static Matrix4x4 Relative(Matrix4x4[] pose, int bone, int head)
    {
        Matrix4x4.Invert(Rigid(pose[head]), out var inv);
        return pose[bone] * inv;
    }

    /// <summary>The average scale of a transform's axes.</summary>
    private static float Size(Matrix4x4 m) =>
        (new Vector3(m.M11, m.M12, m.M13).Length() + new Vector3(m.M21, m.M22, m.M23).Length() + new Vector3(m.M31, m.M32, m.M33).Length()) / 3;

    /// <summary>Only the position and rotation of a transform.</summary>
    public static Matrix4x4 Rigid(Matrix4x4 m)
    {
        if (!Matrix4x4.Decompose(m, out _, out var rotation, out var translation))
            return Matrix4x4.CreateTranslation(m.Translation);
        return Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
    }

    private static bool Near(Matrix4x4 a, Matrix4x4 b)
    {
        var d = a - b;
        return MathF.Abs(d.M11) + MathF.Abs(d.M12) + MathF.Abs(d.M13) + MathF.Abs(d.M21) + MathF.Abs(d.M22) + MathF.Abs(d.M23) +
               MathF.Abs(d.M31) + MathF.Abs(d.M32) + MathF.Abs(d.M33) + MathF.Abs(d.M41) + MathF.Abs(d.M42) + MathF.Abs(d.M43) < Tolerance * 4;
    }
}
