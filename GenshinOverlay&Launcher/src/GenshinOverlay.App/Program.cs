using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using GenshinOverlay.App.Services;
using GenshinOverlay.Core;
using GenshinOverlay.Core.Launcher;

namespace GenshinOverlay.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (StartupElevationHelper.IsUninstallRequest(args))
        {
            return RunUninstall(args);
        }

        var env = ReadEnvironment();
        var isSteamLaunch = StartupElevationHelper.IsSteamLaunch(env, args);
        var isAdmin = IsCurrentProcessAdministrator();

        if (StartupElevationHelper.ShouldRequestElevation(isAdmin, args))
        {
            return LaunchElevatedSelf(args, isSteamLaunch);
        }

        App.LaunchedFromSteam = isSteamLaunch;
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    private static int RunUninstall(string[] args)
    {
        var quiet = StartupElevationHelper.IsQuietMode(args);
        try
        {
            var integration = new WindowsIntegrationService();
            integration.Uninstall(stopRunningInstance: true);

            if (!quiet)
            {
                MessageBox.Show(
                    $"Windows registration and shortcuts for {AppInfo.UninstallDisplayName} have been removed.\n\n" +
                    $"Your settings in %APPDATA%\\{AppInfo.AppDataFolderName} and the executable file were kept.",
                    AppInfo.UninstallDisplayName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            return 0;
        }
        catch (Exception ex)
        {
            if (!quiet)
            {
                MessageBox.Show(
                    $"Failed to remove Windows registration: {ex.Message}",
                    AppInfo.UninstallDisplayName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }

            return 1;
        }
    }

    private static int LaunchElevatedSelf(string[] args, bool isSteamLaunch)
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            return 1;
        }

        var relaunchArgs = StartupElevationHelper.BuildElevatedRelaunchArguments(args, isSteamLaunch);
        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = relaunchArgs,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory,
            Verb = "runas",
            UseShellExecute = true
        };

        Process? elevated;
        try
        {
            elevated = Process.Start(startInfo);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // User declined UAC prompt — exit quietly without error.
            return 0;
        }

        if (elevated is null)
        {
            return 0;
        }

        try
        {
            if (isSteamLaunch)
            {
                // Zero-CPU kernel wait so Steam keeps tracking playtime while the elevated app runs.
                elevated.WaitForExit();
                try
                {
                    return elevated.ExitCode;
                }
                catch
                {
                    return 0;
                }
            }
        }
        finally
        {
            elevated.Dispose();
        }

        return 0;
    }

    private static Dictionary<string, string?> ReadEnvironment()
    {
        var dict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key)
            {
                dict[key] = entry.Value as string;
            }
        }

        return dict;
    }

    private static bool IsCurrentProcessAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
