namespace SizeChange;

public static class Changelog
{
    public sealed record Entry(string Version, string[] Notes);

    public static readonly Entry[] Entries =
    [
        new("2.0.5.0",
        [
            "Sync uses pairs. You only see scale changes from people you are paired with.",
            "Sync only sends your scale when it changes.",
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
