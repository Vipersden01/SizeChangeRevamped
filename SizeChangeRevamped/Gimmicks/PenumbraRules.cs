using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Penumbra.Api.Enums;
using Penumbra.Api.IpcSubscribers;

namespace SizeChange.Gimmicks;

internal sealed class PenumbraRules
{
    private const int RequiredBreaking = 5;
    private const double CheckInterval = 0.25;
    private const long DebounceMs = 1000;
    private const long ChangeCooldownMs = 2000;

    private readonly Plugin plugin;
    private readonly ApiVersion apiVersion;
    private readonly GetCollections getCollections;
    private readonly GetCollectionForObject getCollectionForObject;
    private readonly SetCollectionForObject setCollectionForObject;
    private readonly GetModList getModList;
    private readonly GetCurrentModSettings getCurrentModSettings;
    private readonly GetAvailableModSettings getAvailableModSettings;
    private readonly TrySetMod trySetMod;
    private readonly TrySetModSetting trySetModSetting;
    private readonly TrySetModSettings trySetModSettings;
    private readonly TryInheritMod tryInheritMod;
    private readonly RedrawObject redrawObject;

    private readonly List<(Guid Id, string Name)> collections = new();
    private readonly List<(string Directory, string Name)> mods = new();
    private readonly Dictionary<string, List<PenumbraModGroup>> groupCache = new();
    private readonly Dictionary<string, SavedMod> savedMods = new();
    private readonly HashSet<string> warnings = new();

    private double checkWait;
    private long probedUntil;
    private long nextListTry;
    private bool available;
    private bool listsLoaded;
    private string unavailable = "Penumbra is not available.";
    private string? pendingId;
    private long pendingSince;
    private string appliedId = "";
    private bool dirty;
    private long nextChangeAt;
    private bool collectionSaved;
    private bool collectionHadIndividual;
    private Guid savedCollectionId;
    private string macroRuleId = "";
    private string? macroPendingId;
    private long macroPendingSince;
    private bool modelMissing;
    private bool suppressRedraw;

    public PenumbraRules(Plugin plugin)
    {
        this.plugin = plugin;
        var pi = Plugin.PluginInterface;
        apiVersion = new ApiVersion(pi);
        getCollections = new GetCollections(pi);
        getCollectionForObject = new GetCollectionForObject(pi);
        setCollectionForObject = new SetCollectionForObject(pi);
        getModList = new GetModList(pi);
        getCurrentModSettings = new GetCurrentModSettings(pi);
        getAvailableModSettings = new GetAvailableModSettings(pi);
        trySetMod = new TrySetMod(pi);
        trySetModSetting = new TrySetModSetting(pi);
        trySetModSettings = new TrySetModSettings(pi);
        tryInheritMod = new TryInheritMod(pi);
        redrawObject = new RedrawObject(pi);
    }

    public bool Available
    {
        get
        {
            Probe(false);
            return available;
        }
    }

    public string UnavailableReason => unavailable;

    public IReadOnlyList<(Guid Id, string Name)> Collections => collections;

    public IReadOnlyList<(string Directory, string Name)> Mods => mods;

