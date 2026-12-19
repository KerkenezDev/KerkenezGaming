namespace GenshinOverlay.Core;

public static class AppInfo
{
    public const string AppName = "GenshinOverlayLauncher";
    public const string DisplayName = "Kerkenez Genshin Overlay & Launcher";
    public const string AppDataFolderName = "Kerkenez\\GenshinOverlay";

    public static readonly IReadOnlyList<string> SupportedGameProcessNames =
    [
        "GenshinImpact",
        "YuanShen"
    ];
}
