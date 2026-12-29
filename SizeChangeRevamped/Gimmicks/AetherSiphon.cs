using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Lumina.Excel.Sheets;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace SizeChange.Gimmicks;

internal sealed class AetherSiphon
{
    private const float ScanInterval = 0.25f;
    private const float KillRange = 30f;
    private const long VanishWindowMs = 3000;

    private readonly Plugin plugin;
    private readonly Dictionary<uint, Watch> watched = new();
    private readonly List<uint> stale = new();
    private readonly HashSet<ulong> partyIds = new();
    private float sinceScan;
    private float debt = 1f;

    public AetherSiphon(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public float Debt => debt;

    public int Engaged { get; private set; }

    public void OnDutyStarted()
    {
        plugin.Director.RememberDebt(debt);
    }

    public void OnDutyEnded(bool scaleRestored)
    {
        var back = plugin.Director.DebtAtDuty;
        if (back < 1f)
            back = 1f;
        if (scaleRestored)
        {
            debt = back;
            return;
        }
        if (plugin.Configuration.AetherSiphonFade != 2)
            return;
        if (debt > back && back > 0f)
            plugin.Director.Nudge(back / debt, "siphon-reset");
        debt = back;
    }

    public void Tick(double deltaSeconds)
    {
        if (Plugin.ClientState.IsPvP)
        {
            Engaged = 0;
            return;
        }
        var configuration = plugin.Configuration;
        var siphonOn = configuration.AetherSiphon;
        var cursed = plugin.Curses.WantsEnemies;
        var track = siphonOn || cursed;
        if (!track)
        {
            watched.Clear();
            Engaged = 0;
            return;
        }

        if (siphonOn)
            Fade(configuration, deltaSeconds);

        sinceScan += (float)deltaSeconds;
        if (sinceScan < ScanInterval)
            return;
        sinceScan = 0f;
        if (siphonOn && configuration.AetherSiphonDutyOnly && !Plugin.DutyState.IsDutyStarted && !cursed)
        {
            watched.Clear();
            Engaged = 0;
            return;
        }
        Scan(configuration, siphonOn);
    }

    private void Fade(Configuration configuration, double deltaSeconds)
    {
        if (configuration.AetherSiphonFade != 1 || debt <= 1.0001f)
            return;
        var seconds = configuration.AetherSiphonFadeSeconds;
        if (seconds < 5f)
            seconds = 5f;
        var extra = debt - 1f;
        var step = extra * (float)deltaSeconds / seconds;
        if (step <= 0f)
            return;
        var next = debt - step;
        if (next < 1f)
            next = 1f;
        var before = plugin.Director.Current;
        plugin.Director.Nudge(next / debt, "siphon-fade");
        var after = plugin.Director.Current;
        if (before > 0.0001f)
            debt *= after / before;
    }

    private void Scan(Configuration configuration, bool siphonOn)
    {
        var player = Plugin.ObjectTable.LocalPlayer;
        if (player == null)
            return;

        partyIds.Clear();
        AddId(partyIds, player.EntityId);
        AddId(partyIds, player.GameObjectId);
        for (var i = 0; i < Plugin.PartyList.Length; i++)
        {
            var member = Plugin.PartyList[i];
            if (member == null)
                continue;
            AddId(partyIds, member.EntityId);
            AddId(partyIds, member.GameObject?.EntityId ?? 0);
        }

        var now = Environment.TickCount64;
        var inCombat = Plugin.Condition[ConditionFlag.InCombat];
        var engaged = 0;
        var seen = new HashSet<uint>();
        foreach (var obj in Plugin.ObjectTable)
        {
            if (obj is not IBattleNpc npc || !IsHostile(npc))
                continue;
            var id = npc.EntityId;
            if (id == 0)
                continue;
            seen.Add(id);

            var dead = npc.IsDead || npc.CurrentHp == 0;
            if (!watched.TryGetValue(id, out var watch))
            {
                if (dead)
                    continue;
                watch = new Watch { Name = npc.Name.TextValue };
            }

            if (!dead)
            {
                watch.MaxHp = npc.MaxHp;
                watch.BaseId = npc.BaseId;
                watch.FateId = FateOf(npc);
                watch.Name = npc.Name.TextValue;
                var targetsParty = TargetsParty(npc);
                if (targetsParty)
                    watch.TargetedParty = true;
                if (inCombat && InRange(player, npc))
                {
                    watch.Eligible = true;
                    watch.SeenAt = now;
                    if (targetsParty)
                        engaged++;
                }
                watched[id] = watch;
                continue;
            }

            watched.Remove(id);
            Award(configuration, player, watch, siphonOn);
        }

        Engaged = engaged;

        stale.Clear();
        foreach (var pair in watched)
        {
            if (seen.Contains(pair.Key))
                continue;
            stale.Add(pair.Key);
            var watch = pair.Value;
            if (watch.Eligible && now - watch.SeenAt <= VanishWindowMs)
                Award(configuration, player, watch, siphonOn);
        }
        foreach (var id in stale)
            watched.Remove(id);
    }

    private void Award(Configuration configuration, IBattleChara player, Watch watch, bool siphonOn)
    {
        if (!watch.Eligible)
            return;
        var rank = RankOf(watch.BaseId);
        var boss = IsBoss(rank, watch.FateId);
        const string line = "Aether siphon {Kind} {Name} rank {Rank} base {Base} fate {Fate} hp {Hp} yours {Mine}";
#if DEBUG
        Plugin.Logger.Information(line, boss ? "boss" : "kill", watch.Name, rank, watch.BaseId, watch.FateId, watch.MaxHp, player.MaxHp);
#else
        Plugin.Logger.Debug(line, boss ? "boss" : "kill", watch.Name, rank, watch.BaseId, watch.FateId, watch.MaxHp, player.MaxHp);
#endif
        if (siphonOn && (!configuration.AetherSiphonRequireTarget || watch.TargetedParty))
        {
            var percent = boss ? configuration.AetherSiphonBossPercent : configuration.AetherSiphonKillPercent;
            if (percent > 0f)
            {
                var before = plugin.Director.Current;
                plugin.Director.Nudge(1f + (percent / 100f), "siphon");
                var after = plugin.Director.Current;
                if (before > 0.0001f)
                    debt *= after / before;
            }
        }
        plugin.Curses.OnKill(boss);
    }

    private static bool IsHostile(IBattleNpc npc)
    {
        if (npc.ObjectKind != ObjectKind.BattleNpc)
            return false;
        var kind = (BattleNpcSubKind)npc.SubKind;
        return kind is not (
            BattleNpcSubKind.Pet
            or BattleNpcSubKind.Buddy
            or BattleNpcSubKind.RaceChocobo
            or BattleNpcSubKind.LovmMinion
            or BattleNpcSubKind.Player
            or BattleNpcSubKind.NpcPartyMember
            or BattleNpcSubKind.BNpcPart);
    }

    // The game ranks its own enemies: 2 and 6 are bosses, hunt marks are 1, most others are 0.
    private static bool IsBoss(byte rank, ushort fateId)
        => Plugin.DutyState.IsDutyStarted && fateId == 0 && rank is 2 or 6;

    private static byte RankOf(uint baseId)
        => Plugin.Data.GetExcelSheet<BNpcBase>().GetRowOrDefault(baseId)?.Rank ?? 0;

    private static unsafe ushort FateOf(IBattleNpc npc)
        => ((GameObject*)npc.Address)->FateId;

    private bool TargetsParty(IBattleNpc npc)
    {
        return partyIds.Contains(npc.TargetObjectId);
    }

    private static bool InRange(IGameObject player, IGameObject npc)
    {
        var dx = npc.Position.X - player.Position.X;
        var dy = npc.Position.Y - player.Position.Y;
        var dz = npc.Position.Z - player.Position.Z;
        return (dx * dx) + (dy * dy) + (dz * dz) <= KillRange * KillRange;
    }

    private static void AddId(HashSet<ulong> ids, ulong id)
    {
        if (id != 0)
            ids.Add(id);
    }

    private struct Watch
    {
        public uint MaxHp;
        public uint BaseId;
        public ushort FateId;
        public bool TargetedParty;
        public bool Eligible;
        public long SeenAt;
        public string Name;
    }
}
