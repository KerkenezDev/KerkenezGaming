namespace GenshinOverlay.Core.Config;

public sealed class LauncherSettings
{
    public string GameExecutablePath { get; set; } = string.Empty;
    public bool UsePopupWindow { get; set; } = true;
    public string ExtraLaunchArguments { get; set; } = string.Empty;
    public bool AutoLaunchGameOnStartup { get; set; } = false;
    public bool AutoExitWhenGameCloses { get; set; } = false;
}
