using System.Diagnostics;
using System.Globalization;
using System.IO;
using GenshinOverlay.App.Native;
using GenshinOverlay.Core;
using GenshinOverlay.Core.SystemIntegration;
using Microsoft.Win32;

namespace GenshinOverlay.App.Services;

internal sealed record WindowsIntegrationOptions
{
    public string UninstallSubKey { get; init; } = SystemIntegrationModels.UninstallRegistrySubKey;
    public IReadOnlyList<string> LegacyUninstallSubKeys { get; init; } = SystemIntegrationModels.LegacyUninstallRegistrySubKeys;
    public string RunSubKey { get; init; } = SystemIntegrationModels.RunRegistrySubKey;
    public IReadOnlyList<string> LegacyRunValueNames { get; init; } = SystemIntegrationModels.LegacyRunValueNames;
    public string StartMenuProgramsDir { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
    public string DesktopDir { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public string? ExePathOverride { get; init; }
}

internal sealed class WindowsIntegrationService
{
    private readonly WindowsIntegrationOptions _options;

    public WindowsIntegrationService(WindowsIntegrationOptions? options = null)
    {
        _options = options ?? new WindowsIntegrationOptions();
    }

    public string GetCurrentExePath()
    {
        if (!string.IsNullOrWhiteSpace(_options.ExePathOverride))
        {
            return Path.GetFullPath(_options.ExePathOverride);
        }

        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            return Path.GetFullPath(processPath);
        }

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, $"{AppInfo.AppName}.exe"));
    }

    public string GetStartMenuFolderPath() =>
        Path.Combine(_options.StartMenuProgramsDir, AppInfo.StartMenuSubfolder);

    public string GetStartMenuShortcutPath() =>
        Path.Combine(GetStartMenuFolderPath(), AppInfo.ShortcutFileName);

    public string GetDesktopShortcutPath() =>
        Path.Combine(_options.DesktopDir, AppInfo.ShortcutFileName);

    public (bool StartMenuExists, bool DesktopExists) GetShortcutStatus() =>
        (File.Exists(GetStartMenuShortcutPath()), File.Exists(GetDesktopShortcutPath()));

    public void RunStartupRegistrationAndAutoHeal(string displayVersion)
    {
        try
        {
            EnsureUninstallRegistration(displayVersion);
        }
        catch
        {
            // Startup registration is best-effort and must not block app launch.
        }

        try
        {
            HealStartupRunRegistration();
        }
        catch
        {
            // Best-effort Run-key path healing.
        }

        try
        {
            HealExistingShortcuts();
        }
        catch
        {
            // Best-effort shortcut path healing.
        }
    }

    public void EnsureUninstallRegistration(string displayVersion)
    {
        var exePath = GetCurrentExePath();
        long exeSize = 0;
        try
        {
            if (File.Exists(exePath))
            {
                exeSize = new FileInfo(exePath).Length;
            }
        }
        catch
        {
            exeSize = 0;
        }

        var payload = SystemIntegrationModels.BuildUninstallPayload(exePath, displayVersion, exeSize);

        string? migratedInstallDate = null;
        var ownedLegacyKeys = FindOwnedLegacyUninstallSubKeys();
        foreach (var legacySubKey in ownedLegacyKeys)
        {
            if (migratedInstallDate is not null)
            {
                break;
            }

            try
            {
                using var legacyKey = Registry.CurrentUser.OpenSubKey(legacySubKey, writable: false);
                var legacyDate = legacyKey?.GetValue("InstallDate") as string;
                if (!string.IsNullOrWhiteSpace(legacyDate))
                {
                    migratedInstallDate = legacyDate;
                }
            }
            catch
            {
                // Ignore read errors on legacy keys.
            }
        }

        using var key = Registry.CurrentUser.CreateSubKey(_options.UninstallSubKey, writable: true);
        if (key is null)
        {
            return;
        }

        key.SetValue("DisplayName", payload.DisplayName, RegistryValueKind.String);
        key.SetValue("DisplayVersion", payload.DisplayVersion, RegistryValueKind.String);
        key.SetValue("Publisher", payload.Publisher, RegistryValueKind.String);
        key.SetValue("InstallLocation", payload.InstallLocation, RegistryValueKind.String);
        key.SetValue("DisplayIcon", payload.DisplayIcon, RegistryValueKind.String);
        key.SetValue("UninstallString", payload.UninstallString, RegistryValueKind.String);
        key.SetValue("QuietUninstallString", payload.QuietUninstallString, RegistryValueKind.String);
        key.SetValue("URLInfoAbout", payload.UrlInfoAbout, RegistryValueKind.String);
        key.SetValue("HelpLink", payload.HelpLink, RegistryValueKind.String);
        key.SetValue("NoModify", payload.NoModify, RegistryValueKind.DWord);
        key.SetValue("NoRepair", payload.NoRepair, RegistryValueKind.DWord);
        key.SetValue("MajorVersion", payload.MajorVersion, RegistryValueKind.DWord);
        key.SetValue("MinorVersion", payload.MinorVersion, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", payload.EstimatedSizeKb, RegistryValueKind.DWord);

        var existingInstallDate = key.GetValue("InstallDate") as string;
        if (string.IsNullOrWhiteSpace(existingInstallDate))
        {
            var installDate = migratedInstallDate ?? DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            key.SetValue("InstallDate", installDate, RegistryValueKind.String);
        }

        foreach (var legacySubKey in ownedLegacyKeys)
        {
            if (string.Equals(legacySubKey, _options.UninstallSubKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(legacySubKey, throwOnMissingSubKey: false);
            }
            catch
            {
                // Best-effort cleanup of owned legacy key.
            }
        }
    }

    public void HealStartupRunRegistration()
    {
        var exePath = GetCurrentExePath();
        using var runKey = Registry.CurrentUser.OpenSubKey(_options.RunSubKey, writable: true);
        if (runKey is null)
        {
            return;
        }

        foreach (var valueName in SystemIntegrationModels.RunValueNames)
        {
            if (runKey.GetValue(valueName) is string existing &&
                SystemIntegrationModels.TryHealRunCommandValue(existing, exePath, out var healed))
            {
                runKey.SetValue(valueName, healed, RegistryValueKind.String);
            }
        }

        foreach (var legacyValueName in _options.LegacyRunValueNames)
        {
            if (string.Equals(legacyValueName, AppInfo.UninstallKeyName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (runKey.GetValue(legacyValueName) is string existing &&
                SystemIntegrationModels.IsOwnedByThisApp(existing))
            {
                if (runKey.GetValue(AppInfo.UninstallKeyName) is null)
                {
                    var migrated = SystemIntegrationModels.TryHealRunCommandValue(existing, exePath, out var healed)
                        ? healed
                        : existing;
                    runKey.SetValue(AppInfo.UninstallKeyName, migrated, RegistryValueKind.String);
                }

                runKey.DeleteValue(legacyValueName, throwOnMissingValue: false);
            }
        }
    }

    public void HealExistingShortcuts()
    {
        var exePath = GetCurrentExePath();
        HealShortcutGroup(
            canonicalPath: GetStartMenuShortcutPath(),
            legacyPaths: GetLegacyStartMenuShortcutPaths(),
            currentExePath: exePath);

        HealShortcutGroup(
            canonicalPath: GetDesktopShortcutPath(),
            legacyPaths: GetLegacyDesktopShortcutPaths(),
            currentExePath: exePath);
    }

    public (bool Success, string Message) CreateOrUpdateStartMenuShortcut()
    {
        try
        {
            var exePath = GetCurrentExePath();
            var targetPath = GetStartMenuShortcutPath();
            ShellLinkHelper.WriteShortcut(targetPath, exePath, AppInfo.ShortcutDescription);
            DeleteFilesQuietly(GetLegacyStartMenuShortcutPaths());
            return (true, $"Start Menu shortcut added under Programs\\{AppInfo.StartMenuSubfolder}.");
        }
        catch (Exception ex)
        {
            return (false, $"Could not create Start Menu shortcut: {ex.Message}");
        }
    }

    public (bool Success, string Message) CreateOrUpdateDesktopShortcut()
    {
        try
        {
            var exePath = GetCurrentExePath();
            var targetPath = GetDesktopShortcutPath();
            ShellLinkHelper.WriteShortcut(targetPath, exePath, AppInfo.ShortcutDescription);
            DeleteFilesQuietly(GetLegacyDesktopShortcutPaths());
            return (true, "Desktop shortcut added.");
        }
        catch (Exception ex)
        {
            return (false, $"Could not create Desktop shortcut: {ex.Message}");
        }
    }

    public void Uninstall(bool stopRunningInstance = true)
    {
        if (stopRunningInstance)
        {
            TryStopOtherRunningInstances();
        }

        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(_options.UninstallSubKey, throwOnMissingSubKey: false);
        }
        catch
        {
            // Ignore cleanup errors for missing or inaccessible keys.
        }

        foreach (var legacySubKey in FindOwnedLegacyUninstallSubKeys())
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(legacySubKey, throwOnMissingSubKey: false);
            }
            catch
            {
                // Ignore cleanup errors for legacy keys.
            }
        }

        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(_options.RunSubKey, writable: true);
            if (runKey is not null)
            {
                foreach (var valueName in SystemIntegrationModels.RunValueNames)
                {
                    runKey.DeleteValue(valueName, throwOnMissingValue: false);
                }

                foreach (var legacyValueName in _options.LegacyRunValueNames)
                {
                    if (runKey.GetValue(legacyValueName) is string existing &&
                        SystemIntegrationModels.IsOwnedByThisApp(existing))
                    {
                        runKey.DeleteValue(legacyValueName, throwOnMissingValue: false);
                    }
                }
            }
        }
        catch
        {
            // Ignore cleanup errors.
        }

        DeleteFilesQuietly([GetStartMenuShortcutPath()]);
        DeleteFilesQuietly(GetLegacyStartMenuShortcutPaths());
        DeleteFilesQuietly([GetDesktopShortcutPath()]);
        DeleteFilesQuietly(GetLegacyDesktopShortcutPaths());
        TryRemoveEmptyDirectory(GetStartMenuFolderPath());
    }

    private IReadOnlyList<string> GetLegacyStartMenuShortcutPaths()
    {
        var paths = new List<string>
        {
            Path.Combine(_options.StartMenuProgramsDir, AppInfo.ShortcutFileName)
        };

        var folder = GetStartMenuFolderPath();
        foreach (var legacyName in SystemIntegrationModels.LegacyShortcutFileNames)
        {
            paths.Add(Path.Combine(folder, legacyName));
            paths.Add(Path.Combine(_options.StartMenuProgramsDir, legacyName));
        }

        return paths;
    }

    private IReadOnlyList<string> GetLegacyDesktopShortcutPaths()
    {
        var paths = new List<string>(SystemIntegrationModels.LegacyShortcutFileNames.Count);
        foreach (var legacyName in SystemIntegrationModels.LegacyShortcutFileNames)
        {
            paths.Add(Path.Combine(_options.DesktopDir, legacyName));
        }

        return paths;
    }

    private static void HealShortcutGroup(
        string canonicalPath,
        IReadOnlyList<string> legacyPaths,
        string currentExePath)
    {
        if (File.Exists(canonicalPath))
        {
            var needsHeal = !ShellLinkHelper.TryReadShortcut(canonicalPath, out var metadata) ||
                            metadata is null ||
                            SystemIntegrationModels.ShortcutNeedsHeal(metadata, currentExePath, AppInfo.ShortcutDescription);
            if (needsHeal)
            {
                ShellLinkHelper.WriteShortcut(canonicalPath, currentExePath, AppInfo.ShortcutDescription);
            }

            DeleteFilesQuietly(legacyPaths);
            return;
        }

        var hasLegacy = false;
        foreach (var legacyPath in legacyPaths)
        {
            if (File.Exists(legacyPath))
            {
                hasLegacy = true;
                break;
            }
        }

        if (hasLegacy)
        {
            ShellLinkHelper.WriteShortcut(canonicalPath, currentExePath, AppInfo.ShortcutDescription);
            DeleteFilesQuietly(legacyPaths);
        }
    }

    private List<string> FindOwnedLegacyUninstallSubKeys()
    {
        var owned = new List<string>();
        foreach (var legacySubKey in _options.LegacyUninstallSubKeys)
        {
            try
            {
                using var legacyKey = Registry.CurrentUser.OpenSubKey(legacySubKey, writable: false);
                if (legacyKey is null)
                {
                    continue;
                }

                var isOwned = SystemIntegrationModels.IsLegacyUninstallKeyOwnedByThisApp(
                    legacyKey.GetValue("DisplayIcon") as string,
                    legacyKey.GetValue("UninstallString") as string,
                    legacyKey.GetValue("InstallLocation") as string,
                    legacyKey.GetValue("DisplayName") as string);
                if (isOwned)
                {
                    owned.Add(legacySubKey);
                }
            }
            catch
            {
                // Ignore inaccessible legacy keys.
            }
        }

        return owned;
    }

    private static void TryStopOtherRunningInstances()
    {
        var msg = Win32Interop.RegisterWindowMessageW(AppInfo.RequestExitWindowMessageName);
        if (msg != 0)
        {
            Win32Interop.PostMessageW(Win32Interop.HWND_BROADCAST, msg, nint.Zero, nint.Zero);
        }

        var legacyMsg = Win32Interop.RegisterWindowMessageW(AppInfo.LegacyRequestExitWindowMessageName);
        if (legacyMsg != 0 && legacyMsg != msg)
        {
            Win32Interop.PostMessageW(Win32Interop.HWND_BROADCAST, legacyMsg, nint.Zero, nint.Zero);
        }

        var currentPid = Environment.ProcessId;
        var deadline = Environment.TickCount64 + 2500;
        while (Environment.TickCount64 < deadline)
        {
            var otherRunning = false;
            var processes = Process.GetProcessesByName(AppInfo.AppName);
            try
            {
                foreach (var proc in processes)
                {
                    if (proc.Id != currentPid)
                    {
                        otherRunning = true;
                        break;
                    }
                }
            }
            finally
            {
                foreach (var proc in processes)
                {
                    proc.Dispose();
                }
            }

            if (!otherRunning)
            {
                break;
            }

            Thread.Sleep(100);
        }
    }

    private static void DeleteFilesQuietly(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Best-effort file cleanup.
            }
        }
    }

    private static void TryRemoveEmptyDirectory(string dirPath)
    {
        try
        {
            if (Directory.Exists(dirPath) && !Directory.EnumerateFileSystemEntries(dirPath).Any())
            {
                Directory.Delete(dirPath, recursive: false);
            }
        }
        catch
        {
            // Keep folder if non-empty or inaccessible.
        }
    }
}
