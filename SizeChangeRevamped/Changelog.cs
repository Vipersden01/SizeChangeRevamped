namespace SizeChange;

public static class Changelog
{
    public sealed record Entry(string Version, string[] Notes);

    public static readonly Entry[] Entries =
    [
        new("2.0.10.0",
        [
            "(New) Ceiling Fit gimmick, shrink to fit under low ceilings and grow back when there is room. Off by default",
            "(Experimental) In-game size buffs now add to your size instead of fighting it",
            "Nameplates and camera now account for racial scale edits",
            "Players who are not synced with you are left at their normal size and nameplate",
            "Bosses are detected by the game's own ranking, so summons and FATE enemies no longer count",
        ]),
        new("2.0.9.1",
        [
            "Sync tab reorganized into Visible, Online / Paused by you, and Offline / Paused by other, with a search and sort button",
            "Visible shows paired people near you, with pause and remove",
            "Characters on this account moved to its own section above account management",
            "Fixed several testing bugs.",
        ]),
        new("2.0.9.0",
        [
            "(New) Duty Completion Reward, grow or shrink by a set % when you clear a duty",
            "(New) Quest / XP, grow or shrink as you earn XP, and optionally on quest completion",
            "(New) Camera options on the Customization tab, zoom follows your size with an optional height offset",
            "Option to turn off the game's size-based animation speed, or switch it at a set size",
            "Aether Primed vents by GCD time, and both aether curses fill faster with more enemies",
        ]),
        new("2.0.8.0",
        [
            "Some default config numbers have been swapped",
            "Curse balancing to both aether curses (custom is still allowed)",
            "Several minor bug fixes",
            "Fix for Lodestone characters not being picked up",
            "(New) Penumbra auto-swapping of mods and mod options based off size thresholds",
            "(New) Auto-Macro / Animations that can be attached to execute when growth / shrinking is playing, with differing thresholds.",
        ]),
        new("2.0.7.2",
        [
            "Fixed gift/steal nametag",
            "Over-aspected added to gimmicks, grow with each buff on you, and optionally shrink from vulnerability stacks.",
            "Max per gift can pass 100% of your size.",
        ]),
        new("2.0.7.1",
        [
            "Tribute growth added under Size Theft. A /gift can grow them without taking that size from you.",
        ]),
        new("2.0.7.0",
        [
            "Size theft added with /steal and /gift commands, check the gimmicks tab.",
            "Default speed is now 1",
            "Local smoothing inserted to ease latency",
            "Aether Primed added to curses, keep attacking and burning MP to reduce those stacks or GROW trying!",
        ]),
        new("2.0.6.0",
        [
            "Curses start in a duty, or with /curse. Withering shrinks, Swelling grows, Unstable jumps around, and Aether Starved drains faster as its stacks climb.",
            "Aether Siphon grows you when something dies nearby.",
            "A curse can show in Moodles. Its name, text, icon, and frame are on the Customization tab.",
            "Pairs show online and paused. Click a name to rename it.",
            "PVP enforced off.",
        ]),
        new("2.0.5.1",
        [
            "Changing zones puts you at your size right away, smoothed out slower growth periods, and make hitbox scale visually.",
        ]),
        new("2.0.5.0",
        [
            "Sync uses pair codes. Right-click a player to request a pair, and your scale is sent only when it changes.",
        ]),
        new("2.0.0.0",
        [
            "Size Change Revamped has its own settings window. Open it with /scr.",
        ]),
    ];
}
