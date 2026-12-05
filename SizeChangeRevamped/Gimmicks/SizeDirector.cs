using System;

namespace SizeChange.Gimmicks;

internal sealed class SizeDirector
{
    private readonly Plugin plugin;
    private float? preDuty;
    private float debtAtDuty;

    public SizeDirector(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public bool HasPreDuty => preDuty.HasValue;

    public float Current => plugin.CurrentChosenScale();

    public void RememberPreDuty() => preDuty = Current;

    public void ClearPreDuty() => preDuty = null;

    public bool RestorePreDuty()
    {
        if (preDuty is not float scale)
            return false;
        SetScale(scale);
        preDuty = null;
        return true;
    }

    public void RememberDebt(float debt) => debtAtDuty = debt;

    public float DebtAtDuty => debtAtDuty;

    public void Nudge(float factor, string source)
    {
        if (factor <= 0f || float.IsNaN(factor) || float.IsInfinity(factor))
            return;
        var scale = Clamp(Current * factor);
        if (source is "siphon" or "siphon-reset")
            Plugin.Logger.Debug("Size {Source} x{Factor} -> {Scale}", source, factor, scale);
        plugin.ApplyGimmickScale(scale);
    }

    public void SetScale(float scale)
    {
        plugin.ApplyGimmickScale(Clamp(scale));
    }

    public float Clamp(float scale)
    {
        if (float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0.0001f)
            scale = 0.0002f;
        var configuration = plugin.Configuration;
        if (!configuration.SizeLimitEnabled)
            return scale;
        var min = configuration.SizeLimitMin;
        var max = configuration.SizeLimitMax;
        if (max < min)
            (min, max) = (max, min);
        return Math.Clamp(scale, min, max);
    }
}
