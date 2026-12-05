using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Interface.ImGuiNotification;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using SizeChange.Sync;

namespace SizeChange.Gimmicks;

internal sealed class SizeTheft
{
    private const long AnswerMs = 30_000;
    private const long PromptMs = 25_000;
    private const float MinMove = 0.0001f;

    private readonly Plugin plugin;
    private readonly List<Outgoing> outgoing = new();
    private uint nextRequest = 1;
    private Incoming? pending;
    private long stealReadyAt;
    private long giftReadyAt;
    private long sendReadyAt;

    public SizeTheft(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public bool HasPrompt => pending != null;

    private bool TheftAllowed => !Plugin.ClientState.IsPvP && plugin.Configuration.TheftEnabled;

    public string PromptText => pending?.Text ?? "";

    public void Tick()
    {
        var now = Environment.TickCount64;
        for (var i = outgoing.Count - 1; i >= 0; i--)
        {
            if (now < outgoing[i].Expires)
                continue;
            Notify("No answer from " + outgoing[i].Name + ".");
            outgoing.RemoveAt(i);
        }

        if (pending != null && (now >= pending.Expires || !TheftAllowed))
            Decline();

        while (plugin.Sync.Actions.TryDequeue(out var action))
            Receive(action);
    }

    public unsafe void Command(bool steal, string args)
    {
        if (Plugin.ClientState.IsPvP)
        {
            Notify("Size theft is off in PvP.");
            return;
        }
        if (!plugin.Configuration.TheftEnabled)
        {
            Notify("Turn on Size Theft in the Gimmicks tab.");
            return;
        }
        if (plugin.Sync.Status != SyncStatus.Live)
        {
            Notify("Size sync isn't connected.");
            return;
        }
        if (!TryPercent(args, out var percent))
        {
            Notify(steal ? "Use /steal 1-99, or /steal for the default." : "Use /gift 1-99, or /gift for the default.");
            return;
        }

        var now = Environment.TickCount64;
        if (now < sendReadyAt)
        {
            Notify("Size theft is on cooldown.");
            return;
        }

        var target = Plugin.TargetManager.Target as IPlayerCharacter;
        var self = Plugin.ObjectTable.LocalPlayer;
        if (target == null || self == null)
        {
            Notify("Target a synced player.");
            return;
        }

        var selfId = ((Character*)self.Address)->ContentId;
        var targetId = ((Character*)target.Address)->ContentId;
        if (targetId == 0 || targetId == selfId)
        {
            Notify("Target a synced player.");
            return;
        }

        var targetChar = CharacterId.FromContentId(targetId);
        if (!plugin.TrySyncedScale(targetChar, out var targetScale) || targetScale <= MinMove)
        {
            Notify("That player isn't a synced pair.");
            return;
        }

        var mine = plugin.Director.Current;
        var basis = steal ? targetScale : mine;
        var amount = basis * percent / 100f;
        if (amount <= MinMove)
        {
            Notify(steal ? "There is no size to grow." : "There is no size to shrink.");
            return;
        }

        var name = target.Name.TextValue.Trim();
        if (name.Length == 0)
            name = "them";
        var request = nextRequest++;
        if (nextRequest == 0)
            nextRequest = 1;
        var tribute = !steal && plugin.Configuration.TributeGrowth;
        outgoing.Add(new Outgoing(request, steal, name, targetChar, amount, tribute, now + AnswerMs));
        sendReadyAt = now + (long)(plugin.Configuration.TheftSendCooldownSeconds * 1000f);
        plugin.Sync.SendAction(request, CharacterId.FromContentId(selfId), targetChar, steal ? SyncProtocol.KindSteal : SyncProtocol.KindGift, SyncProtocol.ReasonNone, amount, self.Name.TextValue);
    }

    public void Accept()
    {
        if (pending == null)
            return;
        var incoming = pending;
        pending = null;
        ApplyIncoming(incoming, allow: true);
    }

    public void Decline()
    {
        if (pending == null)
            return;
        var incoming = pending;
        pending = null;
        Reply(incoming, SyncProtocol.KindDeclined, SyncProtocol.ReasonNone, 0f);
    }

    private void Receive(SyncProtocol.Action action)
    {
        if (action.Kind is SyncProtocol.KindApplied or SyncProtocol.KindDeclined or SyncProtocol.KindRefused)
        {
            FinishOutgoing(action);
            return;
        }
        if (action.Kind is not (SyncProtocol.KindSteal or SyncProtocol.KindGift))
            return;

        var steal = action.Kind == SyncProtocol.KindSteal;
        var name = NameFor(action.FromChar, action.Name);
        if (!TheftAllowed)
        {
            Reply(action, SyncProtocol.KindRefused, SyncProtocol.ReasonNotAllowed, 0f);
            return;
        }

        var consent = steal ? plugin.Configuration.StealConsent : plugin.Configuration.GiftConsent;
        if (consent == 0)
        {
            Reply(action, SyncProtocol.KindRefused, SyncProtocol.ReasonNotAllowed, 0f);
            return;
        }

        var now = Environment.TickCount64;
        var ready = steal ? stealReadyAt : giftReadyAt;
        if (now < ready)
        {
            Reply(action, SyncProtocol.KindRefused, SyncProtocol.ReasonCooldown, 0f);
            return;
        }

        var incoming = new Incoming(action, name, Prompt(action, name, steal), now + PromptMs);
        if (consent == 2)
        {
            ApplyIncoming(incoming, allow: true);
            return;
        }
        if (pending != null)
        {
            Reply(action, SyncProtocol.KindRefused, SyncProtocol.ReasonBusy, 0f);
            return;
        }
        pending = incoming;
    }

    private void FinishOutgoing(SyncProtocol.Action action)
    {
        Outgoing? match = null;
        for (var i = 0; i < outgoing.Count; i++)
        {
            if (outgoing[i].RequestId != action.RequestId || outgoing[i].TargetChar != action.FromChar)
                continue;
            match = outgoing[i];
            outgoing.RemoveAt(i);
            break;
        }
        if (match == null)
            return;

        var name = match.Name;
        if (action.Kind == SyncProtocol.KindDeclined)
        {
            Notify(name + " declined.");
            return;
        }
        if (action.Kind == SyncProtocol.KindRefused)
        {
            Notify(action.Reason switch
            {
                SyncProtocol.ReasonBusy => name + " is busy.",
                SyncProtocol.ReasonCooldown => name + " is on cooldown.",
                _ => name + (match.Steal ? " does not allow stealing." : " does not allow gifts."),
            });
            return;
        }

        var amount = MathF.Min(action.Amount, match.Amount);
        if (!(amount > MinMove))
        {
            Notify(match.Tribute ? "They didn't grow." : match.Steal ? "You didn't grow." : "You didn't shrink.");
            return;
        }
        var shown = amount;
        if (!match.Tribute)
        {
            var signed = match.Steal ? amount : -amount;
            var applied = plugin.Director.ApplyTheft(signed);
            shown = MathF.Abs(applied);
            if (shown <= MinMove)
            {
                Notify("Your size limit stopped the change.");
                return;
            }
        }
        Notify(match.Steal
            ? "Stole " + shown.ToString("0.00") + " size from " + name + "."
            : "Gifted " + shown.ToString("0.00") + " size to " + name + ".");
    }

    private void ApplyIncoming(Incoming incoming, bool allow)
    {
        if (!allow)
        {
            Reply(incoming.Action, SyncProtocol.KindDeclined, SyncProtocol.ReasonNone, 0f);
            return;
        }
        if (!TheftAllowed)
        {
            Reply(incoming.Action, SyncProtocol.KindRefused, SyncProtocol.ReasonNotAllowed, 0f);
            return;
        }

        var steal = incoming.Action.Kind == SyncProtocol.KindSteal;
        var current = plugin.Director.Current;
        var capPercent = steal ? plugin.Configuration.StealMaxPercent : plugin.Configuration.GiftMaxPercent;
        var cap = current * capPercent / 100f;
        var amount = incoming.Action.Amount;
        if (amount > cap)
            amount = cap;
        var signed = steal ? -amount : amount;
        var applied = plugin.Director.ApplyTheft(signed);
        var moved = MathF.Abs(applied);
        if (moved <= MinMove)
        {
            Reply(incoming.Action, SyncProtocol.KindApplied, SyncProtocol.ReasonNone, 0f);
            return;
        }

        var now = Environment.TickCount64;
        var cooldown = steal ? plugin.Configuration.StealCooldownSeconds : plugin.Configuration.GiftCooldownSeconds;
        if (steal)
            stealReadyAt = now + (long)(cooldown * 1000f);
        else
            giftReadyAt = now + (long)(cooldown * 1000f);
        Reply(incoming.Action, SyncProtocol.KindApplied, SyncProtocol.ReasonNone, moved);
        Notify(steal
            ? incoming.Name + " stole " + moved.ToString("0.00") + " size."
            : incoming.Name + " gifted you " + moved.ToString("0.00") + " size.");
    }

    private void Reply(Incoming incoming, byte kind, byte reason, float amount) => Reply(incoming.Action, kind, reason, amount);

    private void Reply(SyncProtocol.Action action, byte kind, byte reason, float amount)
    {
        var self = plugin.LocalContentId();
        if (self == 0)
            return;
        plugin.Sync.SendAction(action.RequestId, CharacterId.FromContentId(self), action.FromChar, kind, reason, amount);
    }

    private string Prompt(SyncProtocol.Action action, string name, bool steal)
    {
        var current = plugin.Director.Current;
        if (steal && current > MinMove)
        {
            var percent = (int)MathF.Round(action.Amount / current * 100f);
            if (percent < 1)
                percent = 1;
            return name + " wants to steal " + percent + "% of your size.";
        }
        if (!steal && plugin.TrySyncedScale(action.FromChar, out var theirs) && theirs > MinMove)
        {
            var percent = (int)MathF.Round(action.Amount / theirs * 100f);
            if (percent < 1)
                percent = 1;
            return name + " wants to gift you " + percent + "% of their size.";
        }
        return name + " wants to gift you " + action.Amount.ToString("0.00") + " size.";
    }

    private unsafe string NameFor(ulong charId, string claimed)
    {
        foreach (var player in Plugin.ObjectTable.PlayerObjects)
        {
            if (player == null)
                continue;
            var contentId = ((Character*)player.Address)->ContentId;
            if (contentId == 0 || CharacterId.FromContentId(contentId) != charId)
                continue;
            var loaded = player.Name.TextValue.Trim();
            if (loaded.Length > 0)
                return loaded;
        }
        if (plugin.Configuration.KnownCharacters.TryGetValue(charId.ToString(), out var known) && !string.IsNullOrWhiteSpace(known))
        {
            var at = known.IndexOf(" @ ", StringComparison.Ordinal);
            return at > 0 ? known[..at] : known.Trim();
        }
        var sent = System.Text.Encoding.UTF8.GetString(SyncProtocol.NameBytes(claimed));
        return sent.Length > 0 ? sent : "Someone";
    }

    private bool TryPercent(string args, out float percent)
    {
        percent = plugin.Configuration.TheftDefaultPercent;
        if (string.IsNullOrWhiteSpace(args))
            return percent >= 1f && percent <= 99f;
        if (!float.TryParse(args.Trim(), out percent))
            return false;
        return percent >= 1f && percent <= 99f && MathF.Abs(percent - MathF.Round(percent)) < 0.001f;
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

    private sealed class Outgoing
    {
        public Outgoing(uint requestId, bool steal, string name, ulong targetChar, float amount, bool tribute, long expires)
        {
            RequestId = requestId;
            Steal = steal;
            Name = name;
            TargetChar = targetChar;
            Amount = amount;
            Tribute = tribute;
            Expires = expires;
        }

        public uint RequestId { get; }
        public bool Steal { get; }
        public string Name { get; }
        public ulong TargetChar { get; }
        public float Amount { get; }
        public bool Tribute { get; }
        public long Expires { get; }
    }

    private sealed class Incoming
    {
        public Incoming(SyncProtocol.Action action, string name, string text, long expires)
        {
            Action = action;
            Name = name;
            Text = text;
            Expires = expires;
        }

        public SyncProtocol.Action Action { get; }
        public string Name { get; }
        public string Text { get; }
        public long Expires { get; }
    }
}
