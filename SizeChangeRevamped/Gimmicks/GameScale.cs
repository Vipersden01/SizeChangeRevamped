using System;
using System.Collections.Generic;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using CharacterBase = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase;

namespace SizeChange.Gimmicks;

internal unsafe delegate void CharacterUpdate(Character* actor);

/// <summary>
/// Keeps the game's own resizing (size buffs) apart from the plugin's size. The game eases the object scale toward
/// its target and only stops on arrival, so while it does that it is shown its own value instead of the plugin's.
/// </summary>
internal sealed unsafe class GameScale : IDisposable
{
    private const float Epsilon = 0.0001f;
    // Frames without a change before the game's resize counts as finished.
    private const int SettleFrames = 30;
    private const long ForgetMs = 5000;
    private const long QuietMs = 2000;
    private const int MissFrames = 10;

    private readonly Plugin plugin;
    private readonly Dictionary<nint, Entry> entries = new();
    private readonly List<nint> stale = new();
    private Hook<CharacterUpdate>? updateHook;
    private bool hookFailed;
    private int missCount;
    private long missAt;
    private bool missLogged;

    public GameScale(Plugin plugin)
    {
        this.plugin = plugin;
    }

    private sealed class Entry
    {
        public ulong ContentId;
        public bool Local;
        public bool OwnPlate;
        public float Value = 1f;
        public bool Resizing;
        public int Still;
        public long SeenAt;
        public bool Logged;
        public long EndedAt;
    }

    /// <summary>Watches this actor and returns the game's own size for it, 1 when no buff is resizing it.</summary>
    public float Track(Character* actor, bool local, bool ownPlate)
    {
        EnsureHook(actor);
        var key = (nint)actor;
        if (!entries.TryGetValue(key, out var entry) || entry.ContentId != actor->ContentId)
        {
            entry = new Entry { ContentId = actor->ContentId };
            entries[key] = entry;
        }
        entry.Local = local;
        entry.OwnPlate = ownPlate;
        entry.SeenAt = Environment.TickCount64;
        return entry.Value;
    }

    public float ValueOf(Character* actor)
        => entries.TryGetValue((nint)actor, out var entry) && entry.ContentId == actor->ContentId ? entry.Value : 1f;

    public void Forget(Character* actor) => entries.Remove((nint)actor);

    public void Reset() => entries.Clear();

    /// <summary>The game put a rebuilt model back to normal size, so any buff size went with it.</summary>
    public void ModelReset(Character* actor)
    {
        if (!entries.TryGetValue((nint)actor, out var entry) || entry.ContentId != actor->ContentId)
            return;
        entry.Value = 1f;
        entry.Resizing = false;
    }

    /// <summary>Drops actors that have not been scaled for a while.</summary>
    public void Prune()
    {
        var now = Environment.TickCount64;
        stale.Clear();
        foreach (var pair in entries)
        {
            if (now - pair.Value.SeenAt > ForgetMs)
                stale.Add(pair.Key);
        }
        foreach (var key in stale)
            entries.Remove(key);
    }

    /// <summary>The game's size still reached the model. Reported once if it keeps happening.</summary>
    public void Missed(float game, float kept, string statuses)
    {
        var now = Environment.TickCount64;
        missCount = now - missAt > 200 ? 1 : missCount + 1;
        missAt = now;
        if (missLogged || missCount < MissFrames)
            return;
        missLogged = true;
        var text = "Game resize not caught, game " + game.ToString("0.###") + " kept " + kept.ToString("0.###") + " statuses " + statuses;
        plugin.NoteScaleEvent(text);
        Plugin.Logger.Warning("{Event}", text);
    }

    public void Dispose()
    {
        updateHook?.Dispose();
        updateHook = null;
        entries.Clear();
    }

    private void EnsureHook(Character* actor)
    {
        if (updateHook != null || hookFailed)
            return;
        try
        {
            var address = (nint)actor->VirtualTable->Update;
            updateHook = Plugin.GameInterop.HookFromAddress<CharacterUpdate>(address, Detour);
            updateHook.Enable();
        }
        catch (Exception ex)
        {
            hookFailed = true;
            updateHook?.Dispose();
            updateHook = null;
            Plugin.Logger.Warning(ex, "In-game size buffs cannot be followed");
        }
    }

    private void Detour(Character* actor)
    {
        var draw = (CharacterBase*)actor->DrawObject;
        if (draw == null || !entries.TryGetValue((nint)actor, out var entry) || entry.ContentId != actor->ContentId)
        {
            updateHook!.Original(actor);
            return;
        }

        var objectScale = actor->Scale;
        var modelScale = draw->Scale;
        var hitbox = actor->HitboxRadius;
        var plate = actor->NameplateOffset;
        var plateTarget = actor->NameplateOffsetTarget;
        var camera = actor->CameraOffset;
        var cameraTarget = actor->CameraOffsetTarget;

        var swapped = entry.Resizing;
        var shown = swapped ? entry.Value : objectScale;
        if (swapped)
        {
            actor->Scale = shown;
            draw->Scale.X = shown;
            draw->Scale.Y = shown;
            draw->Scale.Z = shown;
        }

        updateHook!.Original(actor);

        var after = actor->Scale;
        var changed = MathF.Abs(after - shown) > 0.000001f;
        if (!swapped && !changed)
            return;

        actor->Scale = objectScale;
        // A model rebuilt during the update is new, and gets its size on the next frame.
        if ((CharacterBase*)actor->DrawObject == draw)
            draw->Scale = modelScale;
        actor->HitboxRadius = hitbox;
        actor->CameraOffset = camera;
        actor->CameraOffsetTarget = cameraTarget;
        if (entry.OwnPlate || !swapped)
        {
            actor->NameplateOffset = plate;
            actor->NameplateOffsetTarget = plateTarget;
        }
        else if (shown > Epsilon && MathF.Abs(actor->NameplateOffsetTarget.Y - plateTarget.Y) > Epsilon)
        {
            // The game sized its own plate for the value it was shown.
            var ratio = objectScale / shown;
            actor->NameplateOffset.Y *= ratio;
            actor->NameplateOffsetTarget.Y *= ratio;
        }

        if (!swapped)
        {
            // Landing exactly on 1 is a plain reset, not a step toward a target.
            if (MathF.Abs(after - 1f) <= 0.000001f && MathF.Abs(objectScale - 1f) > 0.02f)
            {
                entry.Value = 1f;
                return;
            }
            entry.Resizing = true;
            entry.Still = 0;
            LogStart(actor, entry);
            return;
        }

        if (changed && after > Epsilon && !float.IsNaN(after) && !float.IsInfinity(after))
        {
            entry.Value = after;
            entry.Still = 0;
            return;
        }
        if (++entry.Still < SettleFrames)
            return;
        entry.Resizing = false;
        if (MathF.Abs(entry.Value - 1f) < 0.01f)
            entry.Value = 1f;
        LogEnd(actor, entry);
    }

    private void LogStart(Character* actor, Entry entry)
    {
        if (!entry.Local || Environment.TickCount64 - entry.EndedAt < QuietMs)
            return;
        entry.Logged = true;
        plugin.NoteScaleEvent("Game resize started from " + entry.Value.ToString("0.###") + " statuses " + Plugin.StatusIds(actor));
    }

    private void LogEnd(Character* actor, Entry entry)
    {
        entry.EndedAt = Environment.TickCount64;
        if (!entry.Logged)
            return;
        entry.Logged = false;
        plugin.NoteScaleEvent("Game resize ended at " + entry.Value.ToString("0.###") + " statuses " + Plugin.StatusIds(actor));
    }
}
