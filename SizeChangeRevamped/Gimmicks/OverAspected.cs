using System;
using Lumina.Excel.Sheets;

namespace SizeChange.Gimmicks;

internal sealed class OverAspected
{
    private const float ScanInterval = 0.25f;
    private const float MaxBuffSeconds = 300f;
    private const float MinFactor = 0.1f;
    private const byte Beneficial = 1;
    private const uint VulnerabilityUp = 638;

    private readonly Plugin plugin;
    private float sinceScan;
    private float applied = 1f;
    private float lastTarget = 1f;
    private string? vulnName;

    public OverAspected(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public float Applied => applied;

    public void Tick(double deltaSeconds)
    {
        var configuration = plugin.Configuration;
        if (!configuration.OverAspected || Plugin.ClientState.IsPvP)
        {
            Reset();
            return;
        }

        sinceScan += (float)deltaSeconds;
        if (sinceScan < ScanInterval)
            return;
        sinceScan = 0f;

        var player = Plugin.ObjectTable.LocalPlayer;
        if (player == null)
            return;

        var buffs = 0;
        var vulnStacks = 0;
        var countVuln = configuration.OverAspectedVuln;
        var vuln = countVuln ? VulnName() : null;
        foreach (var status in player.StatusList)
        {
            if (status == null || status.StatusId == 0 || !status.GameData.IsValid)
                continue;
            var row = status.GameData.Value;
            if (row.StatusCategory == Beneficial)
            {
                if (status.RemainingTime > 0f && status.RemainingTime <= MaxBuffSeconds)
                    buffs++;
                continue;
            }
            if (vuln != null && row.Name.ExtractText() == vuln)
                vulnStacks += row.MaxStacks > 0 ? Math.Max(1, (int)status.Param) : 1;
        }

        var maxBuffs = Math.Max(0, configuration.OverAspectedMaxBuffs);
        if (buffs > maxBuffs)
            buffs = maxBuffs;
        var grow = Math.Max(0f, configuration.OverAspectedPercent) / 100f;
        var shrink = countVuln ? Math.Max(0f, configuration.OverAspectedVulnPercent) / 100f : 0f;
        var target = Math.Max(MinFactor, 1f + (grow * buffs) - (shrink * vulnStacks));
        MoveTo(target);
    }

    /// <summary>Undoes the current multiplier so you are back at your normal size.</summary>
    public void Reset()
    {
        sinceScan = 0f;
        MoveTo(1f);
    }

    /// <summary>Forgets the multiplier without changing size, after something else set the size outright.</summary>
    public void OnSizeReset()
    {
        applied = 1f;
        lastTarget = 1f;
    }

    private void MoveTo(float target)
    {
        if (MathF.Abs(target - lastTarget) < 0.0001f)
            return;
        lastTarget = target;
        if (MathF.Abs(target - applied) < 0.0001f)
            return;
        var before = plugin.Director.Current;
        plugin.Director.Nudge(target / applied, "over-aspected");
        var after = plugin.Director.Current;
        if (before > 0.0001f)
            applied *= after / before;
        if (target == 1f)
            applied = 1f;
    }

    private string? VulnName()
    {
        if (vulnName != null)
            return vulnName;
        try
        {
            var sheet = Plugin.Data.GetExcelSheet<Status>();
            if (sheet.TryGetRow(VulnerabilityUp, out var row))
                vulnName = row.Name.ExtractText();
        }
        catch (Exception ex)
        {
            Plugin.Logger.Debug(ex, "Over-aspected could not read Vulnerability Up");
        }
        return string.IsNullOrEmpty(vulnName) ? null : vulnName;
    }
}