    public void Tick(double delta)
    {
        if (!plugin.Configuration.PenumbraRulesEnabled)
        {
            TickMacros(false);
            if (HasPendingRestore && ModelReady() && Environment.TickCount64 >= nextChangeAt)
            {
                Restore();
                nextChangeAt = Environment.TickCount64 + ChangeCooldownMs;
            }
            return;
        }

        TickMacros(true);

        checkWait += delta;
        if (checkWait < CheckInterval)
            return;
        checkWait = 0;
        if (!Probe(false) || !EnsureLists())
            return;
        if (!ModelReady())
        {
            modelMissing = true;
            return;
        }
        if (modelMissing)
            suppressRedraw = true;
        var spawned = modelMissing;
        modelMissing = false;

        var rules = plugin.Configuration.PenumbraRules;
        var match = FirstMatch(plugin.Director.Current);
        if (!plugin.TryLocalWrittenScale(out var written))
            written = plugin.Director.Current;
        if (!DestinationReached(match, written))
        {
            if (spawned && AppliedIndex() is var applied && applied >= 0 && Commit(applied, allowRedraw: false) != CommitResult.Done)
                modelMissing = true;
            suppressRedraw = false;
            return;
        }

        var matchId = match < 0 || rules == null || match >= rules.Count ? "" : rules[match].Id ?? "";
        var now = Environment.TickCount64;
        if (pendingId == null || matchId != pendingId)
        {
            pendingId = matchId;
            pendingSince = now;
        }
        if (dirty)
            pendingSince = now - DebounceMs;
        if (spawned && matchId == appliedId)
        {
            var repair = Commit(match, allowRedraw: false);
            if (repair != CommitResult.Done)
                modelMissing = true;
            else
                suppressRedraw = false;
            return;
        }
        if (now - pendingSince < DebounceMs)
            return;
        if (matchId == appliedId && !dirty)
            return;
        if (now < nextChangeAt)
            return;

        var result = Commit(match, allowRedraw: !suppressRedraw);
        if (result == CommitResult.Idle)
            return;
        nextChangeAt = now + ChangeCooldownMs;
        if (result == CommitResult.Retry)
            return;
        suppressRedraw = false;
        dirty = false;
        appliedId = matchId;
    }

    public void NotifyEdited() => dirty = true;

    public void Refresh()
    {
        listsLoaded = false;
        nextListTry = 0;
        groupCache.Clear();
        if (!Probe(true))
            return;
        try
        {
            LoadLists();
        }
        catch (Exception ex)
        {
            WarnOnce(ex, "Penumbra did not list collections or mods");
        }
        dirty = true;
    }

    public int MatchIndex(float size) => FirstMacroMatch(size);

    public string CollectionLabel(string? id, string? fallback)
    {
        if (Guid.TryParse(id, out var guid))
        {
            foreach (var entry in collections)
            {
                if (entry.Id == guid && entry.Name.Length > 0)
                    return entry.Name;
            }
        }
        return string.IsNullOrEmpty(fallback) ? "Select a collection" : fallback;
    }

    public IReadOnlyList<PenumbraModGroup> GroupsFor(string? directory)
    {
        if (string.IsNullOrEmpty(directory))
            return Array.Empty<PenumbraModGroup>();
        if (groupCache.TryGetValue(directory, out var cached))
            return cached;
        var loaded = LoadGroups(directory);
        groupCache[directory] = loaded;
        return loaded;
    }

    public string ModLabel(string? directory, string? fallback)
    {
        if (!string.IsNullOrEmpty(directory))
        {
            foreach (var mod in mods)
            {
                if (string.Equals(mod.Directory, directory, StringComparison.Ordinal) && mod.Name.Length > 0)
                    return mod.Name;
            }
        }
        return string.IsNullOrEmpty(fallback) ? "Select a mod" : fallback;
    }

    public void Restore()
    {
        if (!string.IsNullOrEmpty(macroRuleId))
        {
            PlayRule(macroRuleId, leave: true);
            macroRuleId = "";
        }
        macroPendingId = null;
        pendingId = null;
        appliedId = "";
        dirty = false;
        if (!HasPendingRestore)
            return;
        if (!Probe(true) || Plugin.ObjectTable.LocalPlayer == null)
            return;
        Commit(-1, ModelReady());
    }

    private bool HasPendingRestore => collectionSaved || savedMods.Count > 0;

    private static unsafe bool ModelReady()
    {
        var player = Plugin.ObjectTable.LocalPlayer;
        if (player == null)
            return false;
        var actor = (Character*)player.Address;
        return actor->DrawObject != null;
    }

    private int AppliedIndex()
    {
        var rules = plugin.Configuration.PenumbraRules;
        if (rules == null || string.IsNullOrEmpty(appliedId))
            return -1;
        for (var i = 0; i < rules.Count; i++)
        {
            if (rules[i] != null && rules[i].Id == appliedId)
                return i;
        }
        return -1;
    }

