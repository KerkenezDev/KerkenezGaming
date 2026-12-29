namespace GenshinOverlay.Core;

public static class AppInfo
{
    public const string AppName = "GenshinOverlayLauncher";
    public const string DisplayName = "Kerkenez Genshin Overlay & Launcher";
    public const string AppDataFolderName = "Kerkenez\\GenshinOverlay";
    public const string UninstallKeyName = "KerkenezGaming";
    public const string UninstallDisplayName = "Kerkenez Gaming";
    public const string Publisher = "KerkenezDev";
    public const string UrlInfoAbout = "https://github.com/KerkenezDev/KerkenezGaming";
    public const string ShortcutFileName = "Kerkenez Gaming.lnk";
    public const string StartMenuSubfolder = "Kerkenez";
    public const string ShortcutDescription = "Kerkenez Genshin Overlay & Launcher";
    public const string RequestExitWindowMessageName = "KerkenezGaming_RequestExit";

    public static readonly IReadOnlyList<string> SupportedGameProcessNames =
    [
        "GenshinImpact",
        "YuanShen"
    ];
}
