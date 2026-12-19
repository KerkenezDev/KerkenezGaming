using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using GenshinOverlay.Core.Launcher;

namespace GenshinOverlay.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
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
