using Dalamud.Configuration;
using System;
using System.Collections.Generic;

namespace SizeChange;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 2;
    
    // if true will shrink or grow any player
    public bool AlterAnyone { get; set; } = false;
    // the speed at which the model scales, higher is faster
    public float Speed { get; set; } = 0.01f;
    public bool ScaleAnimationSpeed { get; set; } = true;
    public bool AnimationSpeedPastScale { get; set; } = false;
    public float AnimationSpeedPast { get; set; } = 2f;
    public bool AnimationSpeedPastEnable { get; set; } = false;
    // the minimum size of the model
    public float MinScaleMultiplier { get; set; } = 0.1f;
    public float MaxScaleMultiplier { get; set; } = 1.0f;
    public bool OnlyActiveInCombat { get; set; } = false;
    public bool Enable { get; set; } = true;
    public bool GrowFromDamage { get; set; } = false;
    public bool Sync { get; set; } = false;
    public string SyncApiBase { get; set; } = "https://sizechange.stream";
#if DEBUG
    public bool UseLocalSync { get; set; } = false;
#endif
    public string LastSeenChangelog { get; set; } = "";
    public Dictionary<string, string> KnownCharacters { get; set; } = new();
    public Dictionary<string, string> PairNotes { get; set; } = new();

    public bool SizeLimitEnabled { get; set; } = false;
    public float SizeLimitMin { get; set; } = 0.1f;
    public float SizeLimitMax { get; set; } = 10f;

    public bool AetherSiphon { get; set; } = false;
    public float AetherSiphonKillPercent { get; set; } = 0.5f;
    public float AetherSiphonBossPercent { get; set; } = 5f;
    public bool AetherSiphonDutyOnly { get; set; } = false;
    public bool AetherSiphonRequireTarget { get; set; } = false;
    public int AetherSiphonFade { get; set; } = 0;
    public float AetherSiphonFadeSeconds { get; set; } = 60f;

    public bool OverAspected { get; set; } = false;
    public float OverAspectedPercent { get; set; } = 2f;
    public int OverAspectedMaxBuffs { get; set; } = 10;
    public bool OverAspectedVuln { get; set; } = false;
    public float OverAspectedVulnPercent { get; set; } = 5f;

    public bool DutyReward { get; set; } = false;
    public bool DutyRewardShrink { get; set; } = false;
    public float DutyRewardPercent { get; set; } = 5f;

    public bool QuestXp { get; set; } = false;
    public bool QuestXpShrink { get; set; } = false;
    public float XpPercentPerLevel { get; set; } = 10f;
    public bool QuestPercentEnabled { get; set; } = true;
    public float QuestPercent { get; set; } = 2f;

    public bool CeilingFit { get; set; } = false;
    public float CeilingFitRoom { get; set; } = 5f;
    public float CeilingFitShrink { get; set; } = 0.4f;
    public float CeilingFitGrow { get; set; } = 0.5f;

    public bool CameraFollow { get; set; } = false;
    public float CameraMaxZoomScale { get; set; } = 10f;
    public float CameraHeightOffset { get; set; } = 0f;
    public bool CameraScaleHeight { get; set; } = true;

    public bool Curses { get; set; } = false;
    public int CurseAssignment { get; set; } = 0;
    public int CurseChosen { get; set; } = 0;
    public float CurseRate { get; set; } = 15f;
    public float CurseRateMin { get; set; } = 2f;
    public float CurseRateMax { get; set; } = 8f;
    public float CurseIntensity { get; set; } = 15f;
    public float CurseIntensityMin { get; set; } = 2f;
    public float CurseIntensityMax { get; set; } = 8f;
    public float CursePulseMin { get; set; } = 5f;
    public float CursePulseMax { get; set; } = 20f;
    public float CurseStackFill { get; set; } = 20f;
    public int CurseEnd { get; set; } = 0;
    public bool CurseMoodles { get; set; } = false;

    public bool TheftEnabled { get; set; } = false;
    public int StealConsent { get; set; } = 1;
    public float StealMaxPercent { get; set; } = 20f;
    public float StealCooldownSeconds { get; set; } = 30f;
    public int GiftConsent { get; set; } = 1;
    public float GiftMaxPercent { get; set; } = 20f;
    public float GiftCooldownSeconds { get; set; } = 30f;
    public float TheftDefaultPercent { get; set; } = 5f;
    public float TheftSendCooldownSeconds { get; set; } = 10f;
    public bool TributeGrowth { get; set; } = false;
    public string[] CurseTitles { get; set; } = DefaultCurseTitles();
    public string[] CurseDescriptions { get; set; } = DefaultCurseDescriptions();
    public int[] CurseIcons { get; set; } = DefaultCurseIcons();
    public int[] CurseFrames { get; set; } = DefaultCurseFrames();

    public bool PenumbraRulesEnabled { get; set; } = false;
    public List<PenumbraRule> PenumbraRules { get; set; } = new();

    public bool AutoMacroEnabled { get; set; } = false;
    public float MacroCooldown { get; set; } = 3f;
    public List<SizeMacroTier> SizeMacros { get; set; } = new();

    public void Save()
    {
        if (MinScaleMultiplier > MaxScaleMultiplier){ MinScaleMultiplier = MaxScaleMultiplier; }
        if (MaxScaleMultiplier < MinScaleMultiplier) { MaxScaleMultiplier = MinScaleMultiplier; }
        if (SizeLimitMin < 0.01f) SizeLimitMin = 0.01f;
        if (SizeLimitMax < SizeLimitMin) SizeLimitMax = SizeLimitMin;
        if (CurseRateMin < 0f) CurseRateMin = 0f;
        if (CurseRateMax < CurseRateMin) CurseRateMax = CurseRateMin;
        if (CurseIntensityMin < 0f) CurseIntensityMin = 0f;
        if (CurseIntensityMax < CurseIntensityMin) CurseIntensityMax = CurseIntensityMin;
        if (CursePulseMin < 1f) CursePulseMin = 1f;
        if (CursePulseMax < CursePulseMin) CursePulseMax = CursePulseMin;
        CurseStackFill = Math.Clamp(CurseStackFill, 0f, 100f);
        MacroCooldown = Math.Clamp(MacroCooldown, 0f, 30f);
        DutyRewardPercent = Math.Clamp(DutyRewardPercent, 0f, 100f);
        XpPercentPerLevel = Math.Clamp(XpPercentPerLevel, 0f, 100f);
        QuestPercent = Math.Clamp(QuestPercent, 0f, 100f);
        CeilingFitRoom = Math.Clamp(CeilingFitRoom, 0f, 50f);
        CeilingFitShrink = Math.Clamp(CeilingFitShrink, 0.05f, 3f);
        CeilingFitGrow = Math.Clamp(CeilingFitGrow, 0.05f, 5f);
        CameraMaxZoomScale = Math.Clamp(CameraMaxZoomScale, 1f, 50f);
        CameraHeightOffset = Math.Clamp(CameraHeightOffset, -5f, 5f);
        AnimationSpeedPast = Math.Clamp(AnimationSpeedPast, 0.01f, 100f);
        EnsurePenumbra();
        EnsureSizeMacros();
        if (AetherSiphonFadeSeconds < 5f) AetherSiphonFadeSeconds = 5f;
        StealMaxPercent = Math.Clamp(StealMaxPercent, 1f, 99f);
        GiftMaxPercent = Math.Clamp(GiftMaxPercent, 1f, 10000f);
        TheftDefaultPercent = Math.Clamp(TheftDefaultPercent, 1f, 99f);
        if (StealCooldownSeconds < 0f) StealCooldownSeconds = 0f;
        if (GiftCooldownSeconds < 0f) GiftCooldownSeconds = 0f;
        if (TheftSendCooldownSeconds < 0f) TheftSendCooldownSeconds = 0f;
        if (StealConsent < 0 || StealConsent > 2) StealConsent = 1;
        if (GiftConsent < 0 || GiftConsent > 2) GiftConsent = 1;
        EnsureCurseLook();

        Plugin.PluginInterface.SavePluginConfig(this);
    }

    public bool EnsurePenumbra()
    {
        var changed = false;
        if (PenumbraRules == null)
        {
            PenumbraRules = new List<PenumbraRule>();
            changed = true;
        }
        for (var i = PenumbraRules.Count - 1; i >= 0; i--)
        {
            var rule = PenumbraRules[i];
            if (rule == null)
            {
                PenumbraRules.RemoveAt(i);
                changed = true;
                continue;
            }
            if (string.IsNullOrEmpty(rule.Id))
            {
                rule.Id = Guid.NewGuid().ToString("N");
                changed = true;
            }
            rule.CollectionId ??= "";
            rule.CollectionName ??= "";
            rule.ModDirectory ??= "";
            rule.ModName ??= "";
            if (rule.Options == null)
            {
                rule.Options = new List<PenumbraOptionPick>();
                changed = true;
            }
            for (var j = rule.Options.Count - 1; j >= 0; j--)
            {
                var pick = rule.Options[j];
                if (pick == null || string.IsNullOrEmpty(pick.Group))
                {
                    rule.Options.RemoveAt(j);
                    changed = true;
                    continue;
                }
                if (pick.Options == null)
                {
                    pick.Options = new List<string>();
                    changed = true;
                }
            }
            if (!Enum.IsDefined(rule.Kind))
            {
                rule.Kind = PenumbraRuleKind.Collection;
                changed = true;
            }
            if (rule.OnEnter == null)
            {
                rule.OnEnter = new MacroAction();
                changed = true;
            }
            if (rule.OnLeave == null)
            {
                rule.OnLeave = new MacroAction();
                changed = true;
            }
            changed |= CleanAction(rule.OnEnter);
            changed |= CleanAction(rule.OnLeave);
        }
        return changed;
    }

    public bool EnsureSizeMacros()
    {
        var changed = false;
        if (SizeMacros == null)
        {
            SizeMacros = new List<SizeMacroTier>();
            changed = true;
        }
        for (var i = SizeMacros.Count - 1; i >= 0; i--)
        {
            var tier = SizeMacros[i];
            if (tier == null)
            {
                SizeMacros.RemoveAt(i);
                changed = true;
                continue;
            }
            if (string.IsNullOrEmpty(tier.Id))
            {
                tier.Id = Guid.NewGuid().ToString("N");
                changed = true;
            }
            if (!Enum.IsDefined(tier.Direction))
            {
                tier.Direction = SizeMacroDirection.Grow;
                changed = true;
            }
            if (tier.MinPercent < 0f)
            {
                tier.MinPercent = 0f;
                changed = true;
            }
            if (tier.Action == null)
            {
                tier.Action = new MacroAction();
                changed = true;
            }
            changed |= CleanAction(tier.Action);
        }
        return changed;
    }

    private static bool CleanAction(MacroAction action)
    {
        var changed = false;
        if (action.Commands == null)
        {
            action.Commands = "";
            changed = true;
        }
        if (action.Source != 0 && action.Source != 1)
        {
            action.Source = 0;
            changed = true;
        }
        if (action.Set != 0 && action.Set != 1)
        {
            action.Set = 0;
            changed = true;
        }
        var slot = Math.Clamp(action.Slot, 0, 99);
        if (slot != action.Slot)
        {
            action.Slot = slot;
            changed = true;
        }
        return changed;
    }

    public bool MigrateLooks()
    {
        EnsureCurseLook();
        if (Version >= 2)
            return false;
        var oldDescriptions = OldCurseDescriptions();
        var descriptions = DefaultCurseDescriptions();
        var oldIcons = OldCurseIcons();
        var icons = DefaultCurseIcons();
        var count = Math.Min(oldDescriptions.Length, Math.Min(descriptions.Length, oldIcons.Length));
        for (var i = 0; i < count; i++)
        {
            if (string.Equals(CurseDescriptions[i], oldDescriptions[i], StringComparison.Ordinal))
                CurseDescriptions[i] = descriptions[i];
            if (CurseIcons[i] == oldIcons[i])
                CurseIcons[i] = icons[i];
        }
        Version = 2;
        return true;
    }

    public string CurseTitle(int index)
    {
        EnsureCurseLook();
        return CurseTitles[index] ?? "";
    }

    public string CurseDescription(int index)
    {
        EnsureCurseLook();
        return CurseDescriptions[index] ?? "";
    }

    public int CurseIcon(int index)
    {
        EnsureCurseLook();
        return CurseIcons[index];
    }

    public int CurseFrame(int index)
    {
        EnsureCurseLook();
        var frame = CurseFrames[index];
        return frame < 0 || frame > 2 ? 1 : frame;
    }

    public void SetCurseTitle(int index, string value)
    {
        EnsureCurseLook();
        CurseTitles[index] = value ?? "";
    }

    public void SetCurseDescription(int index, string value)
    {
        EnsureCurseLook();
        CurseDescriptions[index] = value ?? "";
    }

    public void SetCurseIcon(int index, int icon)
    {
        EnsureCurseLook();
        CurseIcons[index] = icon < 0 ? 0 : icon;
    }

    public void SetCurseFrame(int index, int frame)
    {
        EnsureCurseLook();
        CurseFrames[index] = frame < 0 ? 0 : frame > 2 ? 2 : frame;
    }

    private void EnsureCurseLook()
    {
        CurseTitles = Fit(CurseTitles, DefaultCurseTitles());
        CurseDescriptions = Fit(CurseDescriptions, DefaultCurseDescriptions());
        if (CurseDescriptions.Length > 4 && IsPreviousPrimedDescription(CurseDescriptions[4]))
            CurseDescriptions[4] = DefaultCurseDescriptions()[4];
        CurseIcons = Fit(CurseIcons, DefaultCurseIcons());
        CurseFrames = Fit(CurseFrames, DefaultCurseFrames());
    }

    private static string[] DefaultCurseTitles() => new[]
    {
        "Curse of Withering",
        "Curse of Swelling",
        "Instability",
        "Aether Starved",
        "Aether Primed",
    };

    private static string[] DefaultCurseDescriptions() => new[]
    {
        "Something saps at your strength. Size is slowly decreasing..",
        "Aether floods your body! Size is slowly increasing..",
        "Your very core is mangled. Size is unstable..",
        "A growing hunger gnaws at your mind and body. Prolonged aether withdrawal spells doom..",
        "Aether swells inside you, trapped. You must burn it off..or else...",
    };

    private static bool IsPreviousPrimedDescription(string description) =>
        description == "Aether swells inside you, and your body grows with it. Casting and attacking bleed the pressure off.."
        || description == "Aether swells inside you, and your body grows in small bursts. Casting and attacking bleed the pressure off..";

    private static string[] OldCurseDescriptions() => new[]
    {
        "Your body is slowly shrinking.",
        "Your body is slowly growing.",
        "Your size lurches without warning.",
        "Your body starves for aether, and only a kill or a heal feeds it.",
    };

    private static int[] DefaultCurseIcons() => new[] { 218132, 215746, 215834, 219841, 219841 };

    private static int[] OldCurseIcons() => new[] { 215001, 215003, 215004, 215005 };

    private static int[] DefaultCurseFrames() => new[] { 1, 1, 1, 1, 1 };

    private static T[] Fit<T>(T[] current, T[] fallback)
    {
        var fit = new T[fallback.Length];
        for (var i = 0; i < fallback.Length; i++)
            fit[i] = current != null && i < current.Length ? current[i] : fallback[i];
        return fit;
    }
}

