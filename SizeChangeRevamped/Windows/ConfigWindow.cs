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
    private string pairSearch = "";
    private int pairSort;
    private string? confirmRemove;
    private string? confirmRemoveGroup;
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

        var animationSpeed = configuration.ScaleAnimationSpeed;
        if (ImGui.Checkbox("Scale animation speed", ref animationSpeed))
        {
            configuration.ScaleAnimationSpeed = animationSpeed;
            configuration.Save();
        }
        Tip("Bigger characters animate slower, like the game does. Turn off if another mod already handles this.");

        var pastScale = configuration.AnimationSpeedPastScale;
        const float pastDrag = 72f;
        const float pastCombo = 92f;
        ImGui.SameLine(0f, 18f);
        if (ImGui.Checkbox("##animPastOn", ref pastScale))
        {
            configuration.AnimationSpeedPastScale = pastScale;
            configuration.Save();
        }
        Tip("At this size and above, animation speed scaling is forced off or on. The size is the same one a Penumbra rule uses.");
        ImGui.BeginDisabled(!pastScale);
        ImGui.SameLine();
        ImGui.Text("At");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(pastDrag);
        var past = configuration.AnimationSpeedPast;
        if (ImGui.DragFloat("##animPast", ref past, 0.01f, 0.01f, 100f, "%.2f"))
        {
            configuration.AnimationSpeedPast = Math.Clamp(past, 0.01f, 100f);
            configuration.Save();
        }
        Tip("At this size and above, animation speed scaling is forced off or on. The size is the same one a Penumbra rule uses.");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(pastCombo);
        var pastMode = configuration.AnimationSpeedPastEnable ? 1 : 0;
        if (ImGui.Combo("##animPastMode", ref pastMode, AnimSpeedModes, AnimSpeedModes.Length))
        {
            configuration.AnimationSpeedPastEnable = pastMode == 1;
            configuration.Save();
        }
        ImGui.EndDisabled();

        if (ImGui.Checkbox("Sync", ref sync))
        {
            configuration.Sync = sync;
            configuration.Save();
            plugin.Sync.SetEnabled(sync);
        }

        ImGui.Spacing();
        DrawSizeLimits();
        ImGui.Spacing();
#if DEBUG
        DrawDiagnostics();
        ImGui.Spacing();
#endif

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
        DrawDutyReward();
        ImGui.Spacing();
        DrawQuestXp();
        ImGui.Spacing();
        DrawCurses();
        ImGui.Spacing();
        DrawSizeTheft();
        ImGui.Spacing();
        DrawCeilingFit();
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
        configuration.ScaleAnimationSpeed = true;
        configuration.AnimationSpeedPastScale = false;
        configuration.AnimationSpeedPast = 2f;
        configuration.AnimationSpeedPastEnable = false;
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
        configuration.DutyReward = false;
        configuration.DutyRewardShrink = false;
        configuration.DutyRewardPercent = 5f;
        configuration.QuestXp = false;
        configuration.QuestXpShrink = false;
        configuration.XpPercentPerLevel = 10f;
        configuration.QuestPercentEnabled = true;
        configuration.QuestPercent = 2f;
        configuration.CeilingFit = false;
        configuration.CeilingFitRoom = 5f;
        configuration.CeilingFitShrink = 0.4f;
        configuration.CeilingFitGrow = 0.5f;
        configuration.CameraFollow = false;
        configuration.CameraMaxZoomScale = 10f;
        configuration.CameraHeightOffset = 0f;
        configuration.CameraScaleHeight = true;
        configuration.Curses = false;
        configuration.CurseAssignment = 0;
        configuration.CurseChosen = 0;
        configuration.CurseRate = 15f;
        configuration.CurseRateMin = 2f;
        configuration.CurseRateMax = 8f;
        configuration.CurseIntensity = 15f;
        configuration.CurseIntensityMin = 2f;
        configuration.CurseIntensityMax = 8f;
        configuration.CursePulseMin = 5f;
        configuration.CursePulseMax = 20f;
        configuration.CurseStackFill = 20f;
        configuration.CurseEnd = 0;
        configuration.CurseMoodles = false;
        configuration.PenumbraRulesEnabled = false;
        plugin.PenumbraRules.Restore();
        configuration.PenumbraRules = new List<PenumbraRule>();
        configuration.AutoMacroEnabled = false;
        configuration.MacroCooldown = 3f;
        configuration.SizeMacros = new List<SizeMacroTier>();
        plugin.Macros.Clear();
        plugin.SizeMacros.Reset();
        configuration.Save();
    }

