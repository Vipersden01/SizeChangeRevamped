namespace SizeChange;

public static class Changelog
{
    public sealed record Entry(string Version, string[] Notes);

    public static readonly Entry[] Entries =
    [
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
