using System;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Lumina.Excel.Sheets;

namespace SizeChange.Gimmicks;

internal unsafe delegate void PrimedReceive(uint casterEntityId, Character* caster, System.Numerics.Vector3* targetPos, ActionEffectHandler.Header* header, ActionEffectHandler.TargetEffects* effects, GameObjectId* targetIds);

internal sealed class PrimedActions : IDisposable
{
    private const string Signature = "E8 ?? ?? ?? ?? 48 8B 8D ?? ?? ?? ?? 48 33 CC E8 ?? ?? ?? ?? 48 81 C4 00 05 00 00";
    private const byte Damage = 3;
    private const byte BlockedDamage = 5;
    private const byte MpCost = 3;

    private readonly System.Action onResolved;
    private Hook<PrimedReceive>? hook;
    private uint lastSequence;

    public unsafe PrimedActions(System.Action onResolved)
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

        var counts = CostsMp(actionId);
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
        onResolved();
    }

    private static bool CostsMp(uint actionId)
    {
        try
        {
            var sheet = Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.Action>();
            if (sheet == null || !sheet.TryGetRow(actionId, out var row))
                return false;
            return row.PrimaryCostType == MpCost && row.PrimaryCostValue > 0;
        }
        catch (Exception ex)
        {
            Plugin.Logger.Debug(ex, "Aether Primed could not read action {ActionId}", actionId);
            return false;
        }
    }
}
