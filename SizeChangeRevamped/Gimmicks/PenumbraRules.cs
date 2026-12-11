using System;
using System.Collections.Generic;
using System.Linq;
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
            if (HasPendingRestore && Environment.TickCount64 >= nextChangeAt)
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

        var rules = plugin.Configuration.PenumbraRules;
        var match = FirstMatch(plugin.Director.Current);
        var matchId = match < 0 || rules == null || match >= rules.Count ? "" : rules[match].Id ?? "";
        var now = Environment.TickCount64;
        if (pendingId == null || matchId != pendingId)
        {
            pendingId = matchId;
            pendingSince = now;
        }
        if (dirty)
            pendingSince = now - DebounceMs;
        if (now - pendingSince < DebounceMs)
            return;
        if (matchId == appliedId && !dirty)
            return;
        if (now < nextChangeAt)
            return;

        var result = Commit(match);
        if (result == CommitResult.Idle)
            return;
        nextChangeAt = now + ChangeCooldownMs;
        if (result == CommitResult.Retry)
            return;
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
        if (!Probe(true))
            return;
        var player = Plugin.ObjectTable.LocalPlayer;
        if (player == null)
            return;
        var index = (int)player.ObjectIndex;
        try
        {
            if (!RestoreOtherMods(null))
                return;
            if (!RestoreCollection(index))
                return;
            Redraw(index);
        }
        catch (Exception ex)
        {
            WarnOnce(ex, "Penumbra did not restore your setup");
        }
    }

    private bool HasPendingRestore => collectionSaved || savedMods.Count > 0;

    private CommitResult Commit(int match)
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
            var keep = rule != null && rule.Kind != PenumbraRuleKind.Collection ? rule.Id : null;
            if (!RestoreOtherMods(keep))
                return CommitResult.Retry;
            if (rule == null || rule.Kind != PenumbraRuleKind.Collection)
            {
                if (!RestoreCollection(index))
                    return CommitResult.Retry;
            }
            if (rule == null)
            {
                Redraw(index);
                return CommitResult.Done;
            }
            if (rule.Kind == PenumbraRuleKind.Macro)
            {
                var restored = HasPendingRestore;
                if (!RestoreOtherMods(null))
                    return CommitResult.Retry;
                if (!RestoreCollection(index))
                    return CommitResult.Retry;
                if (restored)
                    Redraw(index);
                return CommitResult.Done;
            }
            var applied = rule.Kind == PenumbraRuleKind.Collection
                ? ApplyCollection(index, rule)
                : ApplyMod(rule);
            if (!applied)
                return CommitResult.Retry;
            Redraw(index);
            return CommitResult.Done;
        }
        catch (Exception ex)
        {
            WarnOnce(ex, "Penumbra did not apply a size rule");
            return CommitResult.Retry;
        }
    }

    private void Redraw(int objectIndex)
    {
        try
        {
            redrawObject.Invoke(objectIndex, RedrawType.Redraw);
        }
        catch (Exception ex)
        {
            WarnOnce(ex, "Penumbra did not redraw your character");
        }
    }

    private bool ApplyCollection(int objectIndex, PenumbraRule rule)
    {
        if (!TryCollection(rule.CollectionId, out var target))
            return true;
        if (!collectionSaved)
        {
            var current = getCollectionForObject.Invoke(objectIndex);
            if (!current.ObjectValid)
                return false;
            collectionSaved = true;
            collectionHadIndividual = current.IndividualSet;
            savedCollectionId = current.EffectiveCollection.Id;
        }
        var (code, _) = setCollectionForObject.Invoke(objectIndex, target, true, true);
        if (code is PenumbraApiEc.Success or PenumbraApiEc.NothingChanged)
        {
            Plugin.Logger.Debug("Penumbra collection {Name}", rule.CollectionName);
            return true;
        }
        WarnOnce(null, "Penumbra did not switch the collection (" + code + ")");
        return false;
    }

    private bool ApplyMod(PenumbraRule rule)
    {
        if (!TryCollection(rule.CollectionId, out var collectionId) || string.IsNullOrEmpty(rule.ModDirectory))
            return true;
        var wantOn = rule.Kind == PenumbraRuleKind.ModOn;
        if (!savedMods.TryGetValue(rule.Id, out var saved) || !SameTarget(rule, saved))
        {
            var read = getCurrentModSettings.Invoke(collectionId, rule.ModDirectory, "", false);
            if (read.Item1 != PenumbraApiEc.Success || read.Item2 == null)
            {
                if (read.Item1 is PenumbraApiEc.ModMissing or PenumbraApiEc.CollectionMissing)
                {
                    WarnOnce(null, "Penumbra could not find " + ModLabel(rule.ModDirectory, rule.ModName) + ".");
                    return true;
                }
                WarnOnce(null, "Penumbra did not read the mod (" + read.Item1 + ")");
                return false;
            }
            var settings = read.Item2.Value;
            savedMods[rule.Id] = new SavedMod(collectionId, rule.ModDirectory, settings.Item1, settings.Item4, CopyOptions(settings.Item3));
        }
        var code = trySetMod.Invoke(collectionId, rule.ModDirectory, wantOn, "");
        if (code is PenumbraApiEc.Success or PenumbraApiEc.NothingChanged)
        {
            Plugin.Logger.Debug("Penumbra mod {Name} {State}", rule.ModName, wantOn ? "on" : "off");
            if (!savedMods.TryGetValue(rule.Id, out saved))
                return true;
            if (rule.Advanced)
                return ApplyOptions(collectionId, rule, saved);
            return RestoreChangedOptions(saved);
        }
        if (code is PenumbraApiEc.ModMissing or PenumbraApiEc.CollectionMissing)
        {
            savedMods.Remove(rule.Id);
            WarnOnce(null, "Penumbra could not find " + ModLabel(rule.ModDirectory, rule.ModName) + ".");
            return true;
        }
        WarnOnce(null, "Penumbra did not change the mod (" + code + ")");
        return false;
    }

    private bool ApplyOptions(Guid collectionId, PenumbraRule rule, SavedMod saved)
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
            if (!RestoreGroup(saved, group))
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
            var code = group.Kind == GroupType.Single
                ? trySetModSetting.Invoke(collectionId, rule.ModDirectory, pick.Group, chosen[0], "")
                : trySetModSettings.Invoke(collectionId, rule.ModDirectory, pick.Group, chosen, "");
            if (code is PenumbraApiEc.OptionGroupMissing or PenumbraApiEc.OptionMissing)
                continue;
            if (code is not (PenumbraApiEc.Success or PenumbraApiEc.NothingChanged))
            {
                WarnOnce(null, "Penumbra did not set " + pick.Group + " (" + code + ")");
                return false;
            }
            saved.ChangedGroups.Add(pick.Group);
        }
        return true;
    }

    private bool RestoreChangedOptions(SavedMod saved)
    {
        foreach (var group in saved.ChangedGroups)
        {
            if (!RestoreGroup(saved, group))
                return false;
        }
        saved.ChangedGroups.Clear();
        return true;
    }

    private bool RestoreGroup(SavedMod saved, string group)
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
        if (code is PenumbraApiEc.OptionGroupMissing or PenumbraApiEc.OptionMissing or PenumbraApiEc.Success or PenumbraApiEc.NothingChanged)
            return true;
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

    private bool RestoreCollection(int objectIndex)
    {
        if (!collectionSaved)
            return true;
        var (code, _) = collectionHadIndividual
            ? setCollectionForObject.Invoke(objectIndex, savedCollectionId, true, false)
            : setCollectionForObject.Invoke(objectIndex, null, false, true);
        if (code is not (PenumbraApiEc.Success or PenumbraApiEc.NothingChanged))
        {
            WarnOnce(null, "Penumbra did not restore the collection (" + code + ")");
            return false;
        }
        collectionSaved = false;
        Plugin.Logger.Debug("Penumbra restored the collection");
        return true;
    }

    private bool RestoreOtherMods(string? keepId)
    {
        var keys = new List<string>(savedMods.Keys);
        foreach (var key in keys)
        {
            if (keepId != null && key == keepId && savedMods.TryGetValue(key, out var saved) && RuleMatchesSaved(key, saved))
                continue;
            if (!RestoreMod(key))
                return false;
        }
        return true;
    }

    private bool RestoreMod(string ruleId)
    {
        if (!savedMods.TryGetValue(ruleId, out var saved))
            return true;
        if (saved.Inherited)
        {
            var code = tryInheritMod.Invoke(saved.CollectionId, saved.Directory, true, "");
            if (code is not (PenumbraApiEc.Success or PenumbraApiEc.NothingChanged))
            {
                WarnOnce(null, "Penumbra did not restore a mod (" + code + ")");
                return false;
            }
        }
        else
        {
            var code = trySetMod.Invoke(saved.CollectionId, saved.Directory, saved.Enabled, "");
            if (code is not (PenumbraApiEc.Success or PenumbraApiEc.NothingChanged))
            {
                WarnOnce(null, "Penumbra did not restore a mod (" + code + ")");
                return false;
            }
            if (!RestoreChangedOptions(saved))
                return false;
        }
        savedMods.Remove(ruleId);
        Plugin.Logger.Debug("Penumbra restored mod {Directory}", saved.Directory);
        return true;
    }

    private bool RuleMatchesSaved(string ruleId, SavedMod saved)
    {
        var rules = plugin.Configuration.PenumbraRules;
        if (rules == null)
            return false;
        foreach (var rule in rules)
        {
            if (rule != null && rule.Id == ruleId)
                return SameTarget(rule, saved);
        }
        return false;
    }

    private static bool SameTarget(PenumbraRule rule, SavedMod saved)
    {
        return rule.Kind != PenumbraRuleKind.Collection
            && Guid.TryParse(rule.CollectionId, out var id)
            && id == saved.CollectionId
            && string.Equals(rule.ModDirectory, saved.Directory, StringComparison.Ordinal);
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
