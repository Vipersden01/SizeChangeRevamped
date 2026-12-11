using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;

namespace SizeChange.Gimmicks;

internal sealed class MacroRunner
{
    private const int MaxQueued = 4;
    private const int MaxLines = 15;

    private static readonly Regex Wait = new(@"<wait\.(\d+(?:\.\d+)?)>\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly Plugin plugin;
    private readonly List<Queued> queue = new();
    private readonly List<string> lines = new();
    private int nextLine;
    private double lineWait;
    private bool stepping;
    private long cooldownUntil;
    private bool warned;

    public MacroRunner(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Play(MacroAction? action)
    {
        if (!TryQueue(action, front: false))
            return;
    }

    public void Test(MacroAction? action)
    {
        if (stepping)
            return;
        cooldownUntil = 0;
        TryQueue(action, front: true);
    }

    public void Clear()
    {
        queue.Clear();
        lines.Clear();
        nextLine = 0;
        lineWait = 0;
        stepping = false;
        cooldownUntil = 0;
    }

    public void Tick(double delta)
    {
        if (delta < 0)
            delta = 0;
        if (!CanRun())
        {
            if (Plugin.ObjectTable.LocalPlayer == null)
                Clear();
            return;
        }

        if (stepping)
        {
            lineWait -= delta;
            if (lineWait > 0)
                return;
            if (nextLine >= lines.Count)
            {
                stepping = false;
                lines.Clear();
                BeginCooldown();
            }
            else
            {
                Step();
            }
            return;
        }

        if (GameMacroRunning() || Environment.TickCount64 < cooldownUntil)
            return;
        if (queue.Count == 0)
            return;

        var next = queue[0];
        queue.RemoveAt(0);
        if (next.Source == 1)
        {
            RunGameMacro(next);
            BeginCooldown();
            return;
        }

        lines.Clear();
        lines.AddRange(SplitLines(next.Commands));
        nextLine = 0;
        lineWait = 0;
        if (lines.Count == 0)
            return;
        stepping = true;
        Step();
    }

    private bool TryQueue(MacroAction? action, bool front)
    {
        if (action == null)
            return false;
        if (action.Source != 1 && SplitLines(action.Commands).Count == 0)
            return false;
        if (queue.Count >= MaxQueued)
            return false;
        var queued = new Queued(action.Source, action.Commands ?? "", Math.Clamp(action.Set, 0, 1), Math.Clamp(action.Slot, 0, 99));
        if (front)
            queue.Insert(0, queued);
        else
            queue.Add(queued);
        return true;
    }

    private void Step()
    {
        var raw = lines[nextLine];
        nextLine++;
        var wait = 0d;
        var command = raw;
        var match = Wait.Match(raw);
        if (match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
        {
            wait = Math.Clamp(seconds, 0d, 60d);
            command = raw[..match.Index].TrimEnd();
        }
        if (command.StartsWith('/'))
            Send(command);
        lineWait = wait;
    }

    private void BeginCooldown()
    {
        var seconds = Math.Clamp(plugin.Configuration.MacroCooldown, 0f, 30f);
        cooldownUntil = Environment.TickCount64 + (long)(seconds * 1000f);
    }

    private unsafe void Send(string command)
    {
        try
        {
            var ui = UIModule.Instance();
            if (ui == null)
                return;
            var message = Utf8String.FromString(command);
            if (message == null)
                return;
            try
            {
                ui->ProcessChatBoxEntry(message, 0, false);
            }
            finally
            {
                message->Dtor(true);
            }
        }
        catch (Exception ex)
        {
            if (warned)
                return;
            warned = true;
            Plugin.Logger.Warning(ex, "A size macro command did not run");
        }
    }

    private unsafe void RunGameMacro(Queued queued)
    {
        try
        {
            var macros = RaptureMacroModule.Instance();
            var shell = RaptureShellModule.Instance();
            if (macros == null || shell == null || GameMacroRunning())
                return;
            var macro = macros->GetMacro((uint)queued.Set, (uint)queued.Slot);
            if (macro == null)
                return;
            shell->ExecuteMacro(macro);
        }
        catch (Exception ex)
        {
            if (warned)
                return;
            warned = true;
            Plugin.Logger.Warning(ex, "A size game macro did not run");
        }
    }

    private unsafe bool GameMacroRunning()
    {
        var shell = RaptureShellModule.Instance();
        if (shell == null)
            return false;
        return shell->MacroLocked || shell->MacroCurrentLine >= 0;
    }

    private static bool CanRun()
    {
        if (Plugin.ObjectTable.LocalPlayer == null || Plugin.ClientState.IsPvP)
            return false;
        var condition = Plugin.Condition;
        return !condition[ConditionFlag.BetweenAreas]
            && !condition[ConditionFlag.BetweenAreas51]
            && !condition[ConditionFlag.OccupiedInCutSceneEvent]
            && !condition[ConditionFlag.WatchingCutscene]
            && !condition[ConditionFlag.WatchingCutscene78];
    }

    private static List<string> SplitLines(string? text)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
            return list;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith('/'))
                continue;
            list.Add(line);
            if (list.Count >= MaxLines)
                break;
        }
        return list;
    }

    private readonly record struct Queued(int Source, string Commands, int Set, int Slot);
}
