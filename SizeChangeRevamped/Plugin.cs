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
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Vector3 = FFXIVClientStructs.FFXIV.Common.Math.Vector3;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.DutyState;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Utility;
using SizeChange.Gimmicks;

namespace SizeChange;

internal struct ScaleDiagnostics
{
    public float Chosen;
    public float RenderBase;
    public float LastWritten;
    public float ModelScale;
    public float ObjectScale;
    public float Height;
    public float BaseHeight;
    public float LastHeight;
    public float Nameplate;
    public bool OwnsActorScale;
    public bool ManagesBody;
    public bool Outside;
}

struct SCCharacterState {
    public float BaseScale;
    public float LastWritten;
    public float LastHealthFactor;
    public float LastObserved;
    public bool HasWritten;
    public bool Syncing;
    public bool Outside;
    public bool AwaitLoad;
    public long OutsideStableSince;
    public float BaseHitbox;
    public float LastHitbox;
    public bool OwnsActorScale;
    public nint LastDraw;
    public bool ManagesBody;
    public float BaseHeight;
    public float LastHeight;
    public float BaseNameplate;
    public float LastNameplate;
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
    [PluginService] internal static IContextMenu ContextMenu { get; private set; } = null!;
    [PluginService] internal static INotificationManager Notification { get; private set; } = null!;
    [PluginService] internal static IDutyState DutyState { get; private set; } = null!;
    [PluginService] internal static IPartyList PartyList { get; private set; } = null!;
    [PluginService] internal static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider GameInterop { get; private set; } = null!;
    [PluginService] internal static IDataManager Data { get; private set; } = null!;

    private const string CommandName_SizeChange = "/scr";
    private const string CommandName_Scale = "/scale";
    private const string CommandName_Grow = "/grow";
    private const string CommandName_Shrink = "/shrink";
    private const string CommandName_Speed = "/speed";
    private const string CommandName_Curse = "/curse";
    private const string CommandName_Steal = "/steal";
    private const string CommandName_Gift = "/gift";
    private const string Parameter_Enable = "enable";
    private const string Parameter_Disable = "disable";
    private const float ScaleEpsilon = 0.0001f;
    private const long OutsideSettleMs = 500;

    public Configuration Configuration { get; init; }
    private ConfigWindow ConfigWindow { get; init; }
    public SyncClient Sync { get; private set; } = null!;
    internal SizeDirector Director { get; private set; } = null!;
    internal AetherSiphon Siphon { get; private set; } = null!;
    internal OverAspected OverAspected { get; private set; } = null!;
    internal CurseController Curses { get; private set; } = null!;
    internal MoodleStatus Moodles { get; private set; } = null!;
    internal PenumbraRules PenumbraRules { get; private set; } = null!;
    internal MacroRunner Macros { get; private set; } = null!;
    internal SizeChangeMacros SizeMacros { get; private set; } = null!;
    internal SizeTheft Theft { get; private set; } = null!;
    internal QuestXp QuestXp { get; private set; } = null!;
    internal CameraFollow CameraFollow { get; private set; } = null!;
    private TheftPromptWindow TheftPrompt { get; init; } = null!;

    public readonly WindowSystem WindowSystem = new("Size Change Revamped");
    private Dictionary<ulong, SCCharacterState> ContentIdToCharacterScaleMap = new Dictionary<ulong, SCCharacterState>();

    private float localScale = 1f;
    private float chosenScale = 1f;
    private bool hasChosenScale;

    private uint lastTerritoryType = 0;
    private uint lastInstance = 0;
    private uint dutyTerritory;
    private bool dutyGimmicks;
    private Random rnd = new Random();

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Configuration.KnownCharacters ??= new Dictionary<string, string>();
        MigrateGimmicks();
        if (Configuration.MigrateLooks())
            Configuration.Save();
        if (Configuration.EnsurePenumbra() | Configuration.EnsureSizeMacros())
            Configuration.Save();
        Director = new SizeDirector(this);
        Siphon = new AetherSiphon(this);
        OverAspected = new OverAspected(this);
        Curses = new CurseController(this);
        Moodles = new MoodleStatus(this);
        PenumbraRules = new PenumbraRules(this);
        Macros = new MacroRunner(this);
        SizeMacros = new SizeChangeMacros(this);
        Theft = new SizeTheft(this);
        QuestXp = new QuestXp(this);
        CameraFollow = new CameraFollow(this);
        OpenSync();

