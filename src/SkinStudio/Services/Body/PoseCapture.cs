using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using SkinStudio.Core;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace SkinStudio.Services;

/// <summary>
/// Reads your character's skeleton as it is this frame (framework thread only): each part's bones, their rest pose,
/// the animation's pose and the pose after plugins such as Customize+ changed it. Nothing is written.
/// </summary>
internal static unsafe class PoseCapture
{
    public const string CustomizePlusName = "CustomizePlus";

    /// <summary>Customize+ is installed and loaded.</summary>
    public static bool CustomizePlusLoaded() =>
        Plugin.PluginInterface.InstalledPlugins.Any(p => string.Equals(p.InternalName, CustomizePlusName, StringComparison.OrdinalIgnoreCase) && p.IsLoaded);

    /// <summary>Your character's skeleton now; null when it can't be read (not drawn, loading…).</summary>
    public static CharacterPose? Capture(List<string>? details)
    {
        try
        {
            var player = Plugin.ObjectTable.LocalPlayer;
            if (player == null || player.Address == nint.Zero)
                return null;
            var go = (GameObjectStruct*)player.Address;
            var draw = go->DrawObject;
            if (draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase)
                return null;
            var skeleton = ((CharacterBase*)draw)->Skeleton;
            if (skeleton == null || skeleton->PartialSkeletons == null)
                return null;
            var partials = new List<PosePartial>();
            for (var i = 0; i < skeleton->PartialSkeletonCount; i++)
            {
                var pose = skeleton->PartialSkeletons[i].GetHavokPose(0);
                if (pose == null || pose->Skeleton == null)
                    continue;
                var hk = pose->Skeleton;
                var count = hk->Bones.Length;
                if (count <= 0 || hk->ParentIndices.Length < count || hk->ReferencePose.Length < count || pose->LocalPose.Length < count)
                    continue;
                // The pose in the character's space is only up to date when the game says so.
                var model = pose->ModelInSync != 0 && pose->ModelPose.Length >= count;
                var bones = new List<PoseBone>(count);
                for (var b = 0; b < count; b++)
                    bones.Add(new PoseBone(hk->Bones[b].Name.String ?? string.Empty, hk->ParentIndices[b],
                                           Of(hk->ReferencePose[b]), Of(pose->LocalPose[b]), model ? Of(pose->ModelPose[b]) : null));
                partials.Add(new PosePartial(hk->Name.String ?? $"#{i}", bones));
            }
            details?.Add($"Pose: {string.Join(", ", partials.Select(p => $"{p.Name} ({p.Bones.Count} bones)"))}");
            return partials.Count == 0 ? null : new CharacterPose { Partials = partials, CustomizePlus = CustomizePlusLoaded() };
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Skin Studio: could not read the pose");
            details?.Add($"Pose: {ex.Message}");
            return null;
        }
    }

    private static BoneTransform Of(hkQsTransformf t) => new(
        new Vector3(t.Translation.X, t.Translation.Y, t.Translation.Z),
        new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W),
        new Vector3(t.Scale.X, t.Scale.Y, t.Scale.Z));
}
