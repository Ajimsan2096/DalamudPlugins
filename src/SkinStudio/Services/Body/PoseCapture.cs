using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using SkinStudio.Core;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace SkinStudio.Services;

internal static unsafe class PoseCapture
{
    public const string CustomizePlusName = "CustomizePlus";

    public static bool CustomizePlusLoaded() =>
        Plugin.PluginInterface.InstalledPlugins.Any(p => string.Equals(p.InternalName, CustomizePlusName, StringComparison.OrdinalIgnoreCase) && p.IsLoaded);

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
            DiagLog.Warning(ex, "Body Studio: could not read the pose");
            details?.Add($"Pose: {ex.Message}");
            return null;
        }
    }

    public static (CharacterColors? Colors, string? FacePaint) CaptureLook(List<string>? details)
    {
        try
        {
            var player = Plugin.ObjectTable.LocalPlayer;
            if (player == null || player.Address == nint.Zero)
                return (null, null);
            var draw = ((GameObjectStruct*)player.Address)->DrawObject;
            if (draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase
                || ((CharacterBase*)draw)->GetModelType() != CharacterBase.ModelType.Human)
                return (null, null);
            var human = (Human*)draw;
            if (human->CustomizeParameterCBuffer == null)
                return (null, null);
            var p = human->CustomizeParameterCBuffer->TryGetBuffer<FFXIVClientStructs.FFXIV.Shader.CustomizeParameter>();
            if (p.Length == 0)
                return (null, null);
            var c = p[0];
            var paint = Vector4.Zero;
            if (human->DecalColorCBuffer != null && human->DecalColorCBuffer->TryGetBuffer<Vector4>() is { Length: > 0 } dc)
                paint = dc[0];
            string? decal = null;
            var handle = human->Decal;
            if (handle != null && handle->ResourceHandle.LoadState <= 7)
            {
                var name = System.Text.Encoding.UTF8.GetString(handle->ResourceHandle.FileName.AsSpan());
                decal = name.Length > 0 ? name : null;
            }
            var colors = new CharacterColors
            {
                Skin = Rgb(c.SkinColor), Lips = Rgb(c.LipColor), LipOpacity = human->Customize.Lipstick ? c.LipColor.W : 0f,
                Hair = c.MainColor, Highlight = c.MeshColor, Highlights = human->Customize.Highlights,
                LeftEye = Rgb(c.LeftColor), RightEye = Rgb(c.RightColor), Feature = c.OptionColor,
                FacePaint = paint, FacePaintId = human->Customize.FacePaint & 0x7F, FacePaintScaleU = c.LeftColor.W != 0 ? c.LeftColor.W : 1f, FacePaintOffsetU = c.RightColor.W,
            };
            details?.Add($"Colours: {colors}; face paint file {decal ?? "none"}");
            return (colors, decal);
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: could not read the colours");
            details?.Add($"Colours: {ex.Message}");
            return (null, null);
        }
    }

    private const int FaceSlot = 11, FacialFeatures = 12;

    /// <summary>Which optional pieces of the face the game is drawing (null: could not be read, all are shown).</summary>
    public static FaceExtras? CaptureExtras(List<string>? details)
    {
        try
        {
            var player = Plugin.ObjectTable.LocalPlayer;
            if (player == null || player.Address == nint.Zero)
                return null;
            var draw = ((GameObjectStruct*)player.Address)->DrawObject;
            if (draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase
                || ((CharacterBase*)draw)->GetModelType() != CharacterBase.ModelType.Human)
                return null;
            var human = (Human*)draw;
            var live = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            var body = (CharacterBase*)draw;
            var model = body->Models != null && body->SlotCount > FaceSlot ? body->Models[FaceSlot] : null;
            if (model != null && model->ModelResourceHandle != null)
                foreach (var (name, index) in model->ModelResourceHandle->Attributes)
                    if (index is >= 0 and < 32)
                        live[name.ToString()] = (model->EnabledAttributeIndexMask >> index & 1) != 0;
            var extras = new FaceExtras { Live = live, Features = human->Customize[FacialFeatures] };
            details?.Add($"Face pieces: features {Convert.ToString(extras.Features, 2).PadLeft(8, '0')}; in the game's model {(live.Count == 0 ? "none" : string.Join(", ", live.Select(a => a.Key + (a.Value ? " on" : " off"))))}");
            return extras;
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: could not read the face's optional pieces");
            details?.Add($"Face pieces: {ex.Message}");
            return null;
        }
    }

    private static Vector3 Rgb(Vector4 v) => new(v.X, v.Y, v.Z);

    private static BoneTransform Of(hkQsTransformf t) => new(
        new Vector3(t.Translation.X, t.Translation.Y, t.Translation.Z),
        new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W),
        new Vector3(t.Scale.X, t.Scale.Y, t.Scale.Z));
}
