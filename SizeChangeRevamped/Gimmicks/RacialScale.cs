using System;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using CharacterBase = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase;

namespace SizeChange.Gimmicks;

// The racial (RSP) scale sits beside the draw scale on human models. CharacterBase.Scale is the size
// this plugin writes; this value is the body's own scale, race and height slider included.
internal static unsafe class RacialScale
{
    private const float Epsilon = 0.0001f;

    [StructLayout(LayoutKind.Explicit, Size = 0x2A8)]
    private struct HumanScales
    {
        [FieldOffset(0x2A4)] public float ModelScale;
    }

    // Vanilla human.cmp body-size endpoints. Index is race, then clan (Hyur Highlander is the second row).
    // Male min, male max, female min, female max. The height slider lerps these.
    private static ReadOnlySpan<float> VanillaScales =>
    [
        0.96f, 1.04f, 0.96f, 1.04f,
        1.056f, 1.144f, 1.056f, 1.144f,
        0.961f, 1.039f, 0.961f, 1.039f,
        0.961f, 1.039f, 0.961f, 1.039f,
        0.945f, 1.055f, 0.945f, 1.055f,
        0.945f, 1.055f, 0.945f, 1.055f,
        0.91f, 0.99f, 0.96f, 1.04f,
        0.91f, 0.99f, 0.96f, 1.04f,
        0.962f, 1.038f, 1f, 1.16f,
        0.962f, 1.038f, 1f, 1.16f,
        1.16f, 1.24f, 0.93f, 1.01f,
        1.16f, 1.24f, 0.93f, 1.01f,
        0.892f, 0.968f, 0.986f, 1.066f,
        0.892f, 0.968f, 0.986f, 1.066f,
        0.984f, 1.066f, 1.111f, 1.189f,
        0.984f, 1.066f, 1.111f, 1.189f,
    ];

    public static float Read(CharacterBase* draw)
    {
        if (draw == null || draw->GetModelType() != CharacterBase.ModelType.Human)
            return 1f;
        var value = ((HumanScales*)draw)->ModelScale;
        return float.IsFinite(value) && value > Epsilon ? value : 1f;
    }

    public static float Skeleton(CharacterBase* draw)
    {
        if (draw == null || draw->Skeleton == null)
            return 0f;
        return draw->Skeleton->Transform.Scale.Y;
    }

    // Only the edited part of the racial scale. The race and height slider are already in the game's own framing.
    public static float Edit(Character* actor, CharacterBase* draw)
    {
        if (actor == null)
            return 1f;
        var vanilla = Vanilla(actor);
        if (vanilla <= Epsilon)
            return 1f;
        var edit = Read(draw) / vanilla;
        if (!float.IsFinite(edit) || MathF.Abs(edit - 1f) <= 0.001f)
            return 1f;
        return edit;
    }

    private static float Vanilla(Character* actor)
    {
        var customize = actor->DrawData.CustomizeData;
        byte race = customize.Race;
        byte tribe = customize.Tribe;
        byte sex = customize.Sex;
        byte height = customize.Height;
        if (race is < 1 or > 8 || height > 100)
            return 0f;
        var clan = tribe >= 1 ? (tribe - 1) % 2 : 0;
        var index = ((race - 1) * 2 + clan) * 4 + (sex == 1 ? 2 : 0);
        var min = VanillaScales[index];
        var max = VanillaScales[index + 1];
        return min + (max - min) * (height / 100f);
    }
}
