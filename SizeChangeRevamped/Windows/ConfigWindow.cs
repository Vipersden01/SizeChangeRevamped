using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Windowing;
using SizeChange.Gimmicks;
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
    private bool confirmDefaults = true;
    private readonly Dictionary<string, string> renameDrafts = new();
    public const float MINIMUM_SPEED = 0.00001f;
    public bool SelectChangelog;

    public ConfigWindow(Plugin plugin) : base("Size Change Revamped")
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(460, 380),
            MaximumSize = new Vector2(760, 900),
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

        if (ImGui.BeginTabItem("Customization"))
        {
            DrawCustomization();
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

    private static void TabIntro(string text)
    {
        Hint(text);
        ImGui.Separator();
    }

    private void DrawGeneral()
    {
        TabIntro("General settings for Size Change");
        var speed = configuration.Speed * 100f;
        var sync = configuration.Sync;

        ImGui.SetNextItemWidth(160f);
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

        ImGui.Spacing();
        DrawSizeLimits();
        ImGui.Spacing();

        if (ImGui.Button("Defaults"))
        {
            confirmDefaults = true;
            ImGui.OpenPopup("Reset settings");
        }
        ImGui.SameLine();
        ImGui.TextDisabled("Reset all settings to default");
        if (ImGui.BeginPopupModal("Reset settings", ref confirmDefaults, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.Text("Reset all settings to default?");
            if (ImGui.Button("Reset"))
            {
                ResetSettings();
                confirmDefaults = false;
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
            {
                confirmDefaults = false;
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }

        ImGui.TextDisabled("This plugin is disabled in PVP.");
    }

    private static bool ToggleSection(string id, string title, string? note, ref bool on, out bool open, string? hover = null)
    {
        var changed = ImGui.Checkbox("##" + id, ref on);
        Tip(hover);
        ImGui.SameLine();
        open = ImGui.TreeNode(title + "##" + id);
        Tip(hover);
        if (!string.IsNullOrEmpty(note))
        {
            ImGui.SameLine();
            ImGui.TextDisabled(note);
            Tip(hover);
        }
        return changed;
    }

    private static void Tip(string? text)
    {
        if (!string.IsNullOrEmpty(text) && ImGui.IsItemHovered())
            ImGui.SetTooltip(text);
    }

    private static bool Choice(string label, ref int current, string[] items, string[] tips)
    {
        var changed = false;
        var preview = current >= 0 && current < items.Length ? items[current] : "";
        if (!ImGui.BeginCombo(label, preview))
            return false;
        for (var i = 0; i < items.Length; i++)
        {
            if (ImGui.Selectable(items[i], i == current))
            {
                current = i;
                changed = true;
            }
            if (i < tips.Length)
                Tip(tips[i]);
        }
        ImGui.EndCombo();
        return changed;
    }

    private static void Hint(string text)
    {
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
        ImGui.TextDisabled(text);
        ImGui.PopTextWrapPos();
    }

    private void DrawGimmicks()
    {
        TabIntro("Various gimmicks to augment how your size behaves!");
        var bar = MathF.Max(160f, ImGui.GetContentRegionAvail().X * 0.55f);
        ImGui.PushItemWidth(bar);
        DrawAetherSiphon();
        ImGui.Spacing();
        DrawOverAspected();
        ImGui.Spacing();
        DrawCurses();
        ImGui.Spacing();
        DrawSizeTheft();
        ImGui.Spacing();

        var enable = configuration.Enable;
        var alterAnyone = configuration.AlterAnyone;
        var growFromDamage = configuration.GrowFromDamage;
        var onlyActiveInCombat = configuration.OnlyActiveInCombat;
        var minScaleMultiplier = configuration.MinScaleMultiplier;
        var maxScaleMultiplier = configuration.MaxScaleMultiplier;

        if (ToggleSection("hpDeterminesSize", "HP Determines Size", null, ref enable, out var openHp, "Your size follows your health."))
        {
            configuration.Enable = enable;
            configuration.Save();
        }
        if (!openHp)
        {
            ImGui.PopItemWidth();
            return;
        }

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
        ImGui.TreePop();
        ImGui.PopItemWidth();
    }

    private void ResetSettings()
    {
        configuration.AlterAnyone = false;
        configuration.Speed = 0.01f;
        configuration.MinScaleMultiplier = 0.1f;
        configuration.MaxScaleMultiplier = 1f;
        configuration.OnlyActiveInCombat = false;
        configuration.Enable = true;
        configuration.GrowFromDamage = false;
        configuration.SizeLimitEnabled = false;
        configuration.SizeLimitMin = 0.1f;
        configuration.SizeLimitMax = 10f;
        configuration.TheftEnabled = false;
        configuration.StealConsent = 1;
        configuration.StealMaxPercent = 20f;
        configuration.StealCooldownSeconds = 30f;
        configuration.GiftConsent = 1;
        configuration.GiftMaxPercent = 20f;
        configuration.GiftCooldownSeconds = 30f;
        configuration.TheftDefaultPercent = 5f;
        configuration.TheftSendCooldownSeconds = 10f;
        configuration.TributeGrowth = false;
        configuration.AetherSiphon = false;
        configuration.AetherSiphonKillPercent = 0.5f;
        configuration.AetherSiphonBossPercent = 5f;
        configuration.AetherSiphonDutyOnly = false;
        configuration.AetherSiphonRequireTarget = false;
        configuration.AetherSiphonFade = 0;
        configuration.AetherSiphonFadeSeconds = 60f;
        configuration.OverAspected = false;
        configuration.OverAspectedPercent = 2f;
        configuration.OverAspectedMaxBuffs = 10;
        configuration.OverAspectedVuln = false;
        configuration.OverAspectedVulnPercent = 5f;
        configuration.Curses = false;
        configuration.CurseAssignment = 0;
        configuration.CurseChosen = 0;
        configuration.CurseRate = 5f;
        configuration.CurseRateMin = 2f;
        configuration.CurseRateMax = 8f;
        configuration.CurseIntensity = 5f;
        configuration.CurseIntensityMin = 2f;
        configuration.CurseIntensityMax = 8f;
        configuration.CursePulseMin = 5f;
        configuration.CursePulseMax = 20f;
        configuration.CurseEnd = 0;
        configuration.CurseMoodles = false;
        configuration.Save();
    }

    private void DrawSizeLimits()
    {
        var enabled = configuration.SizeLimitEnabled;
        if (ToggleSection("sizeLimits", "Limit size", null, ref enabled, out var open, "Caps your size, from commands and from gimmicks."))
        {
            configuration.SizeLimitEnabled = enabled;
            configuration.Save();
        }
        if (!open)
            return;

        var bar = MathF.Max(160f, ImGui.GetContentRegionAvail().X * 0.55f);
        ImGui.PushItemWidth(bar);
        ImGui.BeginDisabled(!enabled);
        var min = configuration.SizeLimitMin;
        var max = configuration.SizeLimitMax;
        if (ImGui.DragFloat("Minimum size", ref min, 0.01f, 0.01f, 100f))
        {
            configuration.SizeLimitMin = min;
            configuration.Save();
        }
        if (ImGui.DragFloat("Maximum size", ref max, 0.01f, 0.01f, 100f))
        {
            configuration.SizeLimitMax = max;
            configuration.Save();
        }
        ImGui.EndDisabled();
        ImGui.PopItemWidth();
        ImGui.TreePop();
    }

    private void DrawAetherSiphon()
    {
        var enabled = configuration.AetherSiphon;
        if (ToggleSection("aetherSiphon", "Aether Siphon", null, ref enabled, out var open, "Grow a little each time something dies near you."))
        {
            configuration.AetherSiphon = enabled;
            configuration.Save();
        }
        if (!open)
            return;

        ImGui.BeginDisabled(!enabled);

        var kill = configuration.AetherSiphonKillPercent;
        var boss = configuration.AetherSiphonBossPercent;
        if (ImGui.DragFloat("Growth per kill (%)", ref kill, 0.1f, 0f, 100f))
        {
            configuration.AetherSiphonKillPercent = Math.Max(0f, kill);
            configuration.Save();
        }
        if (ImGui.DragFloat("Growth per boss (%)", ref boss, 0.1f, 0f, 100f))
        {
            configuration.AetherSiphonBossPercent = Math.Max(0f, boss);
            configuration.Save();
        }

        var dutyOnly = configuration.AetherSiphonDutyOnly;
        if (ImGui.Checkbox("Only in duties", ref dutyOnly))
        {
            configuration.AetherSiphonDutyOnly = dutyOnly;
            configuration.Save();
        }

        var requireTarget = configuration.AetherSiphonRequireTarget;
        if (ImGui.Checkbox("Only enemies that targeted your party", ref requireTarget))
        {
            configuration.AetherSiphonRequireTarget = requireTarget;
            configuration.Save();
        }

        var fade = configuration.AetherSiphonFade;
        string[] fadeModes = { "Keep the size", "Fade back", "Reset when the duty ends" };
        if (ImGui.Combo("After gaining size", ref fade, fadeModes, fadeModes.Length))
        {
            configuration.AetherSiphonFade = fade;
            configuration.Save();
        }

        if (fade == 1)
        {
            var seconds = configuration.AetherSiphonFadeSeconds;
            if (ImGui.DragFloat("Fade time (seconds)", ref seconds, 1f, 5f, 600f))
            {
                configuration.AetherSiphonFadeSeconds = seconds;
                configuration.Save();
            }
        }

        ImGui.EndDisabled();
        ImGui.TreePop();
    }

    private void DrawOverAspected()
    {
        var enabled = configuration.OverAspected;
        if (ToggleSection("overAspected", "Over-aspected", null, ref enabled, out var open, "Grow while buffs are on you."))
        {
            configuration.OverAspected = enabled;
            configuration.Save();
        }
        if (!open)
            return;

        ImGui.BeginDisabled(!enabled);

        var percent = configuration.OverAspectedPercent;
        if (ImGui.DragFloat("Growth per buff (%)", ref percent, 0.1f, 0f, 100f))
        {
            configuration.OverAspectedPercent = Math.Max(0f, percent);
            configuration.Save();
        }

        var maxBuffs = configuration.OverAspectedMaxBuffs;
        if (ImGui.DragInt("Most buffs counted", ref maxBuffs, 0.1f, 0, 30))
        {
            configuration.OverAspectedMaxBuffs = Math.Clamp(maxBuffs, 0, 30);
            configuration.Save();
        }

        var vuln = configuration.OverAspectedVuln;
        if (ImGui.Checkbox("Shrink from Vulnerability Up", ref vuln))
        {
            configuration.OverAspectedVuln = vuln;
            configuration.Save();
        }

        if (vuln)
        {
            var shrink = configuration.OverAspectedVulnPercent;
            if (ImGui.DragFloat("Shrink per stack (%)", ref shrink, 0.1f, 0f, 100f))
            {
                configuration.OverAspectedVulnPercent = Math.Max(0f, shrink);
                configuration.Save();
            }
        }

        ImGui.EndDisabled();
        ImGui.TreePop();
    }

    private void DrawSizeTheft()
    {
        var enabled = configuration.TheftEnabled;
        if (ToggleSection("sizeTheft", "Size Theft", null, ref enabled, out var open, "Steal or gift size with a synced pair. /steal and /gift use your current target."))
        {
            configuration.TheftEnabled = enabled;
            configuration.Save();
        }
        if (!open)
            return;

        ImGui.BeginDisabled(!enabled);
        ImGui.Text("Permissions");
        DrawTheftPermission("Others stealing from me", configuration.StealConsent, configuration.StealMaxPercent, configuration.StealCooldownSeconds, true);
        DrawTheftPermission("Others gifting to me", configuration.GiftConsent, configuration.GiftMaxPercent, configuration.GiftCooldownSeconds, false);

        ImGui.Spacing();
        ImGui.Text("Sending");
        var defaultPercent = configuration.TheftDefaultPercent;
        if (ImGui.DragFloat("Default percent", ref defaultPercent, 0.1f, 1f, 99f))
        {
            configuration.TheftDefaultPercent = Math.Clamp(defaultPercent, 1f, 99f);
            configuration.Save();
        }
        Tip("Used when /steal or /gift has no number. 1 to 99.");
        var sendCooldown = configuration.TheftSendCooldownSeconds;
        if (ImGui.DragFloat("Send cooldown (seconds)", ref sendCooldown, 0.1f, 0f, 300f))
        {
            configuration.TheftSendCooldownSeconds = Math.Max(0f, sendCooldown);
            configuration.Save();
        }
        Tip("How long you wait between your own /steal and /gift.");
        var tribute = configuration.TributeGrowth;
        if (ImGui.Checkbox("Tribute growth", ref tribute))
        {
            configuration.TributeGrowth = tribute;
            configuration.Save();
        }
        Tip("A /gift grows them without taking that size from you.");
        ImGui.EndDisabled();
        ImGui.TreePop();
    }

    private void DrawTheftPermission(string label, int consent, float maxPercent, float cooldown, bool steal)
    {
        var mode = consent;
        string[] modes = { "Off", "Ask", "Auto-accept" };
        if (ImGui.Combo(label, ref mode, modes, modes.Length))
        {
            if (steal)
                configuration.StealConsent = mode;
            else
                configuration.GiftConsent = mode;
            configuration.Save();
            consent = mode;
        }
        Tip(steal
            ? "Off refuses steals. Ask shows a prompt. Auto-accept applies them."
            : "Off refuses gifts. Ask shows a prompt. Auto-accept applies them.");

        ImGui.BeginDisabled(consent == 0);
        ImGui.Indent();
        var cap = maxPercent;
        var capLabel = steal ? "Max per steal %" : "Max per gift %";
        var capMax = steal ? 99f : 10000f;
        if (ImGui.DragFloat(capLabel, ref cap, steal ? 0.1f : 10f, 1f, capMax))
        {
            cap = Math.Clamp(cap, 1f, capMax);
            if (steal)
                configuration.StealMaxPercent = cap;
            else
                configuration.GiftMaxPercent = cap;
            configuration.Save();
        }
        Tip(steal
            ? "The most one request can shrink you, as a percent of your size."
            : "The most one request can grow you, as a percent of your size. Over 100% lets a bigger character offer you much more at once.");
        var wait = cooldown;
        var waitLabel = steal ? "Steal cooldown (seconds)" : "Gift cooldown (seconds)";
        if (ImGui.DragFloat(waitLabel, ref wait, 0.1f, 0f, 300f))
        {
            wait = Math.Max(0f, wait);
            if (steal)
                configuration.StealCooldownSeconds = wait;
            else
                configuration.GiftCooldownSeconds = wait;
            configuration.Save();
        }
        Tip("How long after an accepted request before another is allowed.");
        ImGui.Unindent();
        ImGui.EndDisabled();
    }

    private void DrawCurses()
    {
        var enabled = configuration.Curses;
        if (ToggleSection("curses", "Curses", null, ref enabled, out var open, "Special size rules. A duty starts one. /curse starts or stops one outside a duty."))
        {
            configuration.Curses = enabled;
            configuration.Save();
        }
        if (!open)
            return;

        ImGui.BeginDisabled(!enabled);

        var assignment = configuration.CurseAssignment;
        string[] assignmentModes = { "Random", "Chosen" };
        string[] assignmentTips =
        {
            "Each party member gets a different curse. Rate and intensity roll between the minimum and maximum.",
            "You always get the curse you pick.",
        };
        if (Choice("Assignment", ref assignment, assignmentModes, assignmentTips))
        {
            configuration.CurseAssignment = assignment;
            configuration.Save();
        }

        if (assignment == 1)
        {
            var chosen = configuration.CurseChosen;
            string[] curses = { "Withering", "Swelling", "Unstable", "Aether Starved", "Aether Primed" };
            string[] curseTips =
            {
                "Shrinks steadily at the rate.",
                "Grows steadily at the rate.",
                "Jumps up or down by its intensity, somewhere in the pulse window.",
                "Hunger builds at the rate. Each stack drains faster, and kills feed that hunger.",
                "After a 15 second grace you start at 5 stacks. Growth comes in a small burst every few seconds, and more stacks make each burst bigger. Spells that spend MP, and attacks, bleed the stacks down.",
            };
            if (Choice("Curse", ref chosen, curses, curseTips))
            {
                configuration.CurseChosen = chosen;
                configuration.Save();
            }

            const string rateLabel = "Rate (%/min)";
            const string intensityLabel = "Intensity (%)";
            var rate = configuration.CurseRate;
            var intensity = configuration.CurseIntensity;
            if (ImGui.DragFloat(rateLabel, ref rate, 0.1f, 0f, 90f))
            {
                configuration.CurseRate = Math.Max(0f, rate);
                configuration.Save();
            }
            if (ImGui.DragFloat(intensityLabel, ref intensity, 0.1f, 0f, 90f))
            {
                configuration.CurseIntensity = Math.Max(0f, intensity);
                configuration.Save();
            }
        }
        else
        {
            const string rateMinLabel = "Rate minimum (%/min)";
            const string rateMaxLabel = "Rate maximum (%/min)";
            const string intensityMinLabel = "Intensity minimum (%)";
            const string intensityMaxLabel = "Intensity maximum (%)";
            var rateMin = configuration.CurseRateMin;
            var rateMax = configuration.CurseRateMax;
            var intensityMin = configuration.CurseIntensityMin;
            var intensityMax = configuration.CurseIntensityMax;
            if (ImGui.DragFloat(rateMinLabel, ref rateMin, 0.1f, 0f, 90f))
            {
                configuration.CurseRateMin = Math.Max(0f, rateMin);
                configuration.Save();
            }
            if (ImGui.DragFloat(rateMaxLabel, ref rateMax, 0.1f, 0f, 90f))
            {
                configuration.CurseRateMax = Math.Max(0f, rateMax);
                configuration.Save();
            }
            if (ImGui.DragFloat(intensityMinLabel, ref intensityMin, 0.1f, 0f, 90f))
            {
                configuration.CurseIntensityMin = Math.Max(0f, intensityMin);
                configuration.Save();
            }
            if (ImGui.DragFloat(intensityMaxLabel, ref intensityMax, 0.1f, 0f, 90f))
            {
                configuration.CurseIntensityMax = Math.Max(0f, intensityMax);
                configuration.Save();
            }
        }

        var pulseMin = configuration.CursePulseMin;
        var pulseMax = configuration.CursePulseMax;
        const string pulseFrom = "Pulse from (seconds)";
        const string pulseTo = "Pulse to (seconds)";
        if (ImGui.DragFloat(pulseFrom, ref pulseMin, 0.1f, 1f, 120f))
        {
            configuration.CursePulseMin = pulseMin;
            configuration.Save();
        }
        if (ImGui.DragFloat(pulseTo, ref pulseMax, 0.1f, 1f, 120f))
        {
            configuration.CursePulseMax = pulseMax;
            configuration.Save();
        }

        var end = configuration.CurseEnd;
        string[] ends = { "Return to the size from before the curse", "Keep the cursed size" };
        if (ImGui.Combo("When the curse ends", ref end, ends, ends.Length))
        {
            configuration.CurseEnd = end;
            configuration.Save();
        }

        ImGui.EndDisabled();
        ImGui.TreePop();
    }

    private void DrawCustomization()
    {
        TabIntro("Change various aspects of how Size Change looks / feels");
        if (ImGui.CollapsingHeader("Moodles"))
        {
            if (MoodleStatus.IsLoaded())
            {
                var moodles = configuration.CurseMoodles;
                if (ImGui.Checkbox("Show curse on Moodles", ref moodles))
                {
                    configuration.CurseMoodles = moodles;
                    configuration.Save();
                }
                Hint("In Moodles, set Allow other plugins apply moodles to Allow applying moodles from party members. Its duty and combat options have to be on. The status goes away when the curse ends.");
            }
            else
            {
                Hint("Moodles is not installed. These looks are kept for when it is.");
            }

            ImGui.Indent();
            for (var i = 0; i < CurseController.TypeCount; i++)
                DrawCurseLook(i);
            ImGui.Unindent();
        }
    }

    private void DrawCurseLook(int index)
    {
        if (!ImGui.CollapsingHeader(CurseController.Name((CurseType)index)))
            return;

        var title = configuration.CurseTitle(index);
        if (ImGui.InputText("Moodle name##curse" + index, ref title, 80))
        {
            configuration.SetCurseTitle(index, title);
            configuration.Save();
        }
        Tip("Shown on the Moodle. The curse in the gimmick list stays the same.");

        var description = configuration.CurseDescription(index);
        if (ImGui.InputTextMultiline("Description##curse" + index, ref description, 400, new Vector2(-1f, 68f)))
        {
            configuration.SetCurseDescription(index, description);
            configuration.Save();
        }
        Tip("Color tags such as [color=Green]text[/color] work in the description.");

        var icon = configuration.CurseIcon(index);
        if (ImGui.InputInt("Icon number##curse" + index, ref icon))
        {
            configuration.SetCurseIcon(index, icon);
            configuration.Save();
        }

        var frame = configuration.CurseFrame(index);
        string[] frames = { "Positive", "Negative", "Special" };
        if (ImGui.Combo("Frame##curse" + index, ref frame, frames, frames.Length))
        {
            configuration.SetCurseFrame(index, frame);
            configuration.Save();
        }
    }

    private void DrawSync()
    {
        TabIntro("Check your account's characters, who you're paired with, and manage your account.");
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

        DrawPairRequests();

        var owned = plugin.Sync.OwnedSnapshot();
        if (ImGui.CollapsingHeader("Characters on this account"))
            DrawOwned(owned);
        if (NeedsVerify(owned) && ImGui.CollapsingHeader("Verify this character"))
            DrawVerify(owned);
        var pairs = plugin.Sync.PairsSnapshot();
        if (ImGui.CollapsingHeader("Pairs (" + pairs.Length + ")###Pairs", ImGuiTreeNodeFlags.DefaultOpen))
            DrawPairs(pairs);
        if (ImGui.CollapsingHeader("Account management"))
            DrawAccount();
    }

    private void DrawOwned(OwnedCharacter[] owned)
    {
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
    }

    private void DrawAccount()
    {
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

    private void DrawPairRequests()
    {
        var requests = plugin.Sync.RequestsSnapshot();
        if (requests.Length == 0)
            return;
        ImGui.Spacing();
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

    private void DrawPairs(PairInfo[] pairs)
    {
        ImGui.TextWrapped("Only people you pair with, who also pair with you, can see your scale.");

        var notice = plugin.Sync.PairNotice;
        if (!string.IsNullOrEmpty(notice))
            ImGui.TextWrapped(notice);

        var code = plugin.Sync.PairCode;
        ImGui.Text("Your pair code: " + (string.IsNullOrEmpty(code) ? "..." : code));
        if (!string.IsNullOrEmpty(code) && ImGui.Button("Copy pair code"))
            ImGui.SetClipboardText(code);

        ImGui.SetNextItemWidth(160f);
        ImGui.InputText("Add pair", ref addPair, 16);
        ImGui.SameLine();
        if (ImGui.Button("Add") && !string.IsNullOrWhiteSpace(addPair))
        {
            plugin.Sync.RequestAddPair(addPair);
            addPair = "";
        }

        foreach (var row in pairs)
            DrawPairRow(row);
    }

    private void DrawPairRow(PairInfo row)
    {
        var note = configuration.PairNotes != null && configuration.PairNotes.TryGetValue(row.Code, out var saved) ? saved : "";
        var label = string.IsNullOrWhiteSpace(note) ? row.Code : note.Trim() + " (" + row.Code + ")";
        var nameSize = ImGui.CalcTextSize(label);
        var namePos = ImGui.GetCursorScreenPos();
        var nameHovered = ImGui.IsMouseHoveringRect(namePos, namePos + nameSize);
        if (nameHovered)
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.45f, 0.72f, 1f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0f, 0f, 0f, 0f));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0f, 0f, 0f, 0f));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(0f, 0f, 0f, 0f));
        var clicked = ImGui.Selectable(label + "##pairname" + row.Code, false, ImGuiSelectableFlags.None, new Vector2(nameSize.X, 0f));
        ImGui.PopStyleColor(3);
        if (nameHovered)
            ImGui.PopStyleColor();
        if (clicked)
        {
            ImGui.SetNextWindowPos(new Vector2(ImGui.GetItemRectMin().X, ImGui.GetItemRectMax().Y));
            ImGui.OpenPopup("rename##" + row.Code);
        }
        if (ImGui.BeginPopup("rename##" + row.Code))
        {
            if (!renameDrafts.TryGetValue(row.Code, out var draft))
            {
                draft = note;
                ImGui.SetKeyboardFocusHere();
            }
            ImGui.SetNextItemWidth(180f);
            var entered = ImGui.InputText("##rename" + row.Code, ref draft, 40, ImGuiInputTextFlags.EnterReturnsTrue);
            var left = ImGui.IsItemDeactivatedAfterEdit();
            renameDrafts[row.Code] = draft;
            if (entered || left)
                SavePairNote(row.Code, draft);
            if (entered)
                ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        else
        {
            renameDrafts.Remove(row.Code);
        }
        ImGui.SameLine();
        ImGui.TextDisabled(!row.Mutual ? "Waiting" : row.Online ? "Online" : "Offline");
        ImGui.SameLine();
        ImGui.TextDisabled(row.PausedByMe || row.PausedByThem ? "Paused" : "Unpaused");
        ImGui.SameLine();
        if (ImGuiComponents.IconButton(row.Code, FontAwesomeIcon.Cog))
            ImGui.OpenPopup("gear##" + row.Code);
        if (ImGui.BeginPopup("gear##" + row.Code))
        {
            if (ImGui.Selectable(row.PausedByMe ? "Resume" : "Pause"))
                plugin.Sync.RequestPause(row.Code, !row.PausedByMe);
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.95f, 0.45f, 0.42f, 1f));
            if (ImGui.Selectable("Remove##" + row.Code))
                confirmRemove = row.Code;
            ImGui.PopStyleColor();
            ImGui.EndPopup();
        }

        if (confirmRemove == row.Code)
            ImGui.OpenPopup("Remove pair##" + row.Code);
        var modal = true;
        if (ImGui.BeginPopupModal("Remove pair##" + row.Code, ref modal, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.Text("Remove " + label + "?");
            if (ImGui.Button("Remove##yes" + row.Code))
            {
                plugin.Sync.RequestRemovePair(row.Code);
                confirmRemove = null;
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel##" + row.Code))
            {
                confirmRemove = null;
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        else if (confirmRemove == row.Code && !modal)
        {
            confirmRemove = null;
        }
    }

    private void SavePairNote(string code, string note)
    {
        configuration.PairNotes ??= new Dictionary<string, string>();
        var trimmed = note.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            if (configuration.PairNotes.Remove(code))
                configuration.Save();
            return;
        }
        if (configuration.PairNotes.TryGetValue(code, out var current) && current == trimmed)
            return;
        configuration.PairNotes[code] = trimmed;
        configuration.Save();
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

    private bool NeedsVerify(OwnedCharacter[] owned)
    {
        var status = plugin.Sync.Status;
        if (status == SyncStatus.InUse || status == SyncStatus.Reclaiming || plugin.Sync.PendingCode != null)
            return true;
        var localId = plugin.Sync.LocalCharId;
        foreach (var row in owned)
        {
            if (row.CharId == localId && localId != 0)
                return !row.Verified;
        }
        return false;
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
            {
                ImGui.Bullet();
                ImGui.SameLine();
                ImGui.TextWrapped(note);
            }
            ImGui.Spacing();
        }
    }
}
