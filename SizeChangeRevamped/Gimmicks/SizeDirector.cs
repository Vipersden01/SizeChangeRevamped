using System;

namespace SizeChange.Gimmicks;

internal sealed class SizeDirector
{
    private readonly Plugin plugin;
    private float? preDuty;
    private float debtAtDuty;
    private float theftTotal;

    public SizeDirector(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public bool HasPreDuty => preDuty.HasValue;

    public float Current => plugin.CurrentChosenScale();

    public void RememberPreDuty()
    {
        var buffed = plugin.OverAspected.Applied;
        preDuty = buffed > 0.0001f ? Current / buffed : Current;
        theftTotal = 0f;
    }

    public void ClearPreDuty()
    {
        preDuty = null;
        theftTotal = 0f;
    }

    public bool RestorePreDuty()
    {
        if (preDuty is not float scale)
            return false;
        SetScale(scale + theftTotal);
        plugin.OverAspected.OnSizeReset();
        preDuty = null;
        theftTotal = 0f;
        return true;
    }

    /// <summary>
    /// Moves the local size by an absolute amount and returns the amount Limit size actually allowed.
    /// A positive amount grows. While a pre-duty size is saved, the applied amount is kept so a restore includes it.
    /// </summary>
    public float ApplyTheft(float signedAmount)
    {
        if (float.IsNaN(signedAmount) || float.IsInfinity(signedAmount))
            return 0f;
        var before = Current;
        SetScale(before + signedAmount);
        var applied = Current - before;
        if (preDuty.HasValue)
            theftTotal += applied;
        return applied;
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
