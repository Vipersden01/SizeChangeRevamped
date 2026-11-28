using System;
using System.Collections.Generic;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using SizeChange.Sync;
using SizeChange.Windows;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Vector3 = FFXIVClientStructs.FFXIV.Common.Math.Vector3;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Utility;

namespace SizeChange;

struct SCCharacterState {
    public float PlayerScale;
    public float PreviousScale;
    public bool Syncing;
}

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IPluginLog Logger { get; private set; } = null!;

    private const string CommandName_SizeChange = "/sizechange";
    private const string CommandName_Scale = "/scale";
    private const string CommandName_Grow = "/grow";
    private const string CommandName_Shrink = "/shrink";
    private const string CommandName_Speed = "/speed";
    private const string Parameter_Enable = "enable";
    private const string Parameter_Disable = "disable";

    public Configuration Configuration { get; init; }
    private ConfigWindow ConfigWindow { get; init; }
    public SyncClient Sync { get; private set; } = null!;

    public readonly WindowSystem WindowSystem = new("SizeChange");
    private Dictionary<ulong, SCCharacterState> ContentIdToCharacterScaleMap = new Dictionary<ulong, SCCharacterState>();

    private volatile float localScale;

    private uint lastTerritoryType = 0;
    private uint lastInstance = 0;
    private Random rnd = new Random();

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Sync = new SyncClient(Configuration.SyncApiBase, PluginInterface.GetPluginConfigDirectory(), message => Logger.Warning("{Message}", message));
        Sync.SetEnabled(Configuration.Sync);

        Framework.Update += OnFrameworkUpdate;
        ClientState.Logout += OnLogout;

        ConfigWindow = new ConfigWindow(this);

        WindowSystem.AddWindow(ConfigWindow);

        CommandManager.AddHandler(CommandName_SizeChange, new CommandInfo(OnCommand)
        {
            HelpMessage = "opens the SizeChange config window"
        });

        CommandManager.AddHandler(CommandName_Scale, new CommandInfo(OnCommand)
        {
            HelpMessage = "sets character's scale"
        });

        CommandManager.AddHandler(CommandName_Grow, new CommandInfo(OnCommand)
        {
            HelpMessage = "increases character's scale"
        });

        CommandManager.AddHandler(CommandName_Shrink, new CommandInfo(OnCommand)
        {
            HelpMessage = "decreases character's scale"
        });

        CommandManager.AddHandler(CommandName_Speed, new CommandInfo(OnCommand)
        {
            HelpMessage = "changes how quickly size changes happen"
        });
        
        
        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;
        
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += ToggleConfigUi;
    }

    private void OnLogout(int type, int code) => Sync.NotifyLoggedOut();

    public void Dispose()
    {
        ClientState.Logout -= OnLogout;
        Sync.Dispose();
        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        
        WindowSystem.RemoveAllWindows();

        ConfigWindow.Dispose();

        CommandManager.RemoveHandler(CommandName_SizeChange);
        CommandManager.RemoveHandler(CommandName_Scale);
        CommandManager.RemoveHandler(CommandName_Grow);
        CommandManager.RemoveHandler(CommandName_Shrink);
        CommandManager.RemoveHandler(CommandName_Speed);
    }

    private unsafe void OnCommand(string command, string args)
    {
        if(command == CommandName_SizeChange)
        {
            if(args == "")
            {
                ConfigWindow.Toggle();
            }
            if(args == Parameter_Enable)
            {
                Configuration.Enable = true;
            }
            if(args == Parameter_Disable)
            {
                Configuration.Enable = false;
            }
        }

        //Yes, I know this is ugly. If I end up having to copy this block a third time I'll put it in a function or otherwise refactor.
        if(command == CommandName_Scale || command == CommandName_Shrink || command == CommandName_Grow)
        {
            char[] charSeparators = new char[] { ' ' };
            string[] space_separated_args = args.Split(charSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if(space_separated_args.Length == 1)
            {
                float from_arg;
                if(float.TryParse(args, out from_arg))
                {
                    from_arg = Math.Abs(from_arg);
                    var player = ObjectTable.LocalPlayer;
                    if (player != null) 
                    {
                        if(command == CommandName_Scale)
                        {
                            UpdateScale((Character*)player.Address, from_arg);
                        }
                        else if(command == CommandName_Shrink)
                        {
                            UpdateScale((Character*)player.Address, localScale/(1.0f + (from_arg/100.0f)));
                        }
                        else if(command == CommandName_Grow)
                        {
                            UpdateScale((Character*)player.Address, localScale*(1.0f + (from_arg/100.0f)));
                        }
                    }
                }
            }
            else if(space_separated_args.Length == 2)
            {
                float min_from_arg;
                float max_from_arg;
                if(float.TryParse(space_separated_args[0], out min_from_arg) && float.TryParse(space_separated_args[1], out max_from_arg))
                {
                    min_from_arg = Math.Abs(min_from_arg);
                    max_from_arg = Math.Abs(max_from_arg);
                    float from_random_range = rnd.NextSingle() * (max_from_arg - min_from_arg) + min_from_arg;
                    var player = ObjectTable.LocalPlayer;
                    if (player != null) 
                    {

                        if(command == CommandName_Scale)
                        {
                            UpdateScale((Character*)player.Address, from_random_range);
                        }
                        else if(command == CommandName_Shrink)
                        {
                            UpdateScale((Character*)player.Address, localScale/(1.0f + (from_random_range/100.0f)));
                        }
                        else if(command == CommandName_Grow)
                        {
                            UpdateScale((Character*)player.Address, localScale*(1.0f + (from_random_range/100.0f)));
                        }
                    }
                }
                else
                {
                    Logger.Warning("Invalid command entered /{command} {args}. Could not parse arguments.", command, args);
                }
            }
            else
            {
                Logger.Warning("Invalid command entered. Expected one or two parameters, got {Length}. /{command} {args}", space_separated_args.Length, command, args);
            }
        }
        if(command == CommandName_Speed)
        {
            float from_arg;
            if(float.TryParse(args, out from_arg))
            {
                from_arg = Math.Abs(from_arg);
                var player = ObjectTable.LocalPlayer;
                from_arg = Math.Clamp(from_arg, ConfigWindow.MINIMUM_SPEED, 25.0f);
                Configuration.Speed = from_arg / 100.0f;
            }
        }
    }

    private unsafe void UpdateScale(Character* actor, float scale)
    {
        SCCharacterState charState;
        if(ContentIdToCharacterScaleMap.ContainsKey(actor->ContentId))
        {
            charState = ContentIdToCharacterScaleMap[actor->ContentId];
        }
        else
        {
            charState = new SCCharacterState();
        }
        charState.PlayerScale = scale;
        var draw = (CharacterBase*)actor->DrawObject;
        var currentScale = draw->Scale.Y;
        charState.PreviousScale = currentScale;

        ContentIdToCharacterScaleMap[actor->ContentId] = charState;
    }
    
    private unsafe void OnFrameworkUpdate(IFramework framework)
    {
        bool disable = (ClientState.IsPvP || !Configuration.Enable|| (Configuration.OnlyActiveInCombat && !Condition[ConditionFlag.InCombat]));
        var player = ObjectTable.LocalPlayer;
        if (player == null) return;

        uint currentTerritoryType = ClientState.TerritoryType;
        uint currentInstance = ClientState.Instance;

        ulong localId = ((Character*)player.Address)->ContentId;
        var contentByCharId = new Dictionary<ulong, ulong>();
        foreach (var listed in ObjectTable.PlayerObjects)
        {
            if (listed == null) continue;
            ulong listedId = ((Character*)listed.Address)->ContentId;
            contentByCharId[CharacterId.FromContentId(listedId)] = listedId;
        }

        while (Sync.Updates.TryDequeue(out SyncProtocol.ScaleEntry[]? scaleMapping))
        {
            foreach (var scaleTuple in scaleMapping)
            {
                if (!contentByCharId.TryGetValue(scaleTuple.CharId, out var contentId)) continue;
                if (localId == contentId) continue;
                if (!ContentIdToCharacterScaleMap.TryGetValue(contentId, out var charState))
                    charState = new SCCharacterState { PreviousScale = 1.0f };
                charState.PlayerScale = scaleTuple.Scale;
                charState.Syncing = true;
                ContentIdToCharacterScaleMap[contentId] = charState;
            }
        }

        foreach (var actor in ObjectTable.PlayerObjects)
        {
            if (actor == null) continue;
            ulong actorContentId = ((Character*)actor.Address)->ContentId;
            bool isLocalPlayer = localId == actorContentId;
            if(isLocalPlayer)
            {
                //Zone changed. Keep previous scale.
                if(currentTerritoryType != lastTerritoryType || currentInstance != lastInstance)
                {
                    Logger.Warning("Zone change detected");
                    if (ContentIdToCharacterScaleMap.TryGetValue(actorContentId, out var charState))
                    {
                        var draw = ((Character*)actor.Address)->DrawObject;
                        if(draw != null)
                        {
                            lastTerritoryType = currentTerritoryType;
                            lastInstance = currentInstance;
                            draw->Scale.Y = charState.PreviousScale;
                            ((Character*)actor.Address)->Scale = charState.PreviousScale;
                        }
                    }
                }
            }

            AdjustScale((Character*)actor.Address, Configuration.GrowFromDamage, disable || (!isLocalPlayer && !Configuration.AlterAnyone), isLocalPlayer);
            if (isLocalPlayer && actor is IPlayerCharacter pc)
            {
                float scaleNow = 1f;
                if (ContentIdToCharacterScaleMap.TryGetValue(actorContentId, out var synced))
                    scaleNow = synced.PreviousScale;
                Sync.SetLocal(actorContentId, pc.Name.TextValue, HomeWorldName(pc), scaleNow);
            }
        }

        //So this is real stupid but it should work. The functionality of this plugin requires that it update after anything else that might set the scale
        //This should ensure that without costing too much performance, and as an added bonus I don't actually have to handle any IPC nonsense with Customize+
        //which seems like a complete nightmare. 
        Framework.Update -= OnFrameworkUpdate;
        Framework.Update += OnFrameworkUpdate;
    }

    // find the actor's health and shield value and uses that to adjust the model's scale
    public unsafe void AdjustScale(Character* actor, bool growFromDamage, bool disable, bool isLocalPlayer)
    {
        if (actor == null) return;
        float maxhp = actor->MaxHealth;
        float shield = (actor->ShieldValue / 100f) * maxhp;
        float health = actor->Health + shield;
        float hpRatio = health / maxhp;

        var draw = (CharacterBase*)actor->DrawObject;

        if (draw != null)
        {
            float scale = draw->Scale.Y;
            
            float previousScale = scale;
            SCCharacterState charState;
            if(ContentIdToCharacterScaleMap.ContainsKey(actor->ContentId))
            {
                charState = ContentIdToCharacterScaleMap[actor->ContentId];
                previousScale = charState.PreviousScale;
                if(!Configuration.Sync && !isLocalPlayer)
                {
                    charState.Syncing = false;
                    charState.PlayerScale = 1.0f;
                }
            }
            else
            {
                charState.PlayerScale = 1.0f;
                charState.Syncing = false;
            }
            if ((!charState.Syncing || isLocalPlayer) && previousScale != scale)
            {
                charState.PlayerScale = scale;
            }
            
            float targetScale = (disable || charState.Syncing) ? charState.PlayerScale : growFromDamage ? 
            Math.Clamp(Configuration.MaxScaleMultiplier - (Configuration.MaxScaleMultiplier * hpRatio), Configuration.MinScaleMultiplier, Configuration.MaxScaleMultiplier)*charState.PlayerScale : 
            Math.Clamp(hpRatio, Configuration.MinScaleMultiplier, float.PositiveInfinity)*charState.PlayerScale;
            if(charState.Syncing)
            {
                scale = targetScale;
            }
            else
            {
                scale = float.Lerp(previousScale, targetScale, Configuration.Speed);
            }
            
            draw->Scale = new Vector3(scale, scale, scale);

            actor->Scale = scale;
            charState.PreviousScale = scale;
            ContentIdToCharacterScaleMap[actor->ContentId] = charState;
            /*var mount = actor->Mount.MountObject;
            if(mount != null)
            {
                var mountDraw = (CharacterBase*) mount->DrawObject;
                if(mountDraw != null)
                {
                    mountDraw->Scale = new Vector3(scale, scale, scale);
                }
            }*/
            if(isLocalPlayer)
            {
                localScale = charState.PreviousScale;
            }
        }
    }
    
    public void ToggleConfigUi() => ConfigWindow.Toggle();

    private static string HomeWorldName(IPlayerCharacter player)
    {
        try
        {
            return player.HomeWorld.Value.Name.ExtractText().Trim();
        }
        catch
        {
            return "";
        }
    }
}