    private bool DestinationReached(int destination, float written)
    {
        var rules = plugin.Configuration.PenumbraRules;
        if (destination < 0 || rules == null || destination >= rules.Count || rules[destination] == null)
            return FirstMatch(written) < 0;
        return SizeMatches(rules[destination], written);
    }

    private CommitResult Commit(int match, bool allowRedraw)
    {
        var player = Plugin.ObjectTable.LocalPlayer;
        if (player == null)
            return CommitResult.Idle;
        var rules = plugin.Configuration.PenumbraRules;
        PenumbraRule? rule = null;
        if (match >= 0 && rules != null && match < rules.Count)
            rule = rules[match];
        var index = (int)player.ObjectIndex;
        try
        {
            var changed = false;
            var keep = rule != null && rule.Kind is PenumbraRuleKind.ModOn or PenumbraRuleKind.ModOff && TryModKey(rule, out var modKey) ? modKey : null;
            if (!RestoreOtherMods(keep, ref changed))
                return CommitResult.Retry;
            if (rule == null || rule.Kind != PenumbraRuleKind.Collection)
            {
                if (!RestoreCollection(index, ref changed))
                    return CommitResult.Retry;
            }
            if (rule == null)
            {
                if (allowRedraw && changed)
                    Redraw(index, "restore");
                return CommitResult.Done;
            }
            if (rule.Kind == PenumbraRuleKind.Macro)
            {
                if (!RestoreOtherMods(null, ref changed) || !RestoreCollection(index, ref changed))
                    return CommitResult.Retry;
                if (allowRedraw && changed)
                    Redraw(index, "restore");
                return CommitResult.Done;
            }
            var applied = rule.Kind == PenumbraRuleKind.Collection
                ? ApplyCollection(index, rule, ref changed)
                : ApplyMod(rule, ref changed);
            if (!applied)
                return CommitResult.Retry;
            if (allowRedraw && changed)
                Redraw(index, RuleReason(rule));
            return CommitResult.Done;
        }
        catch (Exception ex)
        {
            WarnOnce(ex, "Penumbra did not apply a size rule");
            return CommitResult.Retry;
        }
    }

    private static string RuleReason(PenumbraRule rule)
    {
        if (!string.IsNullOrEmpty(rule.ModName))
            return rule.ModName;
        if (!string.IsNullOrEmpty(rule.CollectionName))
            return rule.CollectionName;
        return "rule";
    }

    private void Redraw(int objectIndex, string reason)
    {
        Plugin.Logger.Information("Penumbra redraw {Reason}", reason);
        try
        {
            redrawObject.Invoke(objectIndex, RedrawType.Redraw);
        }
        catch (Exception ex)
        {
            WarnOnce(ex, "Penumbra did not redraw your character");
        }
    }

    private bool ApplyCollection(int objectIndex, PenumbraRule rule, ref bool changed)
    {
        if (!TryCollection(rule.CollectionId, out var target))
            return true;
        var current = getCollectionForObject.Invoke(objectIndex);
        if (!current.ObjectValid)
            return false;
        if (current.IndividualSet && current.EffectiveCollection.Id == target)
            return true;
        if (!collectionSaved)
        {
            collectionSaved = true;
            collectionHadIndividual = current.IndividualSet;
            savedCollectionId = current.EffectiveCollection.Id;
        }
        var (code, _) = setCollectionForObject.Invoke(objectIndex, target, true, true);
        if (code == PenumbraApiEc.NothingChanged)
            return true;
        if (code == PenumbraApiEc.Success)
        {
            changed = true;
            Plugin.Logger.Debug("Penumbra collection {Name}", rule.CollectionName);
            return true;
        }
        WarnOnce(null, "Penumbra did not switch the collection (" + code + ")");
        return false;
    }

