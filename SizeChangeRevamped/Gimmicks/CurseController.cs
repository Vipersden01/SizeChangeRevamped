using System;
using System.Collections.Generic;
using Dalamud.Game.DutyState;
using Dalamud.Interface.ImGuiNotification;

namespace SizeChange.Gimmicks;

internal enum CurseType
{
    Withering = 0,
    Swelling = 1,
    Unstable = 2,
    AetherStarved = 3,
}

internal sealed class CurseController
{
    public const int TypeCount = 4;
    private const int MaxStacks = 10;

    private readonly Plugin plugin;
    private readonly Random random = new();
    private bool active;
    private bool fromDuty;
    private CurseType type;
    private float rate;
    private float intensity;
    private int stacks = 1;
    private float hunger;
    private float baseSize = 1f;
    private long nextPulseAt;
    private uint dutyTerritory;

    public CurseController(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public bool Active => active;

    public CurseType? ActiveType => active ? type : null;

    public string ActiveDescription => active ? plugin.Configuration.CurseDescription((int)type) : "";

    public bool WantsKills => active && type == CurseType.AetherStarved;

    public int MoodleStacks => active && type == CurseType.AetherStarved ? stacks : 1;

    public float MoodleHunger => active && type == CurseType.AetherStarved ? hunger : 0f;

    public void OnDutyStarted(IDutyStateEventArgs args)
    {
        if (!plugin.Configuration.Curses || Plugin.ClientState.IsPvP)
            return;
        if (active && !fromDuty)
            return;
        if (active)
            End(restore: plugin.Configuration.CurseEnd == 0);
        dutyTerritory = args.TerritoryType.RowId;
        fromDuty = true;
        plugin.Director.RememberPreDuty();
        Begin(Assign(dutyTerritory, DutyId(args)), true);
    }

    public bool EndDuty()
    {
        if (!active || !fromDuty)
            return false;
        var restore = plugin.Configuration.CurseEnd == 0;
        End(restore);
        return restore && !active;
    }

    public void ToggleManual()
    {
        if (!plugin.Configuration.Curses)
        {
            Notify("Turn on Curses in the Gimmicks tab.");
            return;
        }
        if (active)
        {
            var duty = fromDuty;
            var restore = plugin.Configuration.CurseEnd == 0;
            End(restore);
            if (duty && restore)
                plugin.Siphon.OnDutyEnded(true);
            return;
        }
        if (Plugin.DutyState.IsDutyStarted)
        {
            dutyTerritory = Plugin.ClientState.TerritoryType;
            plugin.Director.RememberPreDuty();
            Begin(Assign(dutyTerritory, CurrentDutyId()), true);
            return;
        }
        fromDuty = false;
        plugin.Director.RememberPreDuty();
        Begin(Assign(Plugin.ClientState.TerritoryType, 0), false);
    }

    public void Tick(double deltaSeconds)
    {
        if (active && !plugin.Configuration.Curses)
        {
            var duty = fromDuty;
            var restore = plugin.Configuration.CurseEnd == 0;
            End(restore);
            if (duty && restore)
                plugin.Siphon.OnDutyEnded(true);
            return;
        }
        if (!active || Plugin.ClientState.IsPvP)
            return;

        var dt = (float)deltaSeconds;
        if (dt <= 0f)
            return;
        switch (type)
        {
            case CurseType.Withering:
                plugin.Director.Nudge(Math.Max(0.0001f, 1f - (rate / 100f) * dt / 60f), "curse");
                break;
            case CurseType.AetherStarved:
                TickStarved(dt);
                break;
            case CurseType.Swelling:
                plugin.Director.Nudge(1f + (rate / 100f) * dt / 60f, "curse");
                break;
            case CurseType.Unstable:
                if (Environment.TickCount64 >= nextPulseAt)
                {
                    var sign = random.Next(2) == 0 ? -1f : 1f;
                    plugin.Director.Nudge(Math.Max(0.0001f, 1f + sign * (intensity / 100f)), "curse");
                    SchedulePulse();
                }
                break;
        }
    }

    public void OnKill(bool boss)
    {
        if (!WantsKills)
            return;
        var feed = boss ? 100f : (5f + (random.NextSingle() * 5f)) * (intensity / 5f);
        if (feed <= 0f)
            return;
        var before = stacks;
        hunger -= feed;
        while (hunger < 0f && stacks > 1)
        {
            stacks--;
            hunger += 100f;
        }
        if (stacks <= 1 && hunger < 0f)
        {
            var leftover = -hunger;
            hunger = 0f;
            stacks = 1;
            plugin.Director.Nudge(1f + (leftover / 100f), "curse");
            Plugin.Logger.Debug("Curse overstuff {Percent}% stack {Stack}", leftover, before);
            return;
        }
        if (stacks > MaxStacks)
            stacks = MaxStacks;
        Plugin.Logger.Debug("Curse feed {Feed} stack {Before} -> {Stack} bar {Hunger}", feed, before, stacks, hunger);
    }

    private void TickStarved(float dt)
    {
        var current = plugin.Director.Current;
        var perMinute = rate;
        if (baseSize > 0.0001f && current > baseSize)
            perMinute *= current / baseSize;
        if (perMinute > 0f)
            hunger += perMinute * dt / 60f;
        var before = stacks;
        while (hunger >= 100f && stacks < MaxStacks)
        {
            hunger -= 100f;
            stacks++;
        }
        if (stacks >= MaxStacks && hunger > 100f)
            hunger = 100f;
        if (stacks != before)
            Plugin.Logger.Debug("Curse hunger stack {Stack} bar {Hunger}", stacks, hunger);
        if (stacks < 2)
            return;
        var drain = intensity * stacks * stacks / 10f;
        if (drain > 0f)
            plugin.Director.Nudge(Math.Max(0.0001f, 1f - (drain / 100f) * dt / 60f), "curse");
    }

    private void Begin(CurseType curse, bool duty)
    {
        var configuration = plugin.Configuration;
        type = curse;
        fromDuty = duty;
        if (configuration.CurseAssignment == 1)
        {
            rate = configuration.CurseRate;
            intensity = configuration.CurseIntensity;
        }
        else
        {
            rate = Roll(configuration.CurseRateMin, configuration.CurseRateMax);
            intensity = Roll(configuration.CurseIntensityMin, configuration.CurseIntensityMax);
        }
        if (rate < 0f)
            rate = 0f;
        if (intensity < 0f)
            intensity = 0f;
        stacks = 1;
        hunger = 0f;
        baseSize = plugin.Director.Current;
        if (baseSize < 0.0001f)
            baseSize = 1f;
        active = true;
        SchedulePulse();
        Plugin.Logger.Debug("Curse {Name} rate {Rate} intensity {Intensity}", Name(type), rate, intensity);
        Notify(Name(type) + ". " + plugin.Configuration.CurseDescription((int)type));
    }

    private void End(bool restore)
    {
        if (!active)
            return;
        active = false;
        fromDuty = false;
        if (restore)
            plugin.Director.RestorePreDuty();
        else
            plugin.Director.ClearPreDuty();
    }

    private CurseType Assign(uint territory, uint dutyId)
    {
        var configuration = plugin.Configuration;
        if (configuration.CurseAssignment == 1)
        {
            var picked = configuration.CurseChosen;
            if (picked < 0 || picked >= TypeCount)
                picked = 0;
            return (CurseType)picked;
        }

        var ids = new List<ulong>();
        for (var i = 0; i < Plugin.PartyList.Length; i++)
        {
            var member = Plugin.PartyList[i];
            if (member == null || member.ContentId == 0)
                continue;
            if (!ids.Contains(member.ContentId))
                ids.Add(member.ContentId);
        }
        var localId = plugin.LocalContentId();
        if (localId != 0 && !ids.Contains(localId))
            ids.Add(localId);
        ids.Sort();

        uint hash = 2166136261;
        hash = Mix(hash, territory);
        hash = Mix(hash, dutyId);
        foreach (var id in ids)
        {
            hash = Mix(hash, (uint)id);
            hash = Mix(hash, (uint)(id >> 32));
        }
        var offset = (int)(Next(ref hash) % TypeCount);
        var index = localId == 0 ? 0 : ids.IndexOf(localId);
        if (index < 0)
            index = 0;
        if (ids.Count > 1)
        {
            var order = new int[ids.Count];
            for (var i = 0; i < order.Length; i++)
                order[i] = i;
            for (var i = order.Length - 1; i > 0; i--)
            {
                var j = (int)(Next(ref hash) % (uint)(i + 1));
                (order[i], order[j]) = (order[j], order[i]);
            }
            for (var slot = 0; slot < order.Length; slot++)
            {
                if (order[slot] == index)
                {
                    index = slot;
                    break;
                }
            }
        }
        return (CurseType)((index + offset) % TypeCount);
    }

    private void SchedulePulse()
    {
        var configuration = plugin.Configuration;
        var min = configuration.CursePulseMin;
        var max = configuration.CursePulseMax;
        if (max < min)
            (min, max) = (max, min);
        var seconds = min + (random.NextSingle() * (max - min));
        nextPulseAt = Environment.TickCount64 + (long)(seconds * 1000f);
    }

    private float Roll(float min, float max)
    {
        if (max < min)
            (min, max) = (max, min);
        return min + (random.NextSingle() * (max - min));
    }

    private static uint DutyId(IDutyStateEventArgs args)
    {
        try
        {
            return args.ContentFinderCondition.RowId;
        }
        catch (Exception ex)
        {
            Plugin.Logger.Debug(ex, "Duty id unavailable");
            return 0;
        }
    }

    private static uint CurrentDutyId()
    {
        try
        {
            return Plugin.DutyState.ContentFinderCondition.RowId;
        }
        catch (Exception ex)
        {
            Plugin.Logger.Debug(ex, "Duty id unavailable");
            return 0;
        }
    }

    private static uint Mix(uint hash, uint value)
    {
        hash ^= value + 0x9e3779b9 + (hash << 6) + (hash >> 2);
        return hash;
    }

    private static uint Next(ref uint state)
    {
        if (state == 0)
            state = 1;
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return state;
    }

    private static void Notify(string content)
    {
        Plugin.Notification.AddNotification(new Notification
        {
            Title = "Size Change Revamped",
            Content = content,
            Type = NotificationType.Info,
        });
    }

    public static string Name(CurseType curse) => curse switch
    {
        CurseType.Withering => "Withering",
        CurseType.Swelling => "Swelling",
        CurseType.Unstable => "Unstable",
        _ => "Aether Starved",
    };
}
