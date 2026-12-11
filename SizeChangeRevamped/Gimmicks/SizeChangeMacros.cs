using System;

namespace SizeChange.Gimmicks;

internal sealed class SizeChangeMacros
{
    private const float Epsilon = 0.0001f;
    private const double StillSeconds = 1;

    private readonly Plugin plugin;
    private bool haveLast;
    private float last;
    private float origin;
    private int direction;
    private bool moving;
    private double stillFor;

    public SizeChangeMacros(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Reset()
    {
        haveLast = false;
        moving = false;
        direction = 0;
        stillFor = 0;
    }

    public void Tick(double delta)
    {
        if (!plugin.Configuration.AutoMacroEnabled)
        {
            Reset();
            return;
        }
        if (Plugin.ObjectTable.LocalPlayer == null)
        {
            Reset();
            return;
        }
        if (delta < 0)
            delta = 0;

        var size = plugin.Director.Current;
        if (!haveLast)
        {
            last = size;
            haveLast = true;
            return;
        }

        var change = size - last;
        if (MathF.Abs(change) <= Epsilon)
        {
            if (!moving)
                return;
            stillFor += delta;
            if (stillFor >= StillSeconds)
                Finish(size);
            return;
        }

        var dir = change > 0f ? 1 : -1;
        if (moving && dir != direction)
        {
            Finish(last);
            origin = last;
            direction = dir;
            moving = true;
        }
        else if (!moving)
        {
            origin = last;
            direction = dir;
            moving = true;
        }

        last = size;
        stillFor = 0;
    }

    private void Finish(float end)
    {
        var start = origin;
        var dir = direction;
        moving = false;
        direction = 0;
        stillFor = 0;
        last = end;
        if (start <= Epsilon || end <= Epsilon || dir == 0)
            return;

        var percent = dir > 0
            ? (end / start - 1f) * 100f
            : (1f - end / start) * 100f;
        if (percent <= 0.01f)
            return;

        var wanted = dir > 0 ? SizeMacroDirection.Grow : SizeMacroDirection.Shrink;
        var tiers = plugin.Configuration.SizeMacros;
        if (tiers == null)
            return;
        SizeMacroTier? best = null;
        foreach (var tier in tiers)
        {
            if (tier?.Action == null || tier.Direction != wanted || percent + 0.0001f < tier.MinPercent)
                continue;
            if (best == null || tier.MinPercent > best.MinPercent)
                best = tier;
        }
        if (best != null)
            plugin.Macros.Play(best.Action);
    }
}