    private bool ApplyMod(PenumbraRule rule, ref bool changed)
    {
        if (!TryModKey(rule, out var key) || !TryCollection(rule.CollectionId, out var collectionId))
            return true;
        if (!savedMods.TryGetValue(key, out var saved))
        {
            if (!TryReadMod(collectionId, rule.ModDirectory, out var enabled, out var inherited, out var options, out var missing))
            {
                if (missing)
                {
                    WarnOnce(null, "Penumbra could not find " + ModLabel(rule.ModDirectory, rule.ModName) + ".");
                    return true;
                }
                WarnOnce(null, "Penumbra did not read the mod");
                return false;
            }
            saved = new SavedMod(collectionId, rule.ModDirectory, enabled, inherited, options);
            savedMods[key] = saved;
        }
        if (!TryReadMod(collectionId, rule.ModDirectory, out var liveEnabled, out _, out var liveOptions, out var liveMissing))
        {
            if (liveMissing)
            {
                savedMods.Remove(key);
                WarnOnce(null, "Penumbra could not find " + ModLabel(rule.ModDirectory, rule.ModName) + ".");
                return true;
            }
            WarnOnce(null, "Penumbra did not read the mod");
            return false;
        }
        if (ModStateMatches(rule, saved, liveEnabled, liveOptions))
            return true;
        var wantOn = rule.Kind == PenumbraRuleKind.ModOn;
        if (liveEnabled != wantOn)
        {
            var code = trySetMod.Invoke(collectionId, rule.ModDirectory, wantOn, "");
            if (code is PenumbraApiEc.ModMissing or PenumbraApiEc.CollectionMissing)
            {
                savedMods.Remove(key);
                WarnOnce(null, "Penumbra could not find " + ModLabel(rule.ModDirectory, rule.ModName) + ".");
                return true;
            }
            if (code == PenumbraApiEc.Success)
                changed = true;
            else if (code != PenumbraApiEc.NothingChanged)
            {
                WarnOnce(null, "Penumbra did not change the mod (" + code + ")");
                return false;
            }
        }
        Plugin.Logger.Debug("Penumbra mod {Name} {State}", rule.ModName, wantOn ? "on" : "off");
        return rule.Advanced
            ? ApplyOptions(collectionId, rule, saved, liveOptions, ref changed)
            : RestoreChangedOptions(saved, liveOptions, ref changed);
    }

    private bool ApplyOptions(Guid collectionId, PenumbraRule rule, SavedMod saved, Dictionary<string, List<string>> live, ref bool changed)
    {
        var wanted = new HashSet<string>();
        if (rule.Options != null)
        {
            foreach (var pick in rule.Options)
            {
                if (pick != null && !string.IsNullOrEmpty(pick.Group) && pick.Options != null && pick.Options.Count > 0)
                    wanted.Add(pick.Group);
            }
        }
        var dropped = new List<string>();
        foreach (var group in saved.ChangedGroups)
        {
            if (!wanted.Contains(group))
                dropped.Add(group);
        }
        foreach (var group in dropped)
        {
            live.TryGetValue(group, out var have);
            saved.Options.TryGetValue(group, out var baseline);
            if (SameList(have, baseline))
            {
                saved.ChangedGroups.Remove(group);
                continue;
            }
            if (!RestoreGroup(saved, group, ref changed))
                return false;
            saved.ChangedGroups.Remove(group);
        }
        if (rule.Options == null || wanted.Count == 0)
            return true;
        var groups = GroupsFor(rule.ModDirectory);
        foreach (var pick in rule.Options)
        {
            if (pick == null || string.IsNullOrEmpty(pick.Group) || pick.Options == null || pick.Options.Count == 0)
                continue;
            PenumbraModGroup? group = null;
            foreach (var candidate in groups)
            {
                if (candidate.Name == pick.Group)
                {
                    group = candidate;
                    break;
                }
            }
            if (group == null)
                continue;
            var chosen = new List<string>();
            foreach (var name in pick.Options)
            {
                if (string.IsNullOrEmpty(name))
                    continue;
                foreach (var option in group.Options)
                {
                    if (option == name)
                    {
                        chosen.Add(name);
                        break;
                    }
                }
            }
            if (chosen.Count == 0)
                continue;
            live.TryGetValue(pick.Group, out var have);
            if (SameList(have, chosen))
            {
                saved.ChangedGroups.Add(pick.Group);
                continue;
            }
            var code = group.Kind == GroupType.Single
                ? trySetModSetting.Invoke(collectionId, rule.ModDirectory, pick.Group, chosen[0], "")
                : trySetModSettings.Invoke(collectionId, rule.ModDirectory, pick.Group, chosen, "");
            if (code is PenumbraApiEc.OptionGroupMissing or PenumbraApiEc.OptionMissing)
                continue;
            if (code == PenumbraApiEc.Success)
                changed = true;
            else if (code != PenumbraApiEc.NothingChanged)
            {
                WarnOnce(null, "Penumbra did not set " + pick.Group + " (" + code + ")");
                return false;
            }
            saved.ChangedGroups.Add(pick.Group);
        }
        return true;
    }

