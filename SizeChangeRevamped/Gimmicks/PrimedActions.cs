using System;
using System.Collections.Generic;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace SizeChange.Gimmicks;

internal unsafe delegate void PrimedReceive(uint casterEntityId, Character* caster, System.Numerics.Vector3* targetPos, ActionEffectHandler.Header* header, ActionEffectHandler.TargetEffects* effects, GameObjectId* targetIds);

internal sealed class PrimedActions : IDisposable
{
    private const string Signature = "E8 ?? ?? ?? ?? 48 8B 8D ?? ?? ?? ?? 48 33 CC E8 ?? ?? ?? ?? 48 81 C4 00 05 00 00";
    private const byte Damage = 3;
    private const byte BlockedDamage = 5;
    private const byte MpCost = 3;
    private const byte GcdGroup = 58;
    private const float GcdMs = 2500f;
    private const float OgcdWeight = 0.25f;
    private const float MaxWeight = 3f;

    private readonly Action<float> onResolved;
    private readonly Dictionary<uint, ActionInfo> info = new();
    private Hook<PrimedReceive>? hook;
    private uint lastSequence;

    public unsafe PrimedActions(Action<float> onResolved)
    {
        this.onResolved = onResolved;
        try
        {
            hook = Plugin.GameInterop.HookFromSignature<PrimedReceive>(Signature, Detour);
            hook.Enable();
        }
        catch (Exception ex)
        {
            Plugin.Logger.Warning(ex, "Aether Primed could not watch actions");
            hook?.Dispose();
            hook = null;
        }
    }

    public void Dispose()
    {
        hook?.Dispose();
        hook = null;
    }

    private unsafe void Detour(uint casterEntityId, Character* caster, System.Numerics.Vector3* targetPos, ActionEffectHandler.Header* header, ActionEffectHandler.TargetEffects* effects, GameObjectId* targetIds)
    {
        hook!.Original(casterEntityId, caster, targetPos, header, effects, targetIds);
        try
        {
            Consider(casterEntityId, header, effects);
        }
        catch (Exception ex)
        {
            Plugin.Logger.Debug(ex, "Aether Primed skipped an action");
        }
    }

    private unsafe void Consider(uint casterEntityId, ActionEffectHandler.Header* header, ActionEffectHandler.TargetEffects* effects)
    {
        if (header == null)
            return;
        var local = Plugin.ObjectTable.LocalPlayer;
        if (local == null || local.EntityId != casterEntityId)
            return;
        if (header->ActionType != 1)
            return;
        var actionId = header->ActionId;
        if (actionId is 7 or 8)
            return;
        var sequence = header->GlobalSequence;
        if (sequence != 0 && sequence == lastSequence)
            return;

        var action = Info(actionId);
        var counts = action.CostsMp;
        var count = header->NumTargets;
        if (!counts && effects != null)
        {
            for (var i = 0; i < count && !counts; i++)
            {
                var entry = effects[i];
                for (var e = 0; e < 8; e++)
                {
                    var type = entry.Effects[e].Type;
                    if (type is Damage or BlockedDamage)
                    {
                        counts = true;
                        break;
                    }
                }
            }
        }
        if (!counts)
            return;
        lastSequence = sequence;
        onResolved(Weight(actionId, action.Gcd));
    }

    private static unsafe float Weight(uint actionId, bool gcd)
    {
        if (!gcd)
            return OgcdWeight;
        var recast = ActionManager.GetAdjustedRecastTime(ActionType.Action, actionId, true);
        var cast = ActionManager.GetAdjustedCastTime(ActionType.Action, actionId, true, null);
        var ms = Math.Max(recast, cast);
        if (ms <= 0)
            return 1f;
        return Math.Clamp(ms / GcdMs, OgcdWeight, MaxWeight);
    }

    private ActionInfo Info(uint actionId)
    {
        if (info.TryGetValue(actionId, out var cached))
            return cached;
        var found = new ActionInfo();
        try
        {
            var sheet = Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.Action>();
            if (sheet.TryGetRow(actionId, out var row))
            {
                found.CostsMp = row.PrimaryCostType == MpCost && row.PrimaryCostValue > 0;
                found.Gcd = row.CooldownGroup == GcdGroup || row.AdditionalCooldownGroup == GcdGroup;
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger.Debug(ex, "Aether Primed could not read action {ActionId}", actionId);
        }
        info[actionId] = found;
        return found;
    }

    private struct ActionInfo
    {
        public bool CostsMp;
        public bool Gcd;
    }
}