public enum PenumbraRuleKind
{
    Collection = 0,
    ModOn = 1,
    ModOff = 2,
    Macro = 3,
}

public enum SizeMacroDirection
{
    Grow = 0,
    Shrink = 1,
}

public sealed class MacroAction
{
    public int Source { get; set; }
    public string Commands { get; set; } = "";
    public int Set { get; set; }
    public int Slot { get; set; }
}

public sealed class SizeMacroTier
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public SizeMacroDirection Direction { get; set; } = SizeMacroDirection.Grow;
    public float MinPercent { get; set; } = 10f;
    public MacroAction Action { get; set; } = new();
}

public sealed class PenumbraRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public float Min { get; set; } = 1f;
    public float Max { get; set; } = 2f;
    public bool NoMax { get; set; } = false;
    public PenumbraRuleKind Kind { get; set; } = PenumbraRuleKind.Collection;
    public string CollectionId { get; set; } = "";
    public string CollectionName { get; set; } = "";
    public string ModDirectory { get; set; } = "";
    public string ModName { get; set; } = "";
    public bool Advanced { get; set; } = false;
    public List<PenumbraOptionPick> Options { get; set; } = new();
    public MacroAction OnEnter { get; set; } = new();
    public MacroAction OnLeave { get; set; } = new();
}

public sealed class PenumbraOptionPick
{
    public string Group { get; set; } = "";
    public List<string> Options { get; set; } = new();
}
