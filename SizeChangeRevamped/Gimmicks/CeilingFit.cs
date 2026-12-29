using System;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;

namespace SizeChange.Gimmicks;

/// <summary>
/// Caps the drawn size to the head room around the local player. The true size is never touched,
/// so growth and shrinking carry on underneath and show again once there is room.
/// </summary>
internal sealed class CeilingFit
{
    private const float Epsilon = 0.0001f;
    // The head bone sits at the jaw. This reaches the top of the head.
    private const float HeadTop = 1.15f;
    // Rays start here, above tables and railings. Spaces lower than this are ignored.
    private const float ProbeHeight = 1f;
    private const float BodyRadius = 0.2f;
    private const float MaxBodyRadius = 1.5f;
    private const float LookAheadSeconds = 0.35f;
    private const float MaxWalkSpeed = 25f;
    private const long ScanMs = 50;
    private const long RegrowDelayMs = 400;
    // The sliders set how long the change takes. The blend closes most of the gap in about a third of that.
    private const float Settle = 3f;

    private readonly Plugin plugin;
    private float held = float.PositiveInfinity;
    private long heldAt;
    private float current;
    private long scannedAt;
    private Vector3 lastPosition;
    private bool hasPosition;
    private bool failed;

    public CeilingFit(Plugin plugin)
    {
        this.plugin = plugin;
    }

    /// <summary>True while the drawn size is being held below the true size.</summary>
    public bool Active { get; private set; }

    /// <summary>Lowest ceiling above the feet in the last scan, or 0 when there was room.</summary>
    public float Clearance { get; private set; }

    public void Reset()
    {
        Active = false;
        held = float.PositiveInfinity;
        Clearance = 0f;
        hasPosition = false;
        scannedAt = 0;
    }

    /// <summary>Returns the size to draw. heightAtOne is the head bone height at size 1 in the current pose.</summary>
    public float Apply(Vector3 feet, float trueScale, float heightAtOne, double delta)
    {
        Scan(feet, trueScale, heightAtOne * HeadTop);

        var goal = MathF.Min(held, trueScale);
        if (!Active)
        {
            if (goal >= trueScale - Epsilon)
                return trueScale;
            Active = true;
            current = trueScale;
        }

        var seconds = MathF.Max(0.01f, goal < current ? plugin.Configuration.CeilingFitShrink : plugin.Configuration.CeilingFitGrow) / Settle;
        current += (goal - current) * (1f - MathF.Exp(-(float)delta / seconds));
        if (goal >= trueScale - Epsilon && current >= trueScale * 0.995f)
        {
            Active = false;
            return trueScale;
        }
        return MathF.Min(current, trueScale);
    }

    private void Scan(Vector3 feet, float trueScale, float heightAtOne)
    {
        if (!plugin.Configuration.CeilingFit || failed || Unsupported())
        {
            held = float.PositiveInfinity;
            Clearance = 0f;
            hasPosition = false;
            return;
        }
        // Keep the size already in use while a scene or pose is on screen.
        if (Plugin.ClientState.IsGPosing || Plugin.Condition[ConditionFlag.OccupiedInCutSceneEvent] || Plugin.Condition[ConditionFlag.WatchingCutscene] || Plugin.Condition[ConditionFlag.WatchingCutscene78])
            return;
        var now = Environment.TickCount64;
        var elapsed = now - scannedAt;
        if (elapsed < ScanMs)
            return;
        scannedAt = now;

        var step = Vector3.Zero;
        if (hasPosition)
        {
            var moved = feet - lastPosition;
            moved.Y = 0f;
            var velocity = moved / (elapsed / 1000f);
            if (velocity.Length() <= MaxWalkSpeed)
                step = velocity * LookAheadSeconds;
        }
        lastPosition = feet;
        hasPosition = true;

        var wanted = float.PositiveInfinity;
        Clearance = 0f;
        if (heightAtOne > Epsilon)
        {
            var room = 1f + plugin.Configuration.CeilingFitRoom / 100f;
            var needed = heightAtOne * trueScale * room;
            if (needed > ProbeHeight)
            {
                float lowest;
                try
                {
                    lowest = LowestCeiling(feet, step, trueScale, needed);
                }
                catch (Exception ex)
                {
                    failed = true;
                    Plugin.Logger.Warning(ex, "Ceiling checks are unavailable");
                    return;
                }
                if (lowest < needed)
                {
                    Clearance = lowest;
                    wanted = lowest / (heightAtOne * room);
                }
            }
        }

        if (wanted <= held + Epsilon)
        {
            held = wanted;
            heldAt = now;
        }
        else if (now - heldAt >= RegrowDelayMs)
        {
            held = wanted;
        }
    }

    // The body's width always comes from the true size, so shrinking cannot clear the ceiling and bounce back.
    private static float LowestCeiling(Vector3 feet, Vector3 step, float trueScale, float needed)
    {
        var origin = feet + new Vector3(0f, ProbeHeight, 0f);
        var radius = MathF.Min(BodyRadius * trueScale, MaxBodyRadius);
        var lowest = Above(origin, needed);
        lowest = MathF.Min(lowest, Around(origin, new Vector3(radius, 0f, 0f), needed));
        lowest = MathF.Min(lowest, Around(origin, new Vector3(-radius, 0f, 0f), needed));
        lowest = MathF.Min(lowest, Around(origin, new Vector3(0f, 0f, radius), needed));
        lowest = MathF.Min(lowest, Around(origin, new Vector3(0f, 0f, -radius), needed));
        if (step.Length() > 0.05f)
        {
            var reach = step + (Vector3.Normalize(step) * radius);
            lowest = MathF.Min(lowest, Around(origin, reach * 0.5f, needed));
            lowest = MathF.Min(lowest, Around(origin, reach, needed));
        }
        return lowest;
    }

    // A point behind a wall is not somewhere the player can go, so it does not count.
    private static float Around(Vector3 origin, Vector3 offset, float needed)
    {
        var distance = offset.Length();
        if (distance <= Epsilon || BGCollisionModule.RaycastMaterialFilter(origin, offset / distance, out _, distance))
            return float.PositiveInfinity;
        return Above(origin + offset, needed);
    }

    private static float Above(Vector3 origin, float needed)
        => BGCollisionModule.RaycastMaterialFilter(origin, Vector3.UnitY, out var hit, needed - ProbeHeight)
            ? ProbeHeight + hit.Distance
            : float.PositiveInfinity;

    private static bool Unsupported()
        => Plugin.Condition[ConditionFlag.Mounted]
            || Plugin.Condition[ConditionFlag.InFlight]
            || Plugin.Condition[ConditionFlag.Swimming]
            || Plugin.Condition[ConditionFlag.Diving]
            || Plugin.Condition[ConditionFlag.BetweenAreas]
            || Plugin.Condition[ConditionFlag.BetweenAreas51];
}
