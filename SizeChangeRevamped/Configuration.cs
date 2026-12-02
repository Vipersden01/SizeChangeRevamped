using Dalamud.Configuration;
using System;
using System.Collections.Generic;

namespace SizeChange;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;
    
    // if true will shrink or grow any player
    public bool AlterAnyone { get; set; } = false;
    // the speed at which the model scales, higher is faster
    public float Speed { get; set; } = 0.02f;
    // the minimum size of the model
    public float MinScaleMultiplier { get; set; } = 0.1f;
    public float MaxScaleMultiplier { get; set; } = 1.0f;
    public bool OnlyActiveInCombat { get; set; } = false;
    public bool Enable { get; set; } = true;
    public bool GrowFromDamage { get; set; } = false;
    public bool Sync { get; set; } = false;
    public string SyncApiBase { get; set; } = "https://sizechange.stream";
#if DEBUG
    public bool UseLocalSync { get; set; } = false;
#endif
    public string LastSeenChangelog { get; set; } = "";
    public Dictionary<string, string> KnownCharacters { get; set; } = new();
    public Dictionary<string, string> PairNotes { get; set; } = new();
    
    public void Save()
    {
        if (MinScaleMultiplier > MaxScaleMultiplier){ MinScaleMultiplier = MaxScaleMultiplier; }
        if (MaxScaleMultiplier < MinScaleMultiplier) { MaxScaleMultiplier = MinScaleMultiplier; }
        
        Plugin.PluginInterface.SavePluginConfig(this);
    }
}
