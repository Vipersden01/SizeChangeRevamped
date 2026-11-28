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
    private bool confirmRotate;
    public const float MINIMUM_SPEED = 0.00001f;
    
    public ConfigWindow(Plugin plugin) : base("SizeChange Config")
    {
        SizeCondition = ImGuiCond.Always;

        this.plugin = plugin;
        configuration = plugin.Configuration;
    }

    public void Dispose() { }

    public override void Draw()
    {
        var speed = configuration.Speed*100f;
        var minScaleMultiplier = configuration.MinScaleMultiplier;
        var maxScaleMultiplier = configuration.MaxScaleMultiplier;
        var AlterAnyone = configuration.AlterAnyone;
        var Enable = configuration.Enable;
        var GrowFromDamage = configuration.GrowFromDamage;
        var OnlyActiveInCombat = configuration.OnlyActiveInCombat;
        bool Sync = configuration.Sync;

        if (ImGui.Checkbox("Change Scale on Damage", ref Enable))
        {
            configuration.Enable = Enable;
            configuration.Save();
        }

        if (ImGui.Checkbox("Sync", ref Sync))
        {
            configuration.Sync = Sync;
            configuration.Save();
            plugin.Sync.SetEnabled(Sync);
        }

        DrawSync();
        
        if (ImGui.Checkbox("Scale Anyone", ref AlterAnyone))
        {
            configuration.AlterAnyone = AlterAnyone;
            configuration.Save();
        }

        if (ImGui.Checkbox("Only Active in Combat", ref OnlyActiveInCombat))
        {
            configuration.OnlyActiveInCombat = OnlyActiveInCombat;
            configuration.Save();
        }
        
        if (ImGui.Checkbox("Grow From Damage", ref GrowFromDamage))
        {
            configuration.GrowFromDamage = GrowFromDamage;
            configuration.Save();
        }

        if (ImGui.DragFloat("Speed", ref speed, 0.1f, MINIMUM_SPEED, 25.0f))
        {
            speed = Math.Clamp(speed, MINIMUM_SPEED, 25.0f);
            configuration.Speed = speed/100f;
            configuration.Save();
        }

        if (ImGui.DragFloat("Minimum Size Multiplier", ref minScaleMultiplier, 0.01F, 0.01F, 1.00F))
        {
            if (minScaleMultiplier > 1.00F){ minScaleMultiplier = 1.00F; }
            configuration.MinScaleMultiplier = minScaleMultiplier;
            configuration.Save();
        }

        if (GrowFromDamage && ImGui.DragFloat("Maximum Size Multiplier", ref maxScaleMultiplier, 0.1F, 0.01F, 10.00F))
        {
            if (maxScaleMultiplier < 1.00F){ maxScaleMultiplier = 1.00F; }
            configuration.MaxScaleMultiplier = maxScaleMultiplier;
            configuration.Save();
        }

        if (ImGui.Button("Default"))
        {
            configuration.AlterAnyone = false;
            configuration.MinScaleMultiplier = 0.1f;
            configuration.MaxScaleMultiplier = 1.0f;
            configuration.Speed = 2.0f/100f;
            configuration.Enable = true;
            configuration.OnlyActiveInCombat = false;
            configuration.GrowFromDamage = false;
            configuration.Save();
        }
        
        ImGui.Text("This plugin is disabled in PVP");
    }

    private void DrawSync()
    {
        if (!configuration.Sync)
            return;

        ImGui.Separator();
        ImGui.Text("Sync status: " + plugin.Sync.Status);
        if (!string.IsNullOrEmpty(plugin.Sync.LastError))
            ImGui.TextWrapped(plugin.Sync.LastError);

        if (plugin.Sync.Status == SyncStatus.InUse || plugin.Sync.Status == SyncStatus.Reclaiming || plugin.Sync.PendingCode != null)
        {
            ImGui.TextWrapped("This character is already in use. Paste the code into your Lodestone character bio, then verify.");
            if (plugin.Sync.PendingCode == null)
            {
                if (ImGui.Button("Get Lodestone code"))
                    plugin.Sync.RequestReclaim();
            }
            else
            {
                ImGui.Text(plugin.Sync.PendingCode);
                if (ImGui.Button("Copy code"))
                    ImGui.SetClipboardText(plugin.Sync.PendingCode);
                ImGui.SameLine();
                if (ImGui.Button("Verify"))
                    plugin.Sync.RequestVerify();
            }
            if (ImGui.Button("Try claim again"))
                plugin.Sync.RequestRetry();
        }

        if (ImGui.Button("Copy secret"))
            plugin.Sync.CopySecretToClipboard(text => ImGui.SetClipboardText(text));
        ImGui.SameLine();
        if (ImGui.Button("Release character"))
            plugin.Sync.RequestRelease();

        ImGui.InputText("Import secret", ref importSecret, 80);
        ImGui.SameLine();
        if (ImGui.Button("Import"))
        {
            plugin.Sync.RequestImport(importSecret);
            importSecret = "";
        }

        if (!confirmRotate && ImGui.Button("Rotate secret"))
            confirmRotate = true;
        if (confirmRotate)
        {
            ImGui.TextWrapped("Rotating signs out every PC using the current secret.");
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
}
