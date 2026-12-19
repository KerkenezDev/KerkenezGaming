using System.ComponentModel;
using System.Diagnostics;
using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Launcher;

namespace GenshinOverlay.App.Services;

internal static class GameLauncherService
{
    public static (bool Success, string Message) Launch(LauncherSettings settings)
    {
        var validation = GameLaunchCommandBuilder.Build(settings);
        if (!validation.IsValid || validation.Plan is null)
        {
            return (false, validation.ErrorMessage ?? "Invalid launch configuration.");
        }

        var plan = validation.Plan;
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = plan.ExecutablePath,
                Arguments = plan.Arguments,
                WorkingDirectory = plan.WorkingDirectory,
                UseShellExecute = true
            };

            Process.Start(startInfo);
            var suffix = string.IsNullOrEmpty(plan.Arguments) ? string.Empty : $" ({plan.Arguments})";
            return (true, $"Launched {System.IO.Path.GetFileName(plan.ExecutablePath)}{suffix}");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (false, "Launch cancelled at elevation prompt (UAC).");
        }
        catch (Win32Exception ex)
        {
            return (false, $"Launch failed: {ex.Message}");
        }
        catch (Exception ex)
        {
            return (false, $"Unexpected launch error: {ex.Message}");
        }
    }
}