    private bool RestoreChangedOptions(SavedMod saved, Dictionary<string, List<string>> live, ref bool changed)
    {
        var groups = new List<string>(saved.ChangedGroups);
        foreach (var group in groups)
        {
            live.TryGetValue(group, out var have);
            saved.Options.TryGetValue(group, out var baseline);
            if (SameList(have, baseline))
            {
                saved.ChangedGroups.Remove(group);
                continue;
            }
            if (!RestoreGroup(saved, group, ref changed))
                return false;
            saved.ChangedGroups.Remove(group);
        }
        return true;
    }

    private bool RestoreGroup(SavedMod saved, string group, ref bool changed)
    {
        var previous = saved.Options.TryGetValue(group, out var list)
            ? (IReadOnlyList<string>)list
            : Array.Empty<string>();
        var single = false;
        foreach (var candidate in GroupsFor(saved.Directory))
        {
            if (candidate.Name != group)
                continue;
            single = candidate.Kind == GroupType.Single;
            break;
        }
        var code = single && previous.Count > 0
            ? trySetModSetting.Invoke(saved.CollectionId, saved.Directory, group, previous[0], "")
            : trySetModSettings.Invoke(saved.CollectionId, saved.Directory, group, previous, "");
        if (code is PenumbraApiEc.OptionGroupMissing or PenumbraApiEc.OptionMissing or PenumbraApiEc.NothingChanged)
            return true;
        if (code == PenumbraApiEc.Success)
        {
            changed = true;
            return true;
        }
        WarnOnce(null, "Penumbra did not restore " + group + " (" + code + ")");
        return false;
    }

    private static Dictionary<string, List<string>> CopyOptions(Dictionary<string, List<string>>? source)
    {
        var copy = new Dictionary<string, List<string>>();
        if (source == null)
            return copy;
        foreach (var pair in source)
            copy[pair.Key] = pair.Value == null ? new List<string>() : new List<string>(pair.Value);
        return copy;
    }

