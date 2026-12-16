using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace SizeChange.Gimmicks;

internal sealed class QuestXp
{
    private const float XpInterval = 0.5f;
    private const float QuestInterval = 1f;

    private readonly Plugin plugin;
    private readonly HashSet<ushort> accepted = new();
    private readonly HashSet<ushort> dailyDone = new();
    private readonly HashSet<ushort> seen = new();
    private float sinceXp;
    private float sinceQuest;
    private bool hasXp;
    private uint job;
    private int level;
    private long exp;
    private bool hasQuests;

    public QuestXp(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Reset()
    {
        hasXp = false;
        hasQuests = false;
        accepted.Clear();
        dailyDone.Clear();
        sinceXp = 0f;
        sinceQuest = 0f;
    }

    public void Tick(double deltaSeconds)
    {
        var configuration = plugin.Configuration;
        if (!configuration.QuestXp || Plugin.ClientState.IsPvP || Plugin.ObjectTable.LocalPlayer == null)
        {
            Reset();
            return;
        }
        if (Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51])
        {
            hasXp = false;
            return;
        }

        var dt = (float)deltaSeconds;
        sinceXp += dt;
        if (sinceXp >= XpInterval)
        {
            sinceXp = 0f;
            TickXp(configuration);
        }

        sinceQuest += dt;
        if (sinceQuest >= QuestInterval)
        {
            sinceQuest = 0f;
            TickQuests(configuration);
        }
    }

    private unsafe void TickXp(Configuration configuration)
    {
        var state = PlayerState.Instance();
        if (state == null)
            return;
        var nowJob = (uint)state->CurrentClassJobId;
        if (!TryLevel(state, nowJob, out var nowLevel))
        {
            hasXp = false;
            return;
        }
        long nowExp = state->GetCurrentClassJobExp();

        if (!hasXp || nowJob != job || nowLevel < level)
        {
            Remember(nowJob, nowLevel, nowExp);
            return;
        }

        var gained = 0f;
        if (nowLevel == level)
        {
            if (nowExp <= exp)
            {
                exp = nowExp;
                return;
            }
            gained = LevelFraction(level, nowExp - exp);
        }
        else
        {
            var needed = ExpToNext(level);
            if (needed > 0)
                gained += MathF.Max(0f, (float)(needed - exp) / needed);
            gained += nowLevel - level - 1;
            gained += LevelFraction(nowLevel, nowExp);
        }
        Remember(nowJob, nowLevel, nowExp);

        var percent = configuration.XpPercentPerLevel;
        if (gained <= 0f || percent <= 0f)
            return;
        Grow(configuration, percent * gained, "xp");
    }

    private void Remember(uint nowJob, int nowLevel, long nowExp)
    {
        hasXp = true;
        job = nowJob;
        level = nowLevel;
        exp = nowExp;
    }

    private unsafe void TickQuests(Configuration configuration)
    {
        var manager = QuestManager.Instance();
        if (manager == null)
            return;

        seen.Clear();
        foreach (var quest in manager->NormalQuests)
        {
            if (quest.QuestId != 0)
                seen.Add(quest.QuestId);
        }

        var completed = 0;
        if (hasQuests)
        {
            foreach (var id in accepted)
            {
                if (!seen.Contains(id) && QuestManager.IsQuestComplete(id))
                    completed++;
            }
        }
        accepted.Clear();
        accepted.UnionWith(seen);

        seen.Clear();
        foreach (var daily in manager->DailyQuests)
        {
            if (daily.QuestId != 0 && daily.IsCompleted)
                seen.Add(daily.QuestId);
        }
        if (hasQuests)
        {
            foreach (var id in seen)
            {
                if (!dailyDone.Contains(id))
                    completed++;
            }
        }
        dailyDone.Clear();
        dailyDone.UnionWith(seen);
        hasQuests = true;

        if (completed == 0 || !configuration.QuestPercentEnabled || configuration.QuestPercent <= 0f)
            return;
        Plugin.Logger.Debug("Quest complete x{Count}", completed);
        for (var i = 0; i < completed; i++)
            Grow(configuration, configuration.QuestPercent, "quest");
    }

    private void Grow(Configuration configuration, float percent, string source)
    {
        var step = 1f + (percent / 100f);
        plugin.Director.Nudge(configuration.QuestXpShrink ? 1f / step : step, source);
    }

    private static unsafe bool TryLevel(PlayerState* state, uint classJob, out int level)
    {
        level = 0;
        var sheet = Plugin.Data.GetExcelSheet<ClassJob>();
        if (!sheet.TryGetRow(classJob, out var row) || row.ExpArrayIndex < 0)
            return false;
        var levels = state->ClassJobLevels;
        if (row.ExpArrayIndex >= levels.Length)
            return false;
        level = levels[row.ExpArrayIndex];
        return level > 0;
    }

    private static float LevelFraction(int atLevel, long amount)
    {
        var needed = ExpToNext(atLevel);
        return needed > 0 ? (float)amount / needed : 0f;
    }

    private static int ExpToNext(int atLevel)
    {
        var sheet = Plugin.Data.GetExcelSheet<ParamGrow>();
        return sheet.TryGetRow((uint)atLevel, out var row) ? row.ExpToNext : 0;
    }
}