        Framework.Update += OnFrameworkUpdate;
        ClientState.Logout += OnLogout;
        ContextMenu.OnMenuOpened += OnMenuOpened;
        DutyState.DutyStarted += OnDutyStarted;
        DutyState.DutyCompleted += OnDutyCompleted;

        ConfigWindow = new ConfigWindow(this);
        TheftPrompt = new TheftPromptWindow(this);
        WindowSystem.AddWindow(ConfigWindow);
        WindowSystem.AddWindow(TheftPrompt);

        var version = typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "0.0.0.0";
        if (Configuration.LastSeenChangelog != version)
        {
            ConfigWindow.SelectChangelog = true;
            ConfigWindow.IsOpen = true;
            Configuration.LastSeenChangelog = version;
            Configuration.Save();
        }

        CommandManager.AddHandler(CommandName_SizeChange, new CommandInfo(OnCommand)
        {
            HelpMessage = "opens the Size Change Revamped config window"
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

        CommandManager.AddHandler(CommandName_Curse, new CommandInfo(OnCurse)
        {
            HelpMessage = "starts or stops a curse so you can try it"
        });

        CommandManager.AddHandler(CommandName_Steal, new CommandInfo(OnTheft)
        {
            HelpMessage = "steals a percent of your target's size. /steal 10"
        });

        CommandManager.AddHandler(CommandName_Gift, new CommandInfo(OnTheft)
        {
            HelpMessage = "gifts a percent of your size to your target. /gift 10"
        });


        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;

        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += ToggleConfigUi;
    }

    private void OnLogout(int type, int code)
    {
        PenumbraRules.Restore();
        Macros.Clear();
        SizeMacros.Reset();
        QuestXp.Reset();
        CameraFollow.Restore();
        Sync.NotifyLoggedOut();
    }

    private unsafe void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (!Configuration.Sync || args.MenuType != ContextMenuType.Default || !string.IsNullOrEmpty(args.AddonName))
            return;
        if (args.Target is not MenuTargetDefault target || target.TargetContentId == 0)
            return;
        if (target.TargetObject is not IPlayerCharacter)
            return;
        var self = ObjectTable.LocalPlayer;
        if (self != null && ((Character*)self.Address)->ContentId == target.TargetContentId)
            return;

        var contentId = target.TargetContentId;
        var name = self?.Name.TextValue ?? "";
        var world = self is IPlayerCharacter pc ? HomeWorldName(pc) : "";
        args.AddMenuItem(new MenuItem
        {
            Name = "Request Sync Pair",
            PrefixChar = 'S',
            OnClicked = _ => Sync.RequestPairWith(contentId, name, world),
        });
    }

    private void ShowPairRequests()
    {
        while (Sync.NewRequests.TryDequeue(out var request))
        {
            var who = string.IsNullOrWhiteSpace(request.Name) ? "Someone" : request.Name.Trim();
            if (!string.IsNullOrWhiteSpace(request.World))
                who += " @ " + request.World.Trim();
            Notification.AddNotification(new Notification
            {
                Title = "Size Change Revamped",
                Content = who + " wants to sync scales. Open /scr to accept.",
                Type = NotificationType.Info,
            });
        }
    }

    private const string LocalSyncApi = "http://127.0.0.1:8787";
    private const string LocalSyncSecretFile = "sync_secret.local.txt";

    private string SyncAddress()
    {
#if DEBUG
        if (Configuration.UseLocalSync)
            return LocalSyncApi;
#endif
        return Configuration.SyncApiBase;
    }

