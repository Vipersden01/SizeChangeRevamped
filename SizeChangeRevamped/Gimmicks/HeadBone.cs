using System;
using System.Numerics;
using CharacterBase = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase;

namespace SizeChange.Gimmicks;

internal static unsafe class HeadBone
{
    private const string Name = "j_kao";

    public static float ReadRest(CharacterBase* draw)
    {
        if (draw == null)
            return 0f;
        var skeleton = draw->Skeleton;
        if (skeleton == null || skeleton->PartialSkeletonCount == 0 || skeleton->PartialSkeletons == null)
            return 0f;
        var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        if (pose == null || pose->Skeleton == null)
            return 0f;
        var havok = pose->Skeleton;
        var count = havok->Bones.Length;
        if (count <= 0 || havok->ParentIndices.Length < count || havok->ReferencePose.Length < count)
            return 0f;

        var head = -1;
        for (var i = 0; i < count; i++)
        {
            if (havok->Bones[i].Name.String == Name)
            {
                head = i;
                break;
            }
        }
        if (head < 0)
            return 0f;

        Span<int> chain = stackalloc int[64];
        var depth = 0;
        for (var bone = head; bone >= 0 && depth < chain.Length; bone = havok->ParentIndices[bone])
            chain[depth++] = bone;

        var position = Vector3.Zero;
        var rotation = Quaternion.Identity;
        var scale = Vector3.One;
        for (var i = depth - 1; i >= 0; i--)
        {
            var local = havok->ReferencePose[chain[i]];
            var localPosition = new Vector3(local.Translation.X, local.Translation.Y, local.Translation.Z);
            var localRotation = new Quaternion(local.Rotation.X, local.Rotation.Y, local.Rotation.Z, local.Rotation.W);
            var localScale = new Vector3(local.Scale.X, local.Scale.Y, local.Scale.Z);
            position += Vector3.Transform(localPosition * scale, rotation);
            rotation = Quaternion.Normalize(rotation * localRotation);
            scale *= localScale;
        }
        return position.Y;
    }
}
