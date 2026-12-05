using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace SizeChange.Windows;

public class TheftPromptWindow : Window
{
    private readonly Plugin plugin;

    public TheftPromptWindow(Plugin plugin) : base("Size Theft##prompt", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings)
    {
        this.plugin = plugin;
        IsOpen = false;
        RespectCloseHotkey = false;
        ShowCloseButton = false;
    }

    public override void Draw()
    {
        if (!plugin.Theft.HasPrompt)
        {
            IsOpen = false;
            return;
        }

        ImGui.Text(plugin.Theft.PromptText);
        if (ImGui.Button("Allow"))
            plugin.Theft.Accept();
        ImGui.SameLine();
        if (ImGui.Button("Decline"))
            plugin.Theft.Decline();
    }
}