    private List<PenumbraModGroup> LoadGroups(string directory)
    {
        var list = new List<PenumbraModGroup>();
        try
        {
            var available = getAvailableModSettings.Invoke(directory, "");
            if (available == null)
                return list;
            foreach (var pair in available.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(new PenumbraModGroup
                {
                    Name = pair.Key ?? "",
                    Kind = pair.Value.Item2,
                    Options = pair.Value.Item1 ?? Array.Empty<string>(),
                });
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger.Debug(ex, "Penumbra did not list mod options");
        }
        return list;
    }

    private bool RestoreCollection(int objectIndex, ref bool changed)
    {
        if (!collectionSaved)
            return true;
        var current = getCollectionForObject.Invoke(objectIndex);
        if (!current.ObjectValid)
            return false;
        var already = collectionHadIndividual
            ? current.IndividualSet && current.EffectiveCollection.Id == savedCollectionId
            : !current.IndividualSet;
        if (already)
        {
            collectionSaved = false;
            return true;
        }
        var (code, _) = collectionHadIndividual
            ? setCollectionForObject.Invoke(objectIndex, savedCollectionId, true, false)
            : setCollectionForObject.Invoke(objectIndex, null, false, true);
        if (code == PenumbraApiEc.NothingChanged)
        {
            collectionSaved = false;
            return true;
        }
        if (code != PenumbraApiEc.Success)
        {
            WarnOnce(null, "Penumbra did not restore the collection (" + code + ")");
            return false;
        }
        changed = true;
        collectionSaved = false;
        Plugin.Logger.Debug("Penumbra restored the collection");
        return true;
    }

    private bool RestoreOtherMods(string? keepKey, ref bool changed)
    {
        var keys = new List<string>(savedMods.Keys);
        foreach (var key in keys)
        {
            if (keepKey != null && key == keepKey)
                continue;
            if (!RestoreMod(key, ref changed))
                return false;
        }
        return true;
    }

    private bool RestoreMod(string key, ref bool changed)
    {
        if (!savedMods.TryGetValue(key, out var saved))
            return true;
        if (!TryReadMod(saved.CollectionId, saved.Directory, out var enabled, out var inherited, out var live, out var missing))
        {
            if (missing)
            {
                savedMods.Remove(key);
                return true;
            }
            WarnOnce(null, "Penumbra did not read the mod");
            return false;
        }
        var enabledMatches = enabled == saved.Enabled && (!saved.Inherited || inherited);
        var optionsMatch = true;
        foreach (var group in saved.ChangedGroups)
        {
            live.TryGetValue(group, out var have);
            saved.Options.TryGetValue(group, out var baseline);
            if (!SameList(have, baseline))
            {
                optionsMatch = false;
                break;
            }
        }
        if (enabledMatches && optionsMatch)
        {
            savedMods.Remove(key);
            return true;
        }
        if (saved.Inherited)
        {
            var code = tryInheritMod.Invoke(saved.CollectionId, saved.Directory, true, "");
            if (code == PenumbraApiEc.Success)
                changed = true;
            else if (code != PenumbraApiEc.NothingChanged)
            {
                WarnOnce(null, "Penumbra did not restore a mod (" + code + ")");
                return false;
            }
        }
        else
        {
            if (enabled != saved.Enabled)
            {
                var code = trySetMod.Invoke(saved.CollectionId, saved.Directory, saved.Enabled, "");
                if (code == PenumbraApiEc.Success)
                    changed = true;
                else if (code != PenumbraApiEc.NothingChanged)
                {
                    WarnOnce(null, "Penumbra did not restore a mod (" + code + ")");
                    return false;
                }
            }
            if (!RestoreChangedOptions(saved, live, ref changed))
                return false;
        }
        savedMods.Remove(key);
        Plugin.Logger.Debug("Penumbra restored mod {Directory}", saved.Directory);
        return true;
    }

    private static string ModKey(Guid collectionId, string directory) => collectionId.ToString("N") + "|" + directory;

    private bool TryModKey(PenumbraRule rule, out string key)
    {
        key = "";
        if (rule.Kind == PenumbraRuleKind.Collection || !TryCollection(rule.CollectionId, out var id) || string.IsNullOrEmpty(rule.ModDirectory))
            return false;
        key = ModKey(id, rule.ModDirectory);
        return true;
    }

    private bool TryReadMod(Guid collectionId, string directory, out bool enabled, out bool inherited, out Dictionary<string, List<string>> options, out bool missing)
    {
        enabled = false;
        inherited = false;
        options = new Dictionary<string, List<string>>();
        missing = false;
        var read = getCurrentModSettings.Invoke(collectionId, directory, "", false);
        if (read.Item1 is PenumbraApiEc.ModMissing or PenumbraApiEc.CollectionMissing)
        {
            missing = true;
            return false;
        }
        if (read.Item1 != PenumbraApiEc.Success || read.Item2 == null)
            return false;
        var settings = read.Item2.Value;
        enabled = settings.Item1;
        inherited = settings.Item4;
        options = CopyOptions(settings.Item3);
        return true;
    }

    private static bool ModStateMatches(PenumbraRule rule, SavedMod saved, bool enabled, Dictionary<string, List<string>> current)
    {
        if (enabled != (rule.Kind == PenumbraRuleKind.ModOn))
            return false;
        if (rule.Advanced && rule.Options != null)
        {
            foreach (var pick in rule.Options)
            {
                if (pick == null || string.IsNullOrEmpty(pick.Group) || pick.Options == null || pick.Options.Count == 0)
                    continue;
                current.TryGetValue(pick.Group, out var have);
                if (!SameList(have, pick.Options))
                    return false;
            }
        }
        foreach (var group in saved.ChangedGroups)
        {
            if (rule.Advanced && WantsGroup(rule, group))
                continue;
            current.TryGetValue(group, out var have);
            saved.Options.TryGetValue(group, out var baseline);
            if (!SameList(have, baseline))
                return false;
        }
        return true;
    }

    private static bool WantsGroup(PenumbraRule rule, string group)
    {
        if (rule.Options == null)
            return false;
        foreach (var pick in rule.Options)
        {
            if (pick != null && pick.Group == group && pick.Options != null && pick.Options.Count > 0)
                return true;
        }
        return false;
    }

    private static bool SameList(IReadOnlyList<string>? left, IReadOnlyList<string>? right)
    {
        var leftCount = left?.Count ?? 0;
        var rightCount = right?.Count ?? 0;
        if (leftCount != rightCount)
            return false;
        var pending = new List<string>(rightCount);
        if (right != null)
            pending.AddRange(right);
        for (var i = 0; i < leftCount; i++)
        {
            var index = pending.FindIndex(item => string.Equals(item, left![i], StringComparison.Ordinal));
            if (index < 0)
                return false;
            pending.RemoveAt(index);
        }
        return true;
    }

    private int FirstMatch(float size)
    {
        var rules = plugin.Configuration.PenumbraRules;
        if (rules == null)
            return -1;
        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (rule == null || !SizeMatches(rule, size))
                continue;
            if (rule.Kind == PenumbraRuleKind.Macro || TargetExists(rule))
                return i;
        }
        return -1;
    }