#if DEBUG
    private void DrawDiagnostics()
    {
        if (!ImGui.CollapsingHeader("Diagnostics"))
            return;
        if (!plugin.TryLocalDiagnostics(out var info))
        {
            ImGui.TextDisabled("Not logged in.");
            return;
        }
        ImGui.Text($"Chosen {info.Chosen:0.###}   Render base {info.RenderBase:0.###}   Written {info.LastWritten:0.###}");
        ImGui.Text($"Model scale {info.ModelScale:0.###}   Object scale {info.ObjectScale:0.###}");
        ImGui.Text($"Head rest {info.HeadRest:0.###}   Nameplate Y {info.Nameplate:0.###}   Extra {info.PlateExtra:0.###}   Plate height {info.PlateWorld:0.###}");
        ImGui.Text($"Owns object scale {info.OwnsActorScale}   Manages body {info.ManagesBody}   Outside wait {info.Outside}");
        ImGui.Text($"Mode {info.Mode}   Hitbox {info.Hitbox:0.###}   Hitbox base {info.HitboxBase:0.###}");
        ImGui.Text($"Racial scale {info.Racial:0.###}   Skeleton scale {info.SkeletonScale:0.###}   Buff size {info.GameSize:0.###}");
        ImGui.Text($"Ceiling fit {plugin.Fit.Active}   Ceiling {(plugin.Fit.Clearance > 0f ? plugin.Fit.Clearance.ToString("0.###") : "clear")}");
        if (plugin.CameraFollow.TryDiagnostics(out var gameAim, out var targetAim, out var camExtra))
            ImGui.Text($"Pose {info.Pose:0.###}   Camera offset {info.CamOffset:0.###}   Our aim {targetAim:0.###}   Game aim {gameAim:0.###}   Extra {camExtra:0.###}");
        foreach (var line in plugin.ScaleEvents)
        {
            if (!string.IsNullOrEmpty(line))
                ImGui.TextDisabled(line);
        }
    }
#endif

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

    private static readonly string[] Directions = ["Grow", "Shrink"];
    private static readonly string[] AnimSpeedModes = ["Disable", "Enable"];

    private bool DrawDirection(string label, bool shrink, out bool picked)
    {
        var index = shrink ? 1 : 0;
        var changed = ImGui.Combo(label, ref index, Directions, Directions.Length);
        picked = index == 1;
        return changed;
    }

    private void DrawDutyReward()
    {
        var enabled = configuration.DutyReward;
        if (ToggleSection("dutyReward", "Duty Completion Reward", null, ref enabled, out var open, "Change size when you clear a duty."))
        {
            configuration.DutyReward = enabled;
            configuration.Save();
        }
        if (!open)
            return;

        ImGui.BeginDisabled(!enabled);

        if (DrawDirection("Direction##dutyReward", configuration.DutyRewardShrink, out var shrink))
        {
            configuration.DutyRewardShrink = shrink;
            configuration.Save();
        }

        var percent = configuration.DutyRewardPercent;
        if (ImGui.DragFloat("Per clear (%)", ref percent, 0.1f, 0f, 100f))
        {
            configuration.DutyRewardPercent = Math.Clamp(percent, 0f, 100f);
            configuration.Save();
        }
        Tip("Applied after a curse puts your size back.");

        ImGui.EndDisabled();
        ImGui.TreePop();
    }

    private void DrawQuestXp()
    {
        var enabled = configuration.QuestXp;
        if (ToggleSection("questXp", "Quest / XP", null, ref enabled, out var open, "Change size as you earn XP or finish quests."))
        {
            configuration.QuestXp = enabled;
            configuration.Save();
            plugin.QuestXp.Reset();
        }
        if (!open)
            return;

        ImGui.BeginDisabled(!enabled);

        if (DrawDirection("Direction##questXp", configuration.QuestXpShrink, out var shrink))
        {
            configuration.QuestXpShrink = shrink;
            configuration.Save();
        }

        var perLevel = configuration.XpPercentPerLevel;
        if (ImGui.DragFloat("Per level of XP (%)", ref perLevel, 0.1f, 0f, 100f))
        {
            configuration.XpPercentPerLevel = Math.Clamp(perLevel, 0f, 100f);
            configuration.Save();
        }
        Tip("Half a level of XP gives half of this. Nothing at the level cap.");

        var quests = configuration.QuestPercentEnabled;
        if (ImGui.Checkbox("Quest completion", ref quests))
        {
            configuration.QuestPercentEnabled = quests;
            configuration.Save();
        }

        if (quests)
        {
            var percent = configuration.QuestPercent;
            if (ImGui.DragFloat("Per quest (%)", ref percent, 0.1f, 0f, 100f))
            {
                configuration.QuestPercent = Math.Clamp(percent, 0f, 100f);
                configuration.Save();
            }
        }

        ImGui.EndDisabled();
        ImGui.TreePop();
    }

    private void DrawCeilingFit()
    {
        var enabled = configuration.CeilingFit;
        if (ToggleSection("ceilingFit", "Ceiling Fit", null, ref enabled, out var open, "Shrink to fit under low ceilings, then return to your true size once there is room."))
        {
            configuration.CeilingFit = enabled;
            configuration.Save();
        }
        if (!open)
            return;

        ImGui.BeginDisabled(!enabled);
        var room = configuration.CeilingFitRoom;
        if (ImGui.SliderFloat("Head room (%)", ref room, 0f, 50f, "%.0f"))
        {
            configuration.CeilingFitRoom = Math.Clamp(room, 0f, 50f);
            configuration.Save();
        }
        Tip("Space to leave between your head and the ceiling.");
        var shrink = configuration.CeilingFitShrink;
        if (ImGui.SliderFloat("Shrink time (seconds)", ref shrink, 0.05f, 3f, "%.2f"))
        {
            configuration.CeilingFitShrink = Math.Clamp(shrink, 0.05f, 3f);
            configuration.Save();
        }
        Tip("How long it takes to shrink down to fit.");
        var grow = configuration.CeilingFitGrow;
        if (ImGui.SliderFloat("Grow back (seconds)", ref grow, 0.05f, 5f, "%.2f"))
        {
            configuration.CeilingFitGrow = Math.Clamp(grow, 0.05f, 5f);
            configuration.Save();
        }
        Tip("How long it takes to return to your true size once there is room.");
        if (plugin.Fit.Active)
            ImGui.TextDisabled($"Fitted. Your true size is {plugin.Director.Current:0.##}.");
        ImGui.EndDisabled();
        ImGui.TreePop();
    }

    private void DrawCamera()
    {
        if (!ImGui.CollapsingHeader("Camera"))
            return;

        var follow = configuration.CameraFollow;
        if (ImGui.Checkbox("Keep camera framed while scaling", ref follow))
        {
            configuration.CameraFollow = follow;
            configuration.Save();
        }
        Tip("Zoom moves with your size, so a bigger you doesn't clip into the camera.");

        ImGui.BeginDisabled(!follow);

        var maxZoom = configuration.CameraMaxZoomScale;
        if (ImGui.DragFloat("Max zoom scale", ref maxZoom, 0.1f, 1f, 50f))
        {
            configuration.CameraMaxZoomScale = Math.Clamp(maxZoom, 1f, 50f);
            configuration.Save();
        }
        Tip("How far past the normal zoom limit the camera can go.");

        var offset = configuration.CameraHeightOffset;
        if (ImGui.DragFloat("Height offset", ref offset, 0.01f, -5f, 5f))
        {
            configuration.CameraHeightOffset = Math.Clamp(offset, -5f, 5f);
            configuration.Save();
        }
        Tip("Raises or lowers the camera, in yalms at normal size.");

        var scaleHeight = configuration.CameraScaleHeight;
        if (ImGui.Checkbox("Scale offset with size", ref scaleHeight))
        {
            configuration.CameraScaleHeight = scaleHeight;
            configuration.Save();
        }

        ImGui.EndDisabled();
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

    private void DrawAutoMacro()
    {
        if (configuration.EnsureSizeMacros())
            configuration.Save();
        if (!ImGui.CollapsingHeader("Animations / Auto-Macro"))
            return;

        var enabled = configuration.AutoMacroEnabled;
        if (ImGui.Checkbox("Run macros on size changes", ref enabled))
        {
            configuration.AutoMacroEnabled = enabled;
            configuration.Save();
            if (!enabled)
                plugin.SizeMacros.Reset();
        }
        var cooldown = configuration.MacroCooldown;
        if (ImGui.DragFloat("Cooldown (seconds)", ref cooldown, 0.1f, 0f, 30f))
        {
            configuration.MacroCooldown = Math.Clamp(cooldown, 0f, 30f);
            configuration.Save();
        }
        Tip("How long to wait after a macro finishes before another can start.");
        Hint("Runs the largest matching tier after your size stops, or turns around. The percent is from where that move started.");

        ImGui.Indent();
        DrawMacroTiers("Growth", SizeMacroDirection.Grow);
        ImGui.Spacing();
        DrawMacroTiers("Shrinking", SizeMacroDirection.Shrink);
        ImGui.Unindent();
    }

    private void DrawMacroTiers(string title, SizeMacroDirection direction)
    {
        ImGui.Text(title);
        var list = configuration.SizeMacros;
        var removeAt = -1;
        var moveFrom = -1;
        var moveTo = -1;
        var seen = 0;
        var lastSeen = -1;
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] != null && list[i].Direction == direction)
                lastSeen = i;
        }
        for (var i = 0; i < list.Count; i++)
        {
            var tier = list[i];
            if (tier == null || tier.Direction != direction)
                continue;
            seen++;
            tier.Action ??= new MacroAction();
            ImGui.Separator();
            var percent = tier.MinPercent;
            if (ImGui.DragFloat("At least %##mac-pct-" + tier.Id, ref percent, 0.1f, 0f, 0f))
            {
                tier.MinPercent = Math.Max(0f, percent);
                configuration.Save();
            }
            Tip("Drag to adjust. Ctrl-click to type a percent.");
            DrawMacroAction("tier-" + tier.Id, tier.Action);

            var previous = -1;
            for (var j = i - 1; j >= 0; j--)
            {
                if (list[j] != null && list[j].Direction == direction)
                {
                    previous = j;
                    break;
                }
            }
            ImGui.BeginDisabled(previous < 0);
            if (ImGui.Button("Up##mac-up-" + tier.Id))
            {
                moveFrom = i;
                moveTo = previous;
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(i == lastSeen);
            if (ImGui.Button("Down##mac-down-" + tier.Id))
            {
                moveFrom = i;
                for (var j = i + 1; j < list.Count; j++)
                {
                    if (list[j] != null && list[j].Direction == direction)
                    {
                        moveTo = j;
                        break;
                    }
                }
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("Remove##mac-remove-" + tier.Id))
                removeAt = i;
        }

        if (moveFrom >= 0 && moveTo >= 0 && moveTo < list.Count)
        {
            (list[moveFrom], list[moveTo]) = (list[moveTo], list[moveFrom]);
            configuration.Save();
        }
        else if (removeAt >= 0)
        {
            list.RemoveAt(removeAt);
            configuration.Save();
        }

        if (seen > 0)
            ImGui.Separator();
        if (ImGui.Button(direction == SizeMacroDirection.Grow ? "Add growth" : "Add shrinking"))
        {
            list.Add(new SizeMacroTier { Direction = direction });
            configuration.Save();
        }
    }

    private void DrawMacroAction(string id, MacroAction action)
    {
        var source = action.Source == 1 ? 1 : 0;
        string[] sources = { "Commands", "Game macro" };
        string[] sourceTips =
        {
            "Typed command lines. A line has to start with /.",
            "A macro saved in the game, Individual or Shared.",
        };
        if (Choice("Run##mac-src-" + id, ref source, sources, sourceTips))
        {
            action.Source = source;
            configuration.Save();
        }
        if (source == 0)
        {
            var text = action.Commands ?? "";
            if (ImGui.InputTextMultiline("##mac-lines-" + id, ref text, 2000, new Vector2(-1f, 68f)))
            {
                action.Commands = text;
                configuration.Save();
            }
            Hint("One /command per line, up to 15. End a line with <wait.1> to pause.");
        }
        else
        {
            var set = action.Set == 1 ? 1 : 0;
            string[] sets = { "Individual", "Shared" };
            if (ImGui.Combo("Set##mac-set-" + id, ref set, sets, sets.Length))
            {
                action.Set = set;
                configuration.Save();
            }
            var slot = action.Slot;
            if (ImGui.InputInt("Slot##mac-slot-" + id, ref slot))
            {
                action.Slot = Math.Clamp(slot, 0, 99);
                configuration.Save();
            }
            Tip("Slots 0 to 99.");
        }
        if (ImGui.Button("Test##mac-test-" + id))
            plugin.Macros.Test(action);
        Tip("Runs once. Skipped in cutscenes, PvP, and while a macro is already running.");
    }

    private void DrawPenumbra()
    {
        if (configuration.EnsurePenumbra())
            configuration.Save();

        if (!ImGui.CollapsingHeader("Penumbra"))
            return;

        var enabled = configuration.PenumbraRulesEnabled;
        if (plugin.PenumbraRules.Available)
        {
            if (ImGui.Checkbox("Apply size rules", ref enabled))
            {
                configuration.PenumbraRulesEnabled = enabled;
                configuration.Save();
                if (!enabled)
                    plugin.PenumbraRules.Restore();
            }
            Hint("While your size is in range. Leaving the band puts it back.");
        }
        else
        {
            Hint(string.IsNullOrEmpty(plugin.PenumbraRules.UnavailableReason)
                ? "Penumbra is not available. These rules are kept for when it is."
                : plugin.PenumbraRules.UnavailableReason + " These rules are kept for when it is.");
        }

        ImGui.Indent();
        var rules = configuration.PenumbraRules;
        var size = plugin.Director.Current;
        var match = plugin.PenumbraRules.MatchIndex(size);
        var which = match >= 0 && match < rules.Count ? PenumbraTitle(rules[match], match) : "none";
        Hint("Size now: " + size.ToString("0.00") + ". Matching rule: " + which + ".");
        Hint("The first matching rule runs. A missing collection or mod is skipped.");

        if (ImGui.Button("Refresh"))
            plugin.PenumbraRules.Refresh();
        Tip("Reload collections and mods from Penumbra.");

        var removeAt = -1;
        var moveFrom = -1;
        var moveTo = -1;
        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (rule == null)
                continue;
            ImGui.Separator();
            ImGui.Text(PenumbraTitle(rule, i));
            var min = rule.Min;
            if (ImGui.DragFloat("Minimum size##pen-min-" + rule.Id, ref min, 0.01f, 0.01f, 0f))
            {
                rule.Min = Math.Max(0.01f, min);
                configuration.Save();
            }
            Tip("Drag to adjust. Ctrl-click to type a size.");
            var noMax = rule.NoMax;
            if (ImGui.Checkbox("No maximum##pen-nomax-" + rule.Id, ref noMax))
            {
                rule.NoMax = noMax;
                configuration.Save();
                plugin.PenumbraRules.NotifyEdited();
            }
            Tip("This size and up. An earlier rule still wins on overlap, so put this one last.");
            if (!rule.NoMax)
            {
                var max = rule.Max;
                if (ImGui.DragFloat("Maximum size##pen-max-" + rule.Id, ref max, 0.01f, 0.01f, 0f))
                {
                    rule.Max = Math.Max(0.01f, max);
                    configuration.Save();
                }
                Tip("Drag to adjust. Ctrl-click to type a size.");
            }
            var kind = (int)rule.Kind;
            string[] kinds = { "Use collection", "Mod on", "Mod off", "Macro only" };
            string[] kindTips =
            {
                "Switch to this collection.",
                "Turn this mod on.",
                "Turn this mod off.",
                "Only run the macros below.",
            };
            if (Choice("Action##pen-kind-" + rule.Id, ref kind, kinds, kindTips))
            {
                rule.Kind = (PenumbraRuleKind)Math.Clamp(kind, 0, 3);
                configuration.Save();
                plugin.PenumbraRules.NotifyEdited();
            }
            if (rule.Kind != PenumbraRuleKind.Macro && DrawCollectionPicker(rule))
            {
                configuration.Save();
                plugin.PenumbraRules.NotifyEdited();
            }
            if (rule.Kind is PenumbraRuleKind.ModOn or PenumbraRuleKind.ModOff && DrawModPicker(rule))
            {
                configuration.Save();
                plugin.PenumbraRules.NotifyEdited();
            }
            if (rule.Kind is PenumbraRuleKind.ModOn or PenumbraRuleKind.ModOff)
                DrawAdvanced(rule);
            rule.OnEnter ??= new MacroAction();
            rule.OnLeave ??= new MacroAction();
            ImGui.Text("When entering");
            DrawMacroAction("pen-enter-" + rule.Id, rule.OnEnter);
            ImGui.Text("When leaving");
            DrawMacroAction("pen-leave-" + rule.Id, rule.OnLeave);

            ImGui.BeginDisabled(i == 0);
            if (ImGui.Button("Up##pen-up-" + rule.Id))
            {
                moveFrom = i;
                moveTo = i - 1;
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(i == rules.Count - 1);
            if (ImGui.Button("Down##pen-down-" + rule.Id))
            {
                moveFrom = i;
                moveTo = i + 1;
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("Remove##pen-remove-" + rule.Id))
                removeAt = i;
        }

        if (moveFrom >= 0 && moveTo >= 0 && moveTo < rules.Count)
        {
            (rules[moveFrom], rules[moveTo]) = (rules[moveTo], rules[moveFrom]);
            configuration.Save();
            plugin.PenumbraRules.NotifyEdited();
        }
        else if (removeAt >= 0)
        {
            rules.RemoveAt(removeAt);
            configuration.Save();
            plugin.PenumbraRules.NotifyEdited();
        }

        if (rules.Count > 0)
            ImGui.Separator();
        if (ImGui.Button("Add rule"))
        {
            rules.Add(new PenumbraRule());
            configuration.Save();
            plugin.PenumbraRules.NotifyEdited();
        }
        ImGui.Unindent();
    }

    private string PenumbraTitle(PenumbraRule rule, int index)
    {
        var action = rule.Kind switch
        {
            PenumbraRuleKind.ModOn => "Mod on",
            PenumbraRuleKind.ModOff => "Mod off",
            PenumbraRuleKind.Macro => "Macro only",
            _ => "Use collection",
        };
        var target = rule.Kind switch
        {
            PenumbraRuleKind.Collection => plugin.PenumbraRules.CollectionLabel(rule.CollectionId, rule.CollectionName),
            PenumbraRuleKind.Macro => "",
            _ => plugin.PenumbraRules.ModLabel(rule.ModDirectory, rule.ModName),
        };
        if (target is "Select a collection" or "Select a mod")
            target = rule.Kind == PenumbraRuleKind.Collection ? "no collection" : "no mod";
        return target.Length == 0
            ? (index + 1) + ". " + action
            : (index + 1) + ". " + action + " " + target;
    }

    private bool DrawCollectionPicker(PenumbraRule rule)
    {
        var preview = plugin.PenumbraRules.CollectionLabel(rule.CollectionId, rule.CollectionName);
        if (!ImGui.BeginCombo("Collection##pen-col-" + rule.Id, preview))
            return false;
        var changed = false;
        var list = plugin.PenumbraRules.Collections;
        if (list.Count == 0)
            ImGui.TextDisabled("None yet. Press Refresh.");
        foreach (var entry in list)
        {
            var id = entry.Id.ToString();
            if (!ImGui.Selectable(entry.Name + "##" + id, string.Equals(id, rule.CollectionId, StringComparison.OrdinalIgnoreCase)))
                continue;
            rule.CollectionId = id;
            rule.CollectionName = entry.Name;
            changed = true;
        }
        ImGui.EndCombo();
        return changed;
    }

    private void DrawAdvanced(PenumbraRule rule)
    {
        rule.Options ??= new List<PenumbraOptionPick>();
        var advanced = rule.Advanced;
        if (ToggleSection("pen-adv-" + rule.Id, "Advanced logic", null, ref advanced, out var open, "Sets these options while the rule matches, then puts the old ones back."))
        {
            rule.Advanced = advanced;
            configuration.Save();
            plugin.PenumbraRules.NotifyEdited();
        }
        if (!open)
            return;
        if (!rule.Advanced)
            ImGui.TextDisabled("Turn this on to set options while the rule matches.");
        else if (string.IsNullOrEmpty(rule.ModDirectory))
            ImGui.TextDisabled("Pick a mod first.");
        else
        {
            var groups = plugin.PenumbraRules.GroupsFor(rule.ModDirectory);
            if (groups.Count == 0)
                Hint("No options listed. Press Refresh.");
            else
            {
                for (var g = 0; g < groups.Count; g++)
                    DrawOptionGroup(rule, groups[g], g);
            }
        }
        ImGui.TreePop();
    }

    private void DrawOptionGroup(PenumbraRule rule, PenumbraModGroup group, int groupIndex)
    {
        ImGui.PushID(rule.Id);
        ImGui.PushID(groupIndex);
        var pick = FindPick(rule, group.Name);
        if (group.Kind == Penumbra.Api.Enums.GroupType.Single)
        {
            var current = 0;
            if (pick?.Options != null)
            {
                for (var i = 0; i < group.Options.Length; i++)
                {
                    if (pick.Options.Contains(group.Options[i]))
                    {
                        current = i + 1;
                        break;
                    }
                }
            }
            var items = new string[group.Options.Length + 1];
            items[0] = "Leave unchanged";
            for (var i = 0; i < group.Options.Length; i++)
                items[i + 1] = group.Options[i];
            ImGui.Text(group.Name);
            if (ImGui.Combo("##pick", ref current, items, items.Length))
            {
                if (current <= 0)
                    RemovePick(rule, group.Name);
                else
                    SetPick(rule, group.Name, new List<string> { group.Options[current - 1] });
                configuration.Save();
                plugin.PenumbraRules.NotifyEdited();
            }
            ImGui.PopID();
            ImGui.PopID();
            return;
        }

        ImGui.Text(group.Name);
        var selected = new HashSet<string>(pick?.Options ?? new List<string>());
        var changed = false;
        for (var o = 0; o < group.Options.Length; o++)
        {
            var option = group.Options[o];
            var on = selected.Contains(option);
            ImGui.PushID(o);
            var toggled = ImGui.Checkbox("##opt", ref on);
            ImGui.SameLine();
            ImGui.Text(option);
            ImGui.PopID();
            if (!toggled)
                continue;
            if (on)
                selected.Add(option);
            else
                selected.Remove(option);
            changed = true;
        }
        if (changed)
        {
            if (selected.Count == 0)
                RemovePick(rule, group.Name);
            else
            {
                var names = new List<string>();
                foreach (var option in group.Options)
                {
                    if (selected.Contains(option))
                        names.Add(option);
                }
                SetPick(rule, group.Name, names);
            }
            configuration.Save();
            plugin.PenumbraRules.NotifyEdited();
        }
        ImGui.PopID();
        ImGui.PopID();
    }

    private static PenumbraOptionPick? FindPick(PenumbraRule rule, string group)
    {
        if (rule.Options == null)
            return null;
        foreach (var pick in rule.Options)
        {
            if (pick != null && pick.Group == group)
                return pick;
        }
        return null;
    }

    private static void SetPick(PenumbraRule rule, string group, List<string> names)
    {
        RemovePick(rule, group);
        rule.Options.Add(new PenumbraOptionPick { Group = group, Options = names });
    }

    private static void RemovePick(PenumbraRule rule, string group)
    {
        if (rule.Options == null)
            return;
        for (var i = rule.Options.Count - 1; i >= 0; i--)
        {
            if (rule.Options[i] != null && rule.Options[i].Group == group)
                rule.Options.RemoveAt(i);
        }
    }

    private bool DrawModPicker(PenumbraRule rule)
    {
        var preview = plugin.PenumbraRules.ModLabel(rule.ModDirectory, rule.ModName);
        if (!ImGui.BeginCombo("Mod##pen-mod-" + rule.Id, preview))
            return false;
        var changed = false;
        var list = plugin.PenumbraRules.Mods;
        if (list.Count == 0)
            ImGui.TextDisabled("None yet. Press Refresh.");
        foreach (var entry in list)
        {
            if (!ImGui.Selectable(entry.Name + "##" + entry.Directory, string.Equals(entry.Directory, rule.ModDirectory, StringComparison.Ordinal)))
                continue;
            rule.ModDirectory = entry.Directory;
            rule.ModName = entry.Name;
            changed = true;
        }
        ImGui.EndCombo();
        return changed;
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
                "Hunger builds from Stack fill. Each stack drains faster, and kills feed that hunger.",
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

        var fill = configuration.CurseStackFill;
        if (ImGui.DragFloat("Stack fill (%/min)", ref fill, 0.1f, 0f, 100f))
        {
            configuration.CurseStackFill = Math.Clamp(fill, 0f, 100f);
            configuration.Save();
        }
        Tip("How fast Aether Starved and Aether Primed fill a stack, in percent of the bar per minute.");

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

        ImGui.Spacing();
        var bar = MathF.Max(160f, ImGui.GetContentRegionAvail().X * 0.55f);
        ImGui.PushItemWidth(bar);
        DrawPenumbra();
        ImGui.Spacing();
        DrawAutoMacro();
        ImGui.Spacing();
        DrawCamera();
        ImGui.PopItemWidth();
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
        DrawPairBar();
        var pairs = plugin.Sync.PairsSnapshot();
        DrawVisibleGroup(pairs);
        DrawPairGroups(pairs);

        var owned = plugin.Sync.OwnedSnapshot();
        if (ImGui.CollapsingHeader("Characters on this account"))
            DrawOwned(owned);
        if (NeedsVerify(owned) && ImGui.CollapsingHeader("Verify this character"))
            DrawVerify(owned);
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

    private void DrawPairBar()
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
        ImGui.SameLine();
        DrawPairFilter();
    }

    private void DrawPairFilter()
    {
        var filtering = !string.IsNullOrWhiteSpace(pairSearch) || pairSort != 0;
        if (filtering)
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.22f, 0.42f, 0.28f, 1f));
        var open = ImGuiComponents.IconButton("pairfilter", FontAwesomeIcon.Filter);
        if (filtering)
            ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Sort and filter");
        if (open)
            ImGui.OpenPopup("##pairsort");
        if (!ImGui.BeginPopup("##pairsort"))
            return;
        ImGui.SetNextItemWidth(180f);
        ImGui.InputText("Search", ref pairSearch, 40);
        if (ImGui.RadioButton("Name", pairSort == 0))
            pairSort = 0;
        if (ImGui.RadioButton("Status", pairSort == 1))
            pairSort = 1;
        ImGui.EndPopup();
    }

    private void DrawVisibleGroup(PairInfo[] pairs)
    {
        var linked = false;
        foreach (var row in pairs)
        {
            if (row.CharId != 0)
            {
                linked = true;
                break;
            }
        }
        if (!linked)
        {
            DrawVisibleNames();
            return;
        }

        var present = plugin.VisibleCharacterIds();
        var shown = new List<(PairInfo Row, string Where)>();
        foreach (var row in pairs)
        {
            if (row.CharId == 0)
                continue;
            var match = -1;
            for (var i = 0; i < present.Length; i++)
            {
                if (present[i].CharId == row.CharId)
                {
                    match = i;
                    break;
                }
            }
            if (match < 0 || !VisibleMatches(row, present[match]))
                continue;
            var person = present[match];
            var where = string.IsNullOrEmpty(person.World) ? person.Name : person.Name + " @ " + person.World;
            shown.Add((row, where));
        }
        if (shown.Count == 0 && !string.IsNullOrWhiteSpace(pairSearch))
            return;
        shown.Sort((a, b) => ComparePairs(a.Row, b.Row));
        if (!ImGui.CollapsingHeader("Visible", ImGuiTreeNodeFlags.DefaultOpen))
            return;
        if (shown.Count == 0)
        {
            ImGui.TextDisabled("None");
            return;
        }
        ImGui.PushID("Visible");
        foreach (var item in shown)
            DrawPairRow(item.Row, false, !item.Row.Online || item.Row.PausedByThem, "Visible", item.Where);
        ImGui.PopID();
    }

    private void DrawVisibleNames()
    {
        var people = plugin.VisibleSynced();
        var shown = new List<VisibleSync>();
        var searching = !string.IsNullOrWhiteSpace(pairSearch);
        var query = pairSearch.Trim();
        foreach (var person in people)
        {
            if (searching
                && person.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0
                && person.World.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            shown.Add(person);
        }
        if (shown.Count == 0 && searching)
            return;
        shown.Sort((a, b) =>
        {
            var byName = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return byName != 0 ? byName : string.Compare(a.World, b.World, StringComparison.OrdinalIgnoreCase);
        });
        if (!ImGui.CollapsingHeader("Visible", ImGuiTreeNodeFlags.DefaultOpen))
            return;
        if (shown.Count == 0)
        {
            ImGui.TextDisabled("None");
            return;
        }
        ImGui.PushID("Visible");
        foreach (var person in shown)
        {
            var where = string.IsNullOrEmpty(person.World) ? person.Name : person.Name + " @ " + person.World;
            ImGui.TextColored(new Vector4(0.45f, 0.82f, 0.48f, 1f), where);
            ImGui.SameLine();
            ImGui.TextDisabled(person.Scale.ToString("0.00"));
        }
        ImGui.PopID();
    }

    private bool VisibleMatches(PairInfo row, VisibleCharacter person)
    {
        if (string.IsNullOrWhiteSpace(pairSearch))
            return true;
        if (PairMatches(row))
            return true;
        var query = pairSearch.Trim();
        return person.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || person.World.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void DrawPairGroups(PairInfo[] pairs)
    {
        var online = new List<PairInfo>();
        var offline = new List<PairInfo>();
        var waiting = new List<PairInfo>();
        foreach (var row in pairs)
        {
            if (!PairMatches(row))
                continue;
            if (!row.Mutual)
                waiting.Add(row);
            else if (row.Online && !row.PausedByThem)
                online.Add(row);
            else
                offline.Add(row);
        }
        online.Sort(ComparePairs);
        offline.Sort(ComparePairs);
        waiting.Sort(ComparePairs);
        DrawPairGroup("Online / Paused by you", online, false, false, true);
        DrawPairGroup("Offline / Paused by other", offline, false, true, false);
        if (waiting.Count > 0)
            DrawPairGroup("Waiting", waiting, true, false, true);
    }

    private void DrawPairGroup(string title, List<PairInfo> rows, bool waiting, bool dim, bool open)
    {
        if (rows.Count == 0 && !string.IsNullOrWhiteSpace(pairSearch))
            return;
        var flags = open ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None;
        if (!ImGui.CollapsingHeader(title, flags))
            return;
        if (rows.Count == 0)
        {
            ImGui.TextDisabled("None");
            return;
        }
        ImGui.PushID(title);
        foreach (var row in rows)
            DrawPairRow(row, waiting, dim, title);
        ImGui.PopID();
    }

    private bool PairMatches(PairInfo row)
    {
        if (string.IsNullOrWhiteSpace(pairSearch))
            return true;
        var query = pairSearch.Trim();
        if (row.Code.Contains(query, StringComparison.OrdinalIgnoreCase))
            return true;
        return configuration.PairNotes != null
            && configuration.PairNotes.TryGetValue(row.Code, out var saved)
            && saved.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private int ComparePairs(PairInfo a, PairInfo b)
    {
        if (pairSort == 1)
        {
            var byOnline = b.Online.CompareTo(a.Online);
            if (byOnline != 0)
                return byOnline;
        }
        return string.Compare(PairName(a), PairName(b), StringComparison.OrdinalIgnoreCase);
    }

    private string PairName(PairInfo row)
    {
        if (configuration.PairNotes != null && configuration.PairNotes.TryGetValue(row.Code, out var saved) && !string.IsNullOrWhiteSpace(saved))
            return saved.Trim();
        return row.Code;
    }

    private void DrawPairRow(PairInfo row, bool waiting, bool dim, string group, string? nearby = null)
    {
        var note = configuration.PairNotes != null && configuration.PairNotes.TryGetValue(row.Code, out var saved) ? saved : "";
        var label = string.IsNullOrWhiteSpace(note) ? row.Code : note.Trim() + " (" + row.Code + ")";
        var nameSize = ImGui.CalcTextSize(label);
        var namePos = ImGui.GetCursorScreenPos();
        var nameHovered = ImGui.IsMouseHoveringRect(namePos, namePos + nameSize);
        var tinted = true;
        if (nameHovered)
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.45f, 0.72f, 1f, 1f));
        else if (waiting)
            tinted = false;
        else if (dim)
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.55f, 0.55f, 0.55f, 1f));
        else if (row.PausedByMe)
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.95f, 0.72f, 0.28f, 1f));
        else
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.45f, 0.82f, 0.48f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0f, 0f, 0f, 0f));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0f, 0f, 0f, 0f));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(0f, 0f, 0f, 0f));
        var clicked = ImGui.Selectable(label + "##pairname" + row.Code, false, ImGuiSelectableFlags.None, new Vector2(nameSize.X, 0f));
        ImGui.PopStyleColor(3);
        if (tinted)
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
        if (!string.IsNullOrEmpty(nearby))
        {
            ImGui.SameLine();
            ImGui.TextDisabled(nearby);
        }
        if (waiting)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("Waiting");
        }
        ImGui.SameLine();
        var pauseIcon = row.PausedByMe ? FontAwesomeIcon.Play : FontAwesomeIcon.Pause;
        if (ImGuiComponents.IconButton("pause-" + row.Code, pauseIcon))
            plugin.Sync.RequestPause(row.Code, !row.PausedByMe);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(row.PausedByMe ? "Resume" : "Pause");
        ImGui.SameLine();
        if (ImGuiComponents.IconButton(row.Code, FontAwesomeIcon.Cog))
            ImGui.OpenPopup("gear##" + row.Code);
        if (ImGui.BeginPopup("gear##" + row.Code))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.95f, 0.45f, 0.42f, 1f));
            if (ImGui.Selectable("Remove##" + row.Code))
            {
                confirmRemove = row.Code;
                confirmRemoveGroup = group;
            }
            ImGui.PopStyleColor();
            ImGui.EndPopup();
        }

        var removing = confirmRemove == row.Code && confirmRemoveGroup == group;
        if (removing)
            ImGui.OpenPopup("Remove pair##" + row.Code);
        var modal = true;
        if (ImGui.BeginPopupModal("Remove pair##" + row.Code, ref modal, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.Text("Remove " + label + "?");
            if (ImGui.Button("Remove##yes" + row.Code))
            {
                plugin.Sync.RequestRemovePair(row.Code);
                confirmRemove = null;
                confirmRemoveGroup = null;
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel##" + row.Code))
            {
                confirmRemove = null;
                confirmRemoveGroup = null;
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        else if (removing && !modal)
        {
            confirmRemove = null;
            confirmRemoveGroup = null;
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
            ImGui.SameLine();
            if (ImGui.Button("New code"))
                plugin.Sync.RequestReclaim();
            Tip("Codes last 30 minutes.");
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