    private string SyncSecretFile()
    {
#if DEBUG
        if (Configuration.UseLocalSync)
            return LocalSyncSecretFile;
#endif
        return SyncSecretStore.DefaultFileName;
    }

    private void OpenSync()
    {
        Sync = new SyncClient(SyncAddress(), PluginInterface.GetPluginConfigDirectory(), message => Logger.Warning("{Message}", message), SyncSecretFile());
        Sync.SetEnabled(Configuration.Sync);
    }

#if DEBUG
    public void UseLocalSyncServer(bool local)
    {
        if (Configuration.UseLocalSync == local)
            return;
        Configuration.UseLocalSync = local;
        Configuration.Save();
        Sync.Dispose();
        OpenSync();
    }
#endif

    public void Dispose()
    {
        DutyState.DutyStarted -= OnDutyStarted;
        DutyState.DutyCompleted -= OnDutyCompleted;
        Framework.Update -= OnFrameworkUpdate;
        OverAspected.Reset();
        PenumbraRules.Restore();
        Macros.Clear();
        SizeMacros.Reset();
        CameraFollow.Dispose();
        Moodles.Clear();
        ContextMenu.OnMenuOpened -= OnMenuOpened;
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
        CommandManager.RemoveHandler(CommandName_Curse);
        CommandManager.RemoveHandler(CommandName_Steal);
        CommandManager.RemoveHandler(CommandName_Gift);
    }

    private void OnTheft(string command, string args) => Theft.Command(command == CommandName_Steal, args);

    private void MigrateGimmicks()
    {
        if (Configuration.Version >= 1)
            return;
        Configuration.SizeLimitMin = 0.1f;
        Configuration.SizeLimitMax = 10f;
        Configuration.AetherSiphonKillPercent = 0.5f;
        Configuration.AetherSiphonBossPercent = 5f;
        Configuration.AetherSiphonFadeSeconds = 60f;
        Configuration.CurseRate = 15f;
        Configuration.CurseRateMin = 2f;
        Configuration.CurseRateMax = 8f;
        Configuration.CurseIntensity = 15f;
        Configuration.CurseIntensityMin = 2f;
        Configuration.CurseIntensityMax = 8f;
        Configuration.CursePulseMin = 5f;
        Configuration.CursePulseMax = 20f;
        Configuration.Version = 1;
        Configuration.Save();
    }

    private void OnCurse(string command, string args) => Curses.ToggleManual();

    private void OnDutyStarted(IDutyStateEventArgs args)
    {
        dutyTerritory = args.TerritoryType.RowId;
        dutyGimmicks = true;
        Siphon.OnDutyStarted();
        Curses.OnDutyStarted(args);
    }

    private void OnDutyCompleted(IDutyStateEventArgs args)
    {
        FinishDuty();
        ApplyDutyReward();
    }

    private void ApplyDutyReward()
    {
        if (!Configuration.DutyReward || ClientState.IsPvP)
            return;
        var percent = Configuration.DutyRewardPercent;
        if (percent <= 0f)
            return;
        var step = 1f + (percent / 100f);
        Director.Nudge(Configuration.DutyRewardShrink ? 1f / step : step, "duty-reward");
    }