    private void TickMacros(bool enabled)
    {
        if (!enabled)
        {
            if (!string.IsNullOrEmpty(macroRuleId))
            {
                PlayRule(macroRuleId, leave: true);
                macroRuleId = "";
            }
            macroPendingId = null;
            return;
        }

        var rules = plugin.Configuration.PenumbraRules;
        var match = FirstMacroMatch(plugin.Director.Current);
        var matchId = match < 0 || rules == null || match >= rules.Count ? "" : rules[match].Id ?? "";
        var now = Environment.TickCount64;
        if (macroPendingId == null || matchId != macroPendingId)
        {
            macroPendingId = matchId;
            macroPendingSince = now;
        }
        if (now - macroPendingSince < DebounceMs)
            return;
        if (matchId == macroRuleId)
            return;
        if (!string.IsNullOrEmpty(macroRuleId))
            PlayRule(macroRuleId, leave: true);
        if (!string.IsNullOrEmpty(matchId))
            PlayRule(matchId, leave: false);
        macroRuleId = matchId;
    }

    private int FirstMacroMatch(float size)
    {
        var rules = plugin.Configuration.PenumbraRules;
        if (rules == null)
            return -1;
        var penumbra = Probe(false) && EnsureLists();
        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (rule == null || !SizeMatches(rule, size))
                continue;
            if (rule.Kind == PenumbraRuleKind.Macro)
                return i;
            if (penumbra && TargetExists(rule))
                return i;
        }
        return -1;
    }

    private void PlayRule(string ruleId, bool leave)
    {
        var rules = plugin.Configuration.PenumbraRules;
        if (rules == null)
            return;
        foreach (var rule in rules)
        {
            if (rule == null || rule.Id != ruleId)
                continue;
            plugin.Macros.Play(leave ? rule.OnLeave : rule.OnEnter);
            return;
        }
    }

    private static bool SizeMatches(PenumbraRule rule, float size)
    {
        if (rule.NoMax)
            return size >= rule.Min;
        var lo = Math.Min(rule.Min, rule.Max);
        var hi = Math.Max(rule.Min, rule.Max);
        return size >= lo && size <= hi;
    }

    private bool TargetExists(PenumbraRule rule)
    {
        if (!TryCollection(rule.CollectionId, out _))
            return false;
        if (rule.Kind == PenumbraRuleKind.Collection)
            return true;
        if (string.IsNullOrEmpty(rule.ModDirectory))
            return false;
        foreach (var mod in mods)
        {
            if (string.Equals(mod.Directory, rule.ModDirectory, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private bool TryCollection(string? id, out Guid guid)
    {
        guid = Guid.Empty;
        if (!Guid.TryParse(id, out guid) || guid == Guid.Empty)
            return false;
        foreach (var entry in collections)
        {
            if (entry.Id == guid)
                return true;
        }
        return false;
    }

    private bool Probe(bool force)
    {
        var now = Environment.TickCount64;
        if (!force && now < probedUntil)
            return available;
        probedUntil = now + 5000;
        if (!IsLoaded())
        {
            available = false;
            unavailable = "Penumbra is not available.";
            return false;
        }
        try
        {
            var version = apiVersion.Invoke();
            if (version.Breaking != RequiredBreaking)
            {
                available = false;
                unavailable = "This Penumbra version is not supported.";
                return false;
            }
            available = true;
            unavailable = "";
            return true;
        }
        catch (Exception ex)
        {
            available = false;
            unavailable = "Penumbra is not available.";
            Plugin.Logger.Debug(ex, "Penumbra API version check failed");
            return false;
        }
    }

    private bool EnsureLists()
    {
        if (listsLoaded)
            return true;
        var now = Environment.TickCount64;
        if (now < nextListTry)
            return false;
        nextListTry = now + 5000;
        if (!available && !Probe(false))
            return false;
        try
        {
            LoadLists();
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Logger.Debug(ex, "Penumbra did not list collections or mods");
            return false;
        }
    }

    private void LoadLists()
    {
        collections.Clear();
        collections.AddRange(getCollections.Invoke()
            .Select(pair => (pair.Key, pair.Value ?? ""))
            .OrderBy(pair => pair.Item2, StringComparer.OrdinalIgnoreCase));
        mods.Clear();
        mods.AddRange(getModList.Invoke()
            .Select(pair => (pair.Key ?? "", pair.Value ?? ""))
            .OrderBy(pair => pair.Item2, StringComparer.OrdinalIgnoreCase)
            .ThenBy(pair => pair.Item1, StringComparer.OrdinalIgnoreCase));
        listsLoaded = true;
    }

    private static bool IsLoaded()
    {
        try
        {
            foreach (var installed in Plugin.PluginInterface.InstalledPlugins)
            {
                if (!string.Equals(installed.InternalName, "Penumbra", StringComparison.OrdinalIgnoreCase))
                    continue;
                return installed.IsLoaded;
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger.Debug(ex, "Could not check whether Penumbra is installed");
        }
        return false;
    }

    private void WarnOnce(Exception? ex, string message)
    {
        if (!warnings.Add(message))
            return;
        if (ex == null)
            Plugin.Logger.Warning("{Message}", message);
        else
            Plugin.Logger.Warning(ex, "{Message}", message);
    }

    private enum CommitResult
    {
        Idle,
        Retry,
        Done,
    }

    private sealed class SavedMod
    {
        public SavedMod(Guid collectionId, string directory, bool enabled, bool inherited, Dictionary<string, List<string>> options)
        {
            CollectionId = collectionId;
            Directory = directory;
            Enabled = enabled;
            Inherited = inherited;
            Options = options;
        }

        public Guid CollectionId { get; }
        public string Directory { get; }
        public bool Enabled { get; }
        public bool Inherited { get; }
        public Dictionary<string, List<string>> Options { get; }
        public HashSet<string> ChangedGroups { get; } = new();
    }
}

internal sealed class PenumbraModGroup
{
    public string Name { get; set; } = "";
    public GroupType Kind { get; set; }
    public string[] Options { get; set; } = Array.Empty<string>();
}
