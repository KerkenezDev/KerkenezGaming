namespace GenshinOverlay.Core;

public static class AppInfo
{
    public const string AppName = "GenshinOverlayLauncher";
    public const string DisplayName = "Kerkenez Genshin Overlay & Launcher";
    public const string AppDataFolderName = "Kerkenez\\GenshinOverlay";
    public const string UninstallKeyName = "KerkenezGaming-genshin-overlay";
    public const string UninstallDisplayName = "Genshin Overlay & Launcher";
    public const string Publisher = "KerkenezDev";
    public const string UrlInfoAbout = "https://github.com/KerkenezDev/KerkenezGaming";
    public const string ShortcutFileName = "Genshin Overlay & Launcher.lnk";
    public const string StartMenuSubfolder = "Kerkenez";
    public const string ShortcutDescription = "Kerkenez Genshin Overlay & Launcher";
    public const string RequestExitWindowMessageName = "KerkenezGaming_GenshinOverlay_RequestExit";
    public const string LegacyRequestExitWindowMessageName = "KerkenezGaming_RequestExit";

    public static readonly IReadOnlyList<string> SupportedGameProcessNames =
    [
        "GenshinImpact",
        "YuanShen"
    ];
}