    private void FinishDuty()
    {
        if (!dutyGimmicks)
            return;
        dutyGimmicks = false;
        var restored = Curses.EndDuty();
        Siphon.OnDutyEnded(restored);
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
                Configuration.Save();
            }
            if(args == Parameter_Disable)
            {
                Configuration.Enable = false;
                Configuration.Save();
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
                            SetChosenScale((Character*)player.Address, from_arg);
                        }
                        else if(command == CommandName_Shrink)
                        {
                            SetChosenScale((Character*)player.Address, ScaleBasis()/(1.0f + (from_arg/100.0f)));
                        }
                        else if(command == CommandName_Grow)
                        {
                            SetChosenScale((Character*)player.Address, ScaleBasis()*(1.0f + (from_arg/100.0f)));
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
                            SetChosenScale((Character*)player.Address, from_random_range);
                        }
                        else if(command == CommandName_Shrink)
                        {
                            SetChosenScale((Character*)player.Address, ScaleBasis()/(1.0f + (from_random_range/100.0f)));
                        }
                        else if(command == CommandName_Grow)
                        {
                            SetChosenScale((Character*)player.Address, ScaleBasis()*(1.0f + (from_random_range/100.0f)));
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
                from_arg = Math.Clamp(from_arg, ConfigWindow.MINIMUM_SPEED, 25.0f);
                Configuration.Speed = from_arg / 100.0f;
                Configuration.Save();
            }
        }
    }

    private float ScaleBasis() => hasChosenScale ? chosenScale : (localScale > ScaleEpsilon ? localScale : 1f);

    internal float CurrentChosenScale() => ScaleBasis();

    internal bool TrySyncedScale(ulong charId, out float scale)
    {
        foreach (var pair in ContentIdToCharacterScaleMap)
        {
            if (CharacterId.FromContentId(pair.Key) != charId || !pair.Value.Syncing)
                continue;
            scale = pair.Value.BaseScale;
            return scale > ScaleEpsilon;
        }
        scale = 0f;
        return false;
    }

    internal unsafe ulong LocalContentId()
    {
        var player = ObjectTable.LocalPlayer;
        if (player == null)
            return 0;
        return ((Character*)player.Address)->ContentId;
    }

    internal unsafe void ApplyGimmickScale(float scale)
    {
        var player = ObjectTable.LocalPlayer;
        if (player == null)
            return;
        SetChosenScale((Character*)player.Address, scale, false);
    }

    private unsafe void SetChosenScale(Character* actor, float scale, bool resetSettle = true)
    {
        hasChosenScale = true;
        chosenScale = Director.Clamp(scale);
        localScale = chosenScale;
        ContentIdToCharacterScaleMap.TryGetValue(actor->ContentId, out var charState);
        charState.BaseScale = chosenScale;
        if (resetSettle)
        {
            charState.Outside = false;
            charState.AwaitLoad = false;
            charState.OutsideStableSince = 0;
        }
        ContentIdToCharacterScaleMap[actor->ContentId] = charState;
    }

    private unsafe void OnFrameworkUpdate(IFramework framework)
    {
        ShowPairRequests();
        bool disable = (ClientState.IsPvP || !Configuration.Enable|| (Configuration.OnlyActiveInCombat && !Condition[ConditionFlag.InCombat]));
        var player = ObjectTable.LocalPlayer;
        if (player == null) return;

        var delta = framework.UpdateDelta.TotalSeconds;
        Siphon.Tick(delta);
        OverAspected.Tick(delta);
        Curses.Tick(delta);
        QuestXp.Tick(delta);
        Theft.Tick();
        TheftPrompt.IsOpen = Theft.HasPrompt;
        Moodles.Tick(Curses.ActiveType, Curses.ActiveDescription, Curses.MoodleStacks, Curses.MoodleHunger, Curses.MoodleTitle);
        SizeMacros.Tick(delta);
        PenumbraRules.Tick(delta);
        Macros.Tick(delta);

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

        var loaded = new HashSet<ulong>(contentByCharId.Values);
        while (Sync.Updates.TryDequeue(out SyncPush push))
        {
            if (push.Kind == SyncPushKind.Snapshot)
            {
                var seen = new HashSet<ulong>();
                foreach (var scaleTuple in push.Entries)
                {
                    if (!TryApplySynced(contentByCharId, localId, scaleTuple, seen)) continue;
                }
                var stale = new List<ulong>();
                foreach (var pair in ContentIdToCharacterScaleMap)
                {
                    if (!pair.Value.Syncing || !loaded.Contains(pair.Key) || seen.Contains(pair.Key)) continue;
                    stale.Add(pair.Key);
                }
                foreach (var contentId in stale)
                    ClearSynced(contentId);
            }
            else
            {
                foreach (var scaleTuple in push.Entries)
                {
                    if (!contentByCharId.TryGetValue(scaleTuple.CharId, out var contentId) || localId == contentId) continue;
                    if (scaleTuple.Scale == 0f)
                        ClearSynced(contentId);
                    else
                        TryApplySynced(contentByCharId, localId, scaleTuple, null);
                }
            }
        }

        foreach (var actor in ObjectTable.PlayerObjects)
        {
            if (actor == null) continue;
            ulong actorContentId = ((Character*)actor.Address)->ContentId;
            bool isLocalPlayer = localId == actorContentId;
            if(isLocalPlayer && (currentTerritoryType != lastTerritoryType || currentInstance != lastInstance))
            {
                if (lastTerritoryType != 0)
                    Logger.Debug("Zone change to {Territory} instance {Instance}", currentTerritoryType, currentInstance);
                lastTerritoryType = currentTerritoryType;
                lastInstance = currentInstance;
                ContentIdToCharacterScaleMap.TryGetValue(actorContentId, out var charState);
                charState.HasWritten = false;
                charState.Outside = false;
                charState.OutsideStableSince = 0;
                charState.LastObserved = 0;
                if (hasChosenScale)
                {
                    charState.BaseScale = chosenScale;
                    charState.AwaitLoad = false;
                }
                else
                {
                    charState.AwaitLoad = true;
                }
                ContentIdToCharacterScaleMap[actorContentId] = charState;
                if (dutyGimmicks && currentTerritoryType != dutyTerritory && !DutyState.IsDutyStarted)
                    FinishDuty();
            }

            AdjustScale((Character*)actor.Address, Configuration.GrowFromDamage, disable || (!isLocalPlayer && !Configuration.AlterAnyone), isLocalPlayer, delta);
            if (isLocalPlayer && actor is IPlayerCharacter pc)
            {
                float scaleNow = 1f;
                if (ContentIdToCharacterScaleMap.TryGetValue(actorContentId, out var synced))
                    scaleNow = synced.HasWritten ? synced.LastWritten : synced.BaseScale;
                var home = HomeWorldName(pc);
                Sync.SetLocal(actorContentId, pc.Name.TextValue, home, scaleNow);
                RememberCharacter(actorContentId, pc.Name.TextValue, home);
            }
        }

        var visible = ContentIdToCharacterScaleMap.TryGetValue(localId, out var localState) && localState.HasWritten ? localState.LastWritten : 1f;
        CameraFollow.Tick(visible);

        //So this is real stupid but it should work. The functionality of this plugin requires that it update after anything else that might set the scale
        //This should ensure that without costing too much performance, and as an added bonus I don't actually have to handle any IPC nonsense with Customize+
        //which seems like a complete nightmare.
        Framework.Update -= OnFrameworkUpdate;
        Framework.Update += OnFrameworkUpdate;
    }

    private bool TryApplySynced(Dictionary<ulong, ulong> contentByCharId, ulong localId, SyncProtocol.ScaleEntry scaleTuple, HashSet<ulong>? seen)
    {
        if (!contentByCharId.TryGetValue(scaleTuple.CharId, out var contentId) || localId == contentId)
            return false;
        if (!ContentIdToCharacterScaleMap.TryGetValue(contentId, out var charState))
            charState = new SCCharacterState { BaseScale = 1.0f };
        charState.BaseScale = scaleTuple.Scale;
        charState.Syncing = true;
        ContentIdToCharacterScaleMap[contentId] = charState;
        seen?.Add(contentId);
        return true;
    }

    private void ClearSynced(ulong contentId)
    {
        if (!ContentIdToCharacterScaleMap.TryGetValue(contentId, out var charState))
            return;
        charState.Syncing = false;
        if (!charState.HasWritten)
            charState.BaseScale = 1f;
        ContentIdToCharacterScaleMap[contentId] = charState;
    }

    private void RememberCharacter(ulong contentId, string name, string world)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(world))
            return;
        var key = CharacterId.FromContentId(contentId).ToString();
        var label = name.Trim() + " @ " + world;
        if (Configuration.KnownCharacters.TryGetValue(key, out var known) && known == label)
            return;
        Configuration.KnownCharacters[key] = label;
        Configuration.Save();
    }

    // find the actor's health and shield value and uses that to adjust the model's scale
    public unsafe void AdjustScale(Character* actor, bool growFromDamage, bool disable, bool isLocalPlayer, double delta)
    {
        if (actor == null) return;

        var draw = (CharacterBase*)actor->DrawObject;
        if (draw == null) return;

        float observed = draw->Scale.Y;
        ContentIdToCharacterScaleMap.TryGetValue(actor->ContentId, out var charState);
        if (isLocalPlayer && ClientState.IsPvP)
        {
            var normal = charState.HasWritten ? float.Lerp(charState.LastWritten, 1f, Configuration.Speed) : 1f;
            WriteScale(actor, draw, ref charState, normal, 1f, AnimateScale(true, charState.BaseScale), true);
            ContentIdToCharacterScaleMap[actor->ContentId] = charState;
            return;
        }
        if (charState.BaseScale <= ScaleEpsilon)
            charState.BaseScale = 1f;

        if (!Configuration.Sync && !isLocalPlayer)
        {
            charState.Syncing = false;
            if (!charState.HasWritten)
                charState.BaseScale = 1f;
        }

        if (charState.Syncing && !isLocalPlayer)
        {
            var syncedTarget = charState.BaseScale;
            float synced;
            if (!charState.HasWritten || syncedTarget <= ScaleEpsilon || MathF.Abs(syncedTarget - charState.LastWritten) > syncedTarget * 0.25f)
                synced = syncedTarget;
            else
            {
                var alpha = 1f - MathF.Exp(-(float)delta / 0.08f);
                synced = float.Lerp(charState.LastWritten, syncedTarget, alpha);
            }
            WriteScale(actor, draw, ref charState, synced, 1f, AnimateScale(false, charState.BaseScale), false);
            ContentIdToCharacterScaleMap[actor->ContentId] = charState;
            return;
        }

        if (charState.AwaitLoad)
        {
            if (!HoldForStable(ref charState, observed, logOutside: false, actor))
            {
                ContentIdToCharacterScaleMap[actor->ContentId] = charState;
                return;
            }
            charState.BaseScale = observed > ScaleEpsilon ? observed : 1f;
            charState.AwaitLoad = false;
            charState.HasWritten = false;
        }
        else if (charState.HasWritten && MathF.Abs(observed - charState.LastWritten) > ScaleEpsilon && MathF.Abs(observed - actor->Scale) <= ScaleEpsilon)
        {
            if (isLocalPlayer)
                NoteScaleEvent("Game reapplied " + observed.ToString("0.###") + ", kept " + charState.LastWritten.ToString("0.###") + ((nint)draw != charState.LastDraw ? " (new model)" : ""));
            charState.Outside = false;
            charState.OutsideStableSince = 0;
        }
        else if (charState.HasWritten && MathF.Abs(observed - charState.LastWritten) > ScaleEpsilon)
        {
            if (!HoldForStable(ref charState, observed, logOutside: true, actor))
            {
                ContentIdToCharacterScaleMap[actor->ContentId] = charState;
                return;
            }
            var factor = charState.LastHealthFactor < 0.01f ? 1f : charState.LastHealthFactor;
            charState.BaseScale = observed / factor;
            charState.Outside = false;
            charState.OutsideStableSince = 0;
            if (isLocalPlayer && hasChosenScale)
            {
                var adopted = Director.Clamp(charState.BaseScale);
                NoteScaleEvent("Outside write, chosen " + chosenScale.ToString("0.###") + " -> " + adopted.ToString("0.###"));
                chosenScale = adopted;
                localScale = adopted;
                charState.BaseScale = adopted;
            }
        }
        else
        {
            charState.Outside = false;
            charState.OutsideStableSince = 0;
        }

        if (!charState.HasWritten && !(isLocalPlayer && hasChosenScale) && observed > ScaleEpsilon)
            charState.BaseScale = observed;
        if (isLocalPlayer && hasChosenScale && !charState.HasWritten)
            charState.BaseScale = chosenScale;

        float healthFactor = HealthFactor(actor, growFromDamage, disable);
        float target = charState.BaseScale * healthFactor;
        if (isLocalPlayer && Configuration.SizeLimitEnabled)
            target = Director.Clamp(target);
        float scale = charState.HasWritten ? float.Lerp(charState.LastWritten, target, Configuration.Speed) : target;
        WriteScale(actor, draw, ref charState, scale, healthFactor, AnimateScale(isLocalPlayer, charState.BaseScale), isLocalPlayer);
        ContentIdToCharacterScaleMap[actor->ContentId] = charState;
        if (isLocalPlayer)
            localScale = charState.BaseScale;
    }

    private unsafe bool HoldForStable(ref SCCharacterState charState, float observed, bool logOutside, Character* actor)
    {
        bool moving = charState.LastObserved > ScaleEpsilon && MathF.Abs(observed - charState.LastObserved) > ScaleEpsilon;
        if (charState.LastObserved <= ScaleEpsilon || moving)
        {
            if (logOutside && !charState.Outside)
                Logger.Debug("Outside scale write {Old} -> {New} statuses {Statuses}", charState.LastWritten, observed, StatusIds(actor));
            charState.Outside = true;
            charState.OutsideStableSince = 0;
            charState.LastObserved = observed;
            return false;
        }

        var now = Environment.TickCount64;
        if (charState.OutsideStableSince == 0)
            charState.OutsideStableSince = now;
        charState.LastObserved = observed;
        return now - charState.OutsideStableSince >= OutsideSettleMs;
    }

    private readonly string[] scaleEvents = new string[3];

    internal IReadOnlyList<string> ScaleEvents => scaleEvents;

    internal void NoteScaleEvent(string text)
    {
        var line = DateTime.Now.ToString("HH:mm:ss") + " " + text;
        if (scaleEvents[0] != null && scaleEvents[0].EndsWith(text, StringComparison.Ordinal))
            return;
        scaleEvents[2] = scaleEvents[1];
        scaleEvents[1] = scaleEvents[0];
        scaleEvents[0] = line;
#if DEBUG
        Logger.Information("Size Change: {Event}", text);
#else
        Logger.Debug("Size Change: {Event}", text);
#endif
    }

    internal unsafe bool TryLocalDiagnostics(out ScaleDiagnostics info)
    {
        info = default;
        var player = ObjectTable.LocalPlayer;
        if (player == null)
            return false;
        var actor = (Character*)player.Address;
        var draw = (CharacterBase*)actor->DrawObject;
        ContentIdToCharacterScaleMap.TryGetValue(actor->ContentId, out var state);
        info.Chosen = hasChosenScale ? chosenScale : 0f;
        info.RenderBase = state.BaseScale;
        info.LastWritten = state.LastWritten;
        info.ModelScale = draw != null ? draw->Scale.Y : 0f;
        info.ObjectScale = actor->Scale;
        info.Height = actor->Height;
        info.BaseHeight = state.BaseHeight;
        info.LastHeight = state.LastHeight;
        info.Nameplate = actor->NameplateOffsetTarget.Y;
        info.OwnsActorScale = state.OwnsActorScale;
        info.ManagesBody = state.ManagesBody;
        info.Outside = state.Outside;
        return true;
    }

    internal unsafe bool TryLocalBodyHeight(out nint actorAddress, out float baseHeight)
    {
        actorAddress = 0;
        baseHeight = 0f;
        var player = ObjectTable.LocalPlayer;
        if (player == null)
            return false;
        var actor = (Character*)player.Address;
        if (!ContentIdToCharacterScaleMap.TryGetValue(actor->ContentId, out var state) || !state.ManagesBody || state.BaseHeight <= ScaleEpsilon)
            return false;
        actorAddress = player.Address;
        baseHeight = state.BaseHeight;
        return true;
    }

    private bool AnimateScale(bool local, float baseScale)
    {
        if (local && Configuration.AnimationSpeedPastScale && baseScale >= Configuration.AnimationSpeedPast)
            return Configuration.AnimationSpeedPastEnable;
        return Configuration.ScaleAnimationSpeed;
    }

    private unsafe void WriteScale(Character* actor, CharacterBase* draw, ref SCCharacterState charState, float scale, float healthFactor, bool animateScale, bool isLocal)
    {
        float radius = actor->HitboxRadius;
        if (charState.BaseHitbox <= ScaleEpsilon || MathF.Abs(radius - charState.LastHitbox) > ScaleEpsilon)
        {
            float used = actor->Scale > ScaleEpsilon ? actor->Scale : 1f;
            charState.BaseHitbox = radius / used;
        }

        draw->Scale = new Vector3(scale, scale, scale);
        if (animateScale)
        {
            actor->Scale = scale;
            charState.OwnsActorScale = true;
        }
        else if (charState.OwnsActorScale)
        {
            actor->Scale = 1f;
            charState.OwnsActorScale = false;
        }
        float hitbox = charState.BaseHitbox * scale;
        actor->HitboxRadius = hitbox;
        charState.LastHitbox = hitbox;
        charState.LastWritten = scale;
        charState.LastObserved = scale;
        charState.LastHealthFactor = healthFactor;
        charState.HasWritten = true;
        charState.LastDraw = (nint)draw;
        ScaleBody(actor, ref charState, scale, !animateScale || (isLocal && Configuration.CameraFollow));
    }

    private unsafe void ScaleBody(Character* actor, ref SCCharacterState charState, float scale, bool manage)
    {
        var objectScale = actor->Scale > ScaleEpsilon ? actor->Scale : 1f;
        if (!manage)
        {
            if (charState.ManagesBody)
            {
                actor->Height = charState.BaseHeight * objectScale;
                actor->NameplateOffset.Y = charState.BaseNameplate * objectScale;
                actor->NameplateOffsetTarget.Y = charState.BaseNameplate * objectScale;
                charState.ManagesBody = false;
            }
            return;
        }

        var height = actor->Height;
        var nameplate = actor->NameplateOffsetTarget.Y;
        if (!charState.ManagesBody || MathF.Abs(height - charState.LastHeight) > ScaleEpsilon)
            charState.BaseHeight = height / objectScale;
        if (!charState.ManagesBody || MathF.Abs(nameplate - charState.LastNameplate) > ScaleEpsilon)
            charState.BaseNameplate = nameplate / objectScale;
        charState.ManagesBody = true;

        charState.LastHeight = charState.BaseHeight * scale;
        charState.LastNameplate = charState.BaseNameplate * scale;
        actor->Height = charState.LastHeight;
        actor->NameplateOffset.Y = charState.LastNameplate;
        actor->NameplateOffsetTarget.Y = charState.LastNameplate;
    }

    private unsafe float HealthFactor(Character* actor, bool growFromDamage, bool disable)
    {
        if (disable) return 1f;
        float maxhp = actor->MaxHealth;
        if (maxhp <= 0) return 1f;
        float shield = (actor->ShieldValue / 100f) * maxhp;
        float hpRatio = (actor->Health + shield) / maxhp;
        if (growFromDamage)
        {
            float grown = Configuration.MaxScaleMultiplier - (Configuration.MaxScaleMultiplier * hpRatio);
            return Math.Clamp(grown, Configuration.MinScaleMultiplier, Configuration.MaxScaleMultiplier);
        }
        return Math.Clamp(hpRatio, Configuration.MinScaleMultiplier, float.PositiveInfinity);
    }

    private static unsafe string StatusIds(Character* actor)
    {
        var manager = actor->GetStatusManager();
        if (manager == null) return "";
        var count = Math.Min((int)manager->NumValidStatuses, 30);
        var ids = new ushort[count];
        for (var i = 0; i < count; i++)
            ids[i] = manager->Status[i].StatusId;
        return string.Join(",", ids);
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
