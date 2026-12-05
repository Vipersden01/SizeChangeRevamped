using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Ipc;
using Dalamud.Utility;

using MoodlePayload = (int, System.Guid, int, string, string, string, long, int, int, int, uint, System.Guid, int, string, string, bool);

namespace SizeChange.Gimmicks;

internal sealed class MoodleStatus
{
    private const string ApplyName = "Moodles.AddOrUpdateMoodleByDataByPtrV2";
    private const string RemoveName = "Moodles.RemoveMoodlesByPtrV2";
    private const int StatusVersion = 2;

    private static readonly Guid[] Ids =
    {
        new("8c1f0a10-6b2e-4a1d-9c3e-71a0c0a10001"),
        new("8c1f0a10-6b2e-4a1d-9c3e-71a0c0a10002"),
        new("8c1f0a10-6b2e-4a1d-9c3e-71a0c0a10003"),
        new("8c1f0a10-6b2e-4a1d-9c3e-71a0c0a10004"),
    };

    private readonly Plugin plugin;
    private ICallGateSubscriber<List<Guid>, nint, object>? remove;
    private ICallGateSubscriber<MoodlePayload, nint, object>? apply;
    private Guid applied;
    private int appliedStacks = -1;
    private int lastTriedStacks = -1;
    private long nextApply;
    private bool warned;

    public MoodleStatus(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Tick(CurseType? curse, string description, int stacks, float hunger)
    {
        if (!plugin.Configuration.CurseMoodles || curse == null || !IsLoaded())
        {
            Clear();
            return;
        }

        if (stacks < 1)
            stacks = 1;
        if (stacks > 10)
            stacks = 10;
        var id = Ids[(int)curse.Value];
        var now = Environment.TickCount64;
        var changed = applied == id && appliedStacks != stacks;
        if (applied == id && !changed && now < nextApply)
            return;
        if (applied == Guid.Empty && lastTriedStacks == stacks && now < nextApply)
            return;
        if (applied != Guid.Empty && (applied != id || changed))
            RemoveApplied();
        lastTriedStacks = stacks;
        if (Apply(curse.Value, description, stacks, hunger))
        {
            applied = id;
            appliedStacks = stacks;
        }
        nextApply = now + 5000;
    }

    public void Clear()
    {
        if (applied == Guid.Empty)
            return;
        var id = applied;
        applied = Guid.Empty;
        appliedStacks = -1;
        lastTriedStacks = -1;
        nextApply = 0;
        Remove(id);
    }

    private void RemoveApplied()
    {
        if (applied == Guid.Empty)
            return;
        var id = applied;
        applied = Guid.Empty;
        appliedStacks = -1;
        Remove(id);
    }

    private void Remove(Guid id)
    {
        try
        {
            var player = Plugin.ObjectTable.LocalPlayer;
            if (player == null)
                return;
            remove ??= Plugin.PluginInterface.GetIpcSubscriber<List<Guid>, nint, object>(RemoveName);
            remove.InvokeAction(new List<Guid> { id }, player.Address);
        }
        catch (Exception ex)
        {
            Warn(ex);
        }
    }

    private bool Apply(CurseType curse, string description, int stacks, float hunger)
    {
        try
        {
            var player = Plugin.ObjectTable.LocalPlayer;
            if (player == null)
                return false;
            apply ??= Plugin.PluginInterface.GetIpcSubscriber<MoodlePayload, nint, object>(ApplyName);
            var index = (int)curse;
            var configuration = plugin.Configuration;
            var title = configuration.CurseTitle(index);
            if (string.IsNullOrWhiteSpace(title))
                title = CurseController.Name(curse);
            if (curse == CurseType.AetherStarved)
            {
                var percent = (int)MathF.Round(hunger);
                if (percent < 0)
                    percent = 0;
                if (percent > 100)
                    percent = 100;
                title += " (" + percent + "%)";
            }
            MoodlePayload payload = (
                StatusVersion,
                Ids[index],
                configuration.CurseIcon(index),
                title,
                description,
                "",
                -1,
                configuration.CurseFrame(index),
                stacks,
                0,
                0,
                Guid.Empty,
                0,
                Applier(player),
                "",
                false);
            apply.InvokeAction(payload, player.Address);
            return true;
        }
        catch (Exception ex)
        {
            Warn(ex);
            return false;
        }
    }

    public static bool IsLoaded()
    {
        try
        {
            foreach (var installed in Plugin.PluginInterface.InstalledPlugins)
            {
                if (!string.Equals(installed.InternalName, "Moodles", StringComparison.OrdinalIgnoreCase))
                    continue;
                return installed.IsLoaded;
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger.Debug(ex, "Could not check whether Moodles is installed");
        }
        return false;
    }

    private static string Applier(IGameObject player)
    {
        if (player is not IPlayerCharacter character)
            return "Size Change Revamped";
        var name = character.Name.TextValue.Trim();
        var world = "";
        try
        {
            world = character.HomeWorld.Value.Name.ExtractText().Trim();
        }
        catch
        {
            world = "";
        }
        if (name.Length == 0)
            return "Size Change Revamped";
        return world.Length == 0 ? name : name + "@" + world;
    }

    private void Warn(Exception ex)
    {
        if (warned)
            return;
        warned = true;
        Plugin.Logger.Warning(ex, "Moodles did not take the curse status");
    }
}
