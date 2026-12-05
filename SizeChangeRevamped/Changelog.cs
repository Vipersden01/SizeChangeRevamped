namespace SizeChange;

public static class Changelog
{
    public sealed record Entry(string Version, string[] Notes);

    public static readonly Entry[] Entries =
    [
        new("2.0.6.0",
        [
            "Curses change how your size moves. A duty starts one, and /curse starts or stops one outside a duty.",
            "Withering shrinks you. Swelling grows you. Unstable jumps your size up or down.",
            "Aether Starved builds hunger up to 10 stacks. The first stack does not shrink you, and each one after shrinks you faster. Kills feed the hunger, a boss feeds a whole stack, and overfeeding at the first stack grows you.",
            "Aether Siphon grows you a little each time something dies near you.",
            "Limit size, on the General tab, caps your size from commands and from gimmicks.",
            "With Moodles installed, a curse can show there. Its name, text, icon, and frame are on the new Customization tab.",
            "Settings sections start collapsed, and Defaults asks before resetting.",
            "Pairs show whether they are online and paused. Click a name to rename it, and use the cog to pause or remove.",
            "Your own size now goes back to normal in PvP.",
            "Request Sync Pair only appears when you right-click a character.",
        ]),
        new("2.0.5.1",
        [
            "Changing zones or instances puts you at your size right away instead of growing into it.",
            "Your hitbox now matches your size.",
            "Slow growing and shrinking now shows smoothly for people you sync with.",
            "The \"Request sent\" message goes away once they accept.",
        ]),
        new("2.0.5.0",
        [
            "Sync now uses pairs. You and the other person both add each other's pair code from the Sync tab, extending soon.",
            "Your scale is sent when it changes, instead of all the time.",
            "Right-click a player and choose Request sync pair. They accept it in their Sync tab.",
        ]),
        new("2.0.0.0",
        [
            "Size Change Revamped has its own settings. Open the window with /scr.",
            "The config window is split into General, Gimmicks, Sync, and Changelog. The HP size toggle is now HP Determines Size on Gimmicks.",
            "A growth buff no longer makes characters shrink toward nothing.",
            "Leaving a zone while shrunk no longer keeps that size.",
            "Sync can list the characters on your account.",
        ]),
    ];
}
