using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using SizeChange.Sync;

namespace SizeChange.Windows;

public class ConfigWindow : Window, IDisposable
{
    private readonly Plugin plugin;
    private readonly Configuration configuration;
    private string importSecret = "";
    private bool showImport;
    private bool confirmRotate;
    private string addPair = "";
    private string? confirmRemove;
    public const float MINIMUM_SPEED = 0.00001f;
    public bool SelectChangelog;

    public ConfigWindow(Plugin plugin) : base("Size Change Revamped")
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(460, 380),
            MaximumSize = new Vector2(760, 720),
        };

        this.plugin = plugin;
        configuration = plugin.Configuration;
    }

    public void Dispose() { }

    public override void Draw()
    {
        if (!ImGui.BeginTabBar("SizeChangeRevampedTabs"))
            return;

        if (ImGui.BeginTabItem("General"))
        {
            DrawGeneral();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Gimmicks"))
        {
            DrawGimmicks();
            ImGui.EndTabItem();
        }

        if (configuration.Sync && ImGui.BeginTabItem("Sync"))
        {
            plugin.Sync.NotifyOwnedListVisible();
            DrawSync();
            ImGui.EndTabItem();
        }

        var changelogFlags = SelectChangelog ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        if (ImGui.BeginTabItem("Changelog", changelogFlags))
        {
            SelectChangelog = false;
            DrawChangelog();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawGeneral()
    {
        var speed = configuration.Speed * 100f;
        var sync = configuration.Sync;

        if (ImGui.DragFloat("Speed", ref speed, 0.1f, MINIMUM_SPEED, 25.0f))
        {
            speed = Math.Clamp(speed, MINIMUM_SPEED, 25.0f);
            configuration.Speed = speed / 100f;
            configuration.Save();
        }

        if (ImGui.Checkbox("Sync", ref sync))
        {
            configuration.Sync = sync;
            configuration.Save();
            plugin.Sync.SetEnabled(sync);
        }

        if (ImGui.Button("Defaults"))
        {
            configuration.AlterAnyone = false;
            configuration.MinScaleMultiplier = 0.1f;
            configuration.MaxScaleMultiplier = 1.0f;
            configuration.Speed = 2.0f / 100f;
            configuration.Enable = true;
            configuration.OnlyActiveInCombat = false;
            configuration.GrowFromDamage = false;
            configuration.Save();
        }

        ImGui.Text("This plugin is disabled in PVP.");
    }

    private static bool GimmickHeader(string id, string title, ref bool on)
    {
        var changed = ImGui.Checkbox("##" + id, ref on);
        ImGui.SameLine();
        ImGui.Text(title);
        return changed;
    }

    private void DrawGimmicks()
    {
        var enable = configuration.Enable;
        var alterAnyone = configuration.AlterAnyone;
        var growFromDamage = configuration.GrowFromDamage;
        var onlyActiveInCombat = configuration.OnlyActiveInCombat;
        var minScaleMultiplier = configuration.MinScaleMultiplier;
        var maxScaleMultiplier = configuration.MaxScaleMultiplier;

        if (GimmickHeader("hpDeterminesSize", "HP Determines Size", ref enable))
        {
            configuration.Enable = enable;
            configuration.Save();
        }

        ImGui.Indent();
        ImGui.BeginDisabled(!enable);

        if (ImGui.Checkbox("Grow From Damage", ref growFromDamage))
        {
            configuration.GrowFromDamage = growFromDamage;
            configuration.Save();
        }
        ImGui.SameLine();
        ImGui.TextDisabled("(grow instead of shrink as HP drops)");

        if (ImGui.DragFloat("Minimum Size Multiplier", ref minScaleMultiplier, 0.01F, 0.01F, 1.00F))
        {
            if (minScaleMultiplier > 1.00F) minScaleMultiplier = 1.00F;
            configuration.MinScaleMultiplier = minScaleMultiplier;
            configuration.Save();
        }

        if (growFromDamage && ImGui.DragFloat("Maximum Size Multiplier", ref maxScaleMultiplier, 0.1F, 0.01F, 10.00F))
        {
            if (maxScaleMultiplier < 1.00F) maxScaleMultiplier = 1.00F;
            configuration.MaxScaleMultiplier = maxScaleMultiplier;
            configuration.Save();
        }

        if (ImGui.Checkbox("Only Active in Combat", ref onlyActiveInCombat))
        {
            configuration.OnlyActiveInCombat = onlyActiveInCombat;
            configuration.Save();
        }

        if (ImGui.Checkbox("Scale Anyone", ref alterAnyone))
        {
            configuration.AlterAnyone = alterAnyone;
            configuration.Save();
        }
        ImGui.SameLine();
        ImGui.TextDisabled("(other players too)");

        ImGui.EndDisabled();
        ImGui.Unindent();
    }

    private void DrawSync()
    {
#if DEBUG
        var local = configuration.UseLocalSync;
        if (ImGui.Checkbox("Use local WSL server", ref local))
            plugin.UseLocalSyncServer(local);
        ImGui.TextDisabled(local ? "http://127.0.0.1:8787" : configuration.SyncApiBase);
        ImGui.Separator();
#endif
        plugin.Sync.NotifyPairsVisible();
        var statusText = SyncStatusText(plugin.Sync.Status);
        ImGui.Text("Sync status: " + statusText);
        if (!string.IsNullOrEmpty(plugin.Sync.LastError))
            ImGui.TextWrapped(plugin.Sync.LastError);

        ImGui.Separator();
        ImGui.Text("Characters on this account");
        var owned = plugin.Sync.OwnedSnapshot();
        if (owned.Length == 0)
        {
            ImGui.TextDisabled("None yet.");
        }
        else
        {
            foreach (var row in owned)
            {
                var key = row.CharId.ToString();
                var name = configuration.KnownCharacters != null && configuration.KnownCharacters.TryGetValue(key, out var known)
                    ? known
                    : "Another character";
                var here = row.CharId == plugin.Sync.LocalCharId ? " (this character)" : "";
                var verified = row.Verified ? "verified" : "unverified";
                ImGui.BulletText(name + here + " — " + verified);
            }
        }

        DrawVerify(owned);

        DrawPairs();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Text("Account Management");

        if (ImGui.Button("Copy account ID"))
            plugin.Sync.CopySecretToClipboard(text => ImGui.SetClipboardText(text));
        ImGui.SameLine();
        if (ImGui.Button("Release character"))
            plugin.Sync.RequestRelease();

        if (!showImport && ImGui.Button("Import account ID"))
            showImport = true;
        if (!showImport && !confirmRotate)
            ImGui.SameLine();
        if (!confirmRotate && ImGui.Button("Rotate account ID"))
            confirmRotate = true;

        if (showImport)
        {
            ImGui.TextWrapped("Paste the account ID from your other PC.");
            ImGui.InputText("Account ID", ref importSecret, 80);
            if (ImGui.Button("Import"))
            {
                plugin.Sync.RequestImport(importSecret);
                importSecret = "";
                showImport = false;
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel import"))
            {
                importSecret = "";
                showImport = false;
            }
        }
        if (confirmRotate)
        {
            ImGui.TextWrapped("Rotating signs out every PC using the current account ID.");
            if (ImGui.Button("Confirm rotate"))
            {
                plugin.Sync.RequestRotate();
                confirmRotate = false;
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel rotate"))
                confirmRotate = false;
        }
    }

    private void DrawPairs()
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Text("Pairs");
        ImGui.TextWrapped("Only people you pair with, who also pair with you, can see your scale.");

        var requests = plugin.Sync.RequestsSnapshot();
        if (requests.Length > 0)
        {
            ImGui.Text("Pair requests");
            foreach (var request in requests)
            {
                var who = string.IsNullOrWhiteSpace(request.Name) ? "Someone" : request.Name.Trim();
                if (!string.IsNullOrWhiteSpace(request.World))
                    who += " @ " + request.World.Trim();
                ImGui.Text(who);
                ImGui.SameLine();
                if (ImGui.Button("Accept##" + request.Id))
                    plugin.Sync.RequestAccept(request.Id);
                ImGui.SameLine();
                if (ImGui.Button("Decline##" + request.Id))
                    plugin.Sync.RequestDecline(request.Id);
            }
        }

        var notice = plugin.Sync.PairNotice;
        if (!string.IsNullOrEmpty(notice))
            ImGui.TextWrapped(notice);

        var code = plugin.Sync.PairCode;
        ImGui.Text("Your pair code: " + (string.IsNullOrEmpty(code) ? "..." : code));
        if (!string.IsNullOrEmpty(code) && ImGui.Button("Copy pair code"))
            ImGui.SetClipboardText(code);

        ImGui.InputText("Add pair", ref addPair, 16);
        ImGui.SameLine();
        if (ImGui.Button("Add") && !string.IsNullOrWhiteSpace(addPair))
        {
            plugin.Sync.RequestAddPair(addPair);
            addPair = "";
        }

        foreach (var row in plugin.Sync.PairsSnapshot())
        {
            var note = configuration.PairNotes != null && configuration.PairNotes.TryGetValue(row.Code, out var saved) ? saved : "";
            ImGui.SetNextItemWidth(160);
            if (ImGui.InputText("Name##" + row.Code, ref note, 40))
            {
                configuration.PairNotes ??= new();
                if (string.IsNullOrWhiteSpace(note))
                    configuration.PairNotes.Remove(row.Code);
                else
                    configuration.PairNotes[row.Code] = note.Trim();
                configuration.Save();
            }
            ImGui.SameLine();
            ImGui.Text(row.Code);
            ImGui.SameLine();
            ImGui.TextDisabled(PairStatus(row));
            ImGui.SameLine();
            if (ImGui.Button((row.PausedByMe ? "Resume##" : "Pause##") + row.Code))
                plugin.Sync.RequestPause(row.Code, !row.PausedByMe);
            ImGui.SameLine();
            if (confirmRemove == row.Code)
            {
                if (ImGui.Button("Confirm remove##" + row.Code))
                {
                    plugin.Sync.RequestRemovePair(row.Code);
                    confirmRemove = null;
                }
            }
            else if (ImGui.Button("Remove##" + row.Code))
            {
                confirmRemove = row.Code;
            }
        }
    }

    private static string SyncStatusText(SyncStatus status) => status switch
    {
        SyncStatus.Off => "Off",
        SyncStatus.NeedSecret => "Need account ID",
        SyncStatus.Connecting => "Connecting",
        SyncStatus.Claiming => "Claiming this character",
        SyncStatus.InUse => "This character is already in use",
        SyncStatus.Reclaiming => "Waiting on Lodestone",
        SyncStatus.Verifying => "Checking Lodestone",
        SyncStatus.Live => "Live",
        _ => status.ToString(),
    };

    private static string PairStatus(PairInfo row)
    {
        if (row.PausedByMe && row.PausedByThem)
            return "Paused";
        if (row.PausedByMe)
            return "Paused by you";
        if (row.PausedByThem)
            return "Paused by them";
        if (!row.Mutual)
            return "Waiting for them to add you";
        return row.Online ? "Paired, online" : "Paired, offline";
    }

    private void DrawVerify(OwnedCharacter[] owned)
    {
        var status = plugin.Sync.Status;
        var pending = plugin.Sync.PendingCode;
        var inUse = status == SyncStatus.InUse || status == SyncStatus.Reclaiming;

        var localId = plugin.Sync.LocalCharId;
        var unverified = false;
        foreach (var row in owned)
        {
            if (row.CharId == localId && localId != 0)
                unverified = !row.Verified;
        }

        if (!inUse && !unverified && pending == null)
            return;

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Text("Verify this character");
        if (inUse)
            ImGui.TextWrapped("This character is already in use on another account. Verify it through Lodestone to move it here.");
        else
            ImGui.TextWrapped("Sync works without this. Verifying proves the character is yours on Lodestone, so it can move to a new account later.");

        if (pending == null)
        {
            if (ImGui.Button("Get Lodestone code"))
                plugin.Sync.RequestReclaim();
        }
        else
        {
            ImGui.TextWrapped("Paste this code into your Lodestone character bio, then click Verify.");
            ImGui.Text(pending);
            if (ImGui.Button("Copy code"))
                ImGui.SetClipboardText(pending);
            ImGui.SameLine();
            if (ImGui.Button("Verify"))
                plugin.Sync.RequestVerify();
        }

        if (inUse && ImGui.Button("Try claim again"))
            plugin.Sync.RequestRetry();
    }

    private static void DrawChangelog()
    {
        foreach (var entry in Changelog.Entries)
        {
            ImGui.Text(entry.Version);
            foreach (var note in entry.Notes)
                ImGui.BulletText(note);
            ImGui.Spacing();
        }
    }
}
