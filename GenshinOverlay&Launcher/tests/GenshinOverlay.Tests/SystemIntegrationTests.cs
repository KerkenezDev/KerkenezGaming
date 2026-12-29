using System.IO;
using GenshinOverlay.App.Services;
using GenshinOverlay.Core;
using GenshinOverlay.Core.SystemIntegration;
using Microsoft.Win32;

namespace GenshinOverlay.Tests;

public class SystemIntegrationTests
{
    [Fact]
    public void AppVersionHelper_NormalizesInformationalAndFallbackVersions()
    {
        Assert.Equal("1.0.1", AppVersionHelper.NormalizeDisplayVersion("1.0.1+abc123def", new Version(0, 0, 0, 0)));
        Assert.Equal("2.3.4-beta.1", AppVersionHelper.NormalizeDisplayVersion("v2.3.4-beta.1+sha", new Version(1, 0, 0, 0)));
        Assert.Equal("1.2.3", AppVersionHelper.NormalizeDisplayVersion("  ", new Version(1, 2, 3, 0)));
        Assert.Equal("1.0.0", AppVersionHelper.NormalizeDisplayVersion(null, null));

        Assert.Equal((1, 2), AppVersionHelper.ParseMajorMinor("v1.2.3-rc.1+abc"));
        Assert.Equal((3, 0), AppVersionHelper.ParseMajorMinor("3.0.4"));
        Assert.Equal((1, 0), AppVersionHelper.ParseMajorMinor(""));
    }

    [Fact]
    public void BuildUninstallPayload_FormatsRequiredRegistryFields()
    {
        var exePath = Path.Combine(Path.GetTempPath(), "KerkenezTestDir", "GenshinOverlayLauncher.exe");
        var payload = SystemIntegrationModels.BuildUninstallPayload(exePath, "v1.0.1+deadbeef", 2049);

        var expectedFull = Path.GetFullPath(exePath);
        Assert.Equal("Genshin Overlay & Launcher", payload.DisplayName);
        Assert.Equal("1.0.1", payload.DisplayVersion);
        Assert.Equal("KerkenezDev", payload.Publisher);
        Assert.Equal(Path.GetDirectoryName(expectedFull), payload.InstallLocation);
        Assert.Equal($"{expectedFull},0", payload.DisplayIcon);
        Assert.Equal($"\"{expectedFull}\" --uninstall", payload.UninstallString);
        Assert.Equal($"\"{expectedFull}\" --uninstall --quiet", payload.QuietUninstallString);
        Assert.Equal("https://github.com/KerkenezDev/KerkenezGaming", payload.UrlInfoAbout);
        Assert.Equal(1, payload.MajorVersion);
        Assert.Equal(0, payload.MinorVersion);
        Assert.Equal(3, payload.EstimatedSizeKb);
        Assert.Equal(1, payload.NoModify);
        Assert.Equal(1, payload.NoRepair);
    }

    [Fact]
    public void TryHealRunCommandValue_UpdatesMovedPathsAndPreservesArgs()
    {
        var currentExe = Path.Combine(Path.GetTempPath(), "New Folder", "GenshinOverlayLauncher.exe");
        var fullCurrent = Path.GetFullPath(currentExe);

        Assert.False(SystemIntegrationModels.TryHealRunCommandValue($"\"{fullCurrent}\"", currentExe, out _));
        Assert.False(SystemIntegrationModels.TryHealRunCommandValue($"\"{fullCurrent}\" --no-elevate", currentExe, out _));

        Assert.True(SystemIntegrationModels.TryHealRunCommandValue(
            @"C:\OldDir\GenshinOverlayLauncher.exe --steam-launch",
            currentExe,
            out var healedUnquoted));
        Assert.Equal($"\"{fullCurrent}\" --steam-launch", healedUnquoted);

        Assert.True(SystemIntegrationModels.TryHealRunCommandValue(
            "\"C:\\Old Dir\\GenshinOverlayLauncher.exe\" --custom foo",
            currentExe,
            out var healedQuoted));
        Assert.Equal($"\"{fullCurrent}\" --custom foo", healedQuoted);
    }

    [Fact]
    public void ShortcutNeedsHeal_DetectsDriftedTargetWorkDirIconOrDescription()
    {
        var exe = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "KerkenezApp", "GenshinOverlayLauncher.exe"));
        var dir = Path.GetDirectoryName(exe)!;

        var good = new ShortcutMetadata(exe, dir, exe, 0, AppInfo.ShortcutDescription);
        Assert.False(SystemIntegrationModels.ShortcutNeedsHeal(good, exe, AppInfo.ShortcutDescription));

        Assert.True(SystemIntegrationModels.ShortcutNeedsHeal(good with { TargetPath = @"C:\Moved\GenshinOverlayLauncher.exe" }, exe, AppInfo.ShortcutDescription));
        Assert.True(SystemIntegrationModels.ShortcutNeedsHeal(good with { WorkingDirectory = @"C:\Moved" }, exe, AppInfo.ShortcutDescription));
        Assert.True(SystemIntegrationModels.ShortcutNeedsHeal(good with { IconIndex = 1 }, exe, AppInfo.ShortcutDescription));
        Assert.True(SystemIntegrationModels.ShortcutNeedsHeal(good with { Description = "Old" }, exe, AppInfo.ShortcutDescription));
    }

    [Fact]
    public void LegacyOwnershipHelpers_OnlyMatchGenshinOverlayLauncher()
    {
        Assert.True(SystemIntegrationModels.IsOwnedByThisApp("\"C:\\Apps\\GenshinOverlayLauncher.exe\" --no-elevate"));
        Assert.False(SystemIntegrationModels.IsOwnedByThisApp("\"C:\\Apps\\OtherGameTool.exe\""));

        Assert.True(SystemIntegrationModels.IsLegacyUninstallKeyOwnedByThisApp(
            displayIcon: @"C:\Apps\GenshinOverlayLauncher.exe,0",
            uninstallString: null,
            installLocation: null,
            displayName: "Kerkenez Gaming"));
        Assert.True(SystemIntegrationModels.IsLegacyUninstallKeyOwnedByThisApp(
            displayIcon: null,
            uninstallString: null,
            installLocation: null,
            displayName: "Kerkenez Gaming"));
        Assert.False(SystemIntegrationModels.IsLegacyUninstallKeyOwnedByThisApp(
            displayIcon: @"C:\Apps\OtherGamingTool.exe,0",
            uninstallString: "\"C:\\Apps\\OtherGamingTool.exe\" --uninstall",
            installLocation: @"C:\Apps",
            displayName: "Kerkenez Gaming"));
    }

    [Fact]
    public void WindowsIntegrationService_RegistersHealsMigratesLegacyAndUninstallsCleanly()
    {
        var id = Guid.NewGuid().ToString("N");
        var testRootKey = $@"Software\KerkenezGaming_Test_{id}";
        var uninstallKey = $@"{testRootKey}\Uninstall\KerkenezGaming-genshin-overlay";
        var legacyUninstallKey = $@"{testRootKey}\Uninstall\KerkenezGaming";
        var runKey = $@"{testRootKey}\Run";
        var tempRoot = Path.Combine(Path.GetTempPath(), $"kerkenez-gaming-test-{id}");
        var oldDir = Path.Combine(tempRoot, "old");
        var newDir = Path.Combine(tempRoot, "new");
        var programsDir = Path.Combine(tempRoot, "Programs");
        var desktopDir = Path.Combine(tempRoot, "Desktop");
        var oldExe = Path.Combine(oldDir, "GenshinOverlayLauncher.exe");
        var newExe = Path.Combine(newDir, "GenshinOverlayLauncher.exe");

        Directory.CreateDirectory(oldDir);
        Directory.CreateDirectory(newDir);
        Directory.CreateDirectory(programsDir);
        Directory.CreateDirectory(desktopDir);
        File.WriteAllBytes(oldExe, new byte[4096]);
        File.WriteAllBytes(newExe, new byte[4096]);

        try
        {
            var svc = new WindowsIntegrationService(new WindowsIntegrationOptions
            {
                UninstallSubKey = uninstallKey,
                LegacyUninstallSubKeys = [legacyUninstallKey],
                RunSubKey = runKey,
                LegacyRunValueNames = ["KerkenezGaming"],
                StartMenuProgramsDir = programsDir,
                DesktopDir = desktopDir,
                ExePathOverride = newExe
            });

            // 1. Owned legacy Uninstall\KerkenezGaming migrates InstallDate and is removed.
            using (var legacyKey = Registry.CurrentUser.CreateSubKey(legacyUninstallKey, writable: true)!)
            {
                legacyKey.SetValue("DisplayName", "Kerkenez Gaming");
                legacyKey.SetValue("DisplayIcon", $"{oldExe},0");
                legacyKey.SetValue("UninstallString", $"\"{oldExe}\" --uninstall");
                legacyKey.SetValue("InstallDate", "20241231");
            }

            svc.EnsureUninstallRegistration("1.0.2");
            Assert.Null(Registry.CurrentUser.OpenSubKey(legacyUninstallKey, writable: false));
            using (var key = Registry.CurrentUser.OpenSubKey(uninstallKey, writable: true)!)
            {
                Assert.Equal("Genshin Overlay & Launcher", key.GetValue("DisplayName"));
                Assert.Equal("1.0.2", key.GetValue("DisplayVersion"));
                Assert.Equal("KerkenezDev", key.GetValue("Publisher"));
                Assert.Equal(newDir, key.GetValue("InstallLocation"));
                Assert.Equal($"{newExe},0", key.GetValue("DisplayIcon"));
                Assert.Equal($"\"{newExe}\" --uninstall", key.GetValue("UninstallString"));
                Assert.Equal($"\"{newExe}\" --uninstall --quiet", key.GetValue("QuietUninstallString"));
                Assert.Equal("https://github.com/KerkenezDev/KerkenezGaming", key.GetValue("URLInfoAbout"));
                Assert.Equal("20241231", key.GetValue("InstallDate"));

                // Simulate stale values & a historical InstallDate.
                key.SetValue("InstallDate", "20250101");
                key.SetValue("InstallLocation", oldDir);
                key.SetValue("DisplayIcon", $"{oldExe},0");
                key.SetValue("UninstallString", $"\"{oldExe}\" --uninstall");
            }

            // Unrelated legacy key must NOT be deleted.
            using (var otherLegacyKey = Registry.CurrentUser.CreateSubKey(legacyUninstallKey, writable: true)!)
            {
                otherLegacyKey.SetValue("DisplayName", "Some Other App");
                otherLegacyKey.SetValue("DisplayIcon", @"C:\OtherApp\OtherTool.exe,0");
                otherLegacyKey.SetValue("UninstallString", "\"C:\\OtherApp\\OtherTool.exe\" --uninstall");
            }

            svc.EnsureUninstallRegistration("1.0.3");
            Assert.NotNull(Registry.CurrentUser.OpenSubKey(legacyUninstallKey, writable: false));
            using (var key = Registry.CurrentUser.OpenSubKey(uninstallKey, writable: false)!)
            {
                Assert.Equal("1.0.3", key.GetValue("DisplayVersion"));
                Assert.Equal(newDir, key.GetValue("InstallLocation"));
                Assert.Equal($"{newExe},0", key.GetValue("DisplayIcon"));
                Assert.Equal($"\"{newExe}\" --uninstall", key.GetValue("UninstallString"));
                Assert.Equal("20250101", key.GetValue("InstallDate"));
            }

            Registry.CurrentUser.DeleteSubKeyTree(legacyUninstallKey, throwOnMissingSubKey: false);

            // 2. Run key healing must NEVER create missing values, MUST heal existing stale values,
            //    and MUST migrate owned legacy Run\KerkenezGaming -> Run\KerkenezGaming-genshin-overlay.
            svc.HealStartupRunRegistration();
            Assert.Null(Registry.CurrentUser.OpenSubKey(runKey, writable: false));

            using (var rk = Registry.CurrentUser.CreateSubKey(runKey, writable: true)!)
            {
                rk.SetValue("KerkenezGaming", $"\"{oldExe}\" --no-elevate", RegistryValueKind.String);
                rk.SetValue(AppInfo.AppName, $"{oldExe} --steam-launch", RegistryValueKind.String);
            }

            svc.HealStartupRunRegistration();
            using (var rk = Registry.CurrentUser.OpenSubKey(runKey, writable: false)!)
            {
                Assert.Null(rk.GetValue("KerkenezGaming"));
                Assert.Equal($"\"{newExe}\" --no-elevate", rk.GetValue(AppInfo.UninstallKeyName));
                Assert.Equal($"\"{newExe}\" --steam-launch", rk.GetValue(AppInfo.AppName));
            }

            // Unrelated legacy Run value must NOT be touched.
            using (var rk = Registry.CurrentUser.OpenSubKey(runKey, writable: true)!)
            {
                rk.SetValue("KerkenezGaming", "\"C:\\OtherApp\\OtherTool.exe\"", RegistryValueKind.String);
            }
            svc.HealStartupRunRegistration();
            using (var rk = Registry.CurrentUser.OpenSubKey(runKey, writable: false)!)
            {
                Assert.Equal("\"C:\\OtherApp\\OtherTool.exe\"", rk.GetValue("KerkenezGaming"));
            }

            // 3. Auto-heal must NOT recreate missing shortcuts.
            svc.HealExistingShortcuts();
            Assert.Equal((false, false), svc.GetShortcutStatus());

            // 4. Legacy Start Menu shortcuts (top-level & "Kerkenez Gaming.lnk") migrate to Programs\Kerkenez\Genshin Overlay & Launcher.lnk.
            var legacyTopLevelStartMenu = Path.Combine(programsDir, AppInfo.ShortcutFileName);
            var legacyOldNameStartMenu = Path.Combine(svc.GetStartMenuFolderPath(), "Kerkenez Gaming.lnk");
            ShellLinkHelper.WriteShortcut(legacyTopLevelStartMenu, oldExe, "Old");
            ShellLinkHelper.WriteShortcut(legacyOldNameStartMenu, oldExe, "Old Name");
            svc.HealExistingShortcuts();
            Assert.False(File.Exists(legacyTopLevelStartMenu));
            Assert.False(File.Exists(legacyOldNameStartMenu));
            Assert.True(File.Exists(svc.GetStartMenuShortcutPath()));
            Assert.Equal("Genshin Overlay & Launcher.lnk", Path.GetFileName(svc.GetStartMenuShortcutPath()));
            Assert.True(ShellLinkHelper.TryReadShortcut(svc.GetStartMenuShortcutPath(), out var migratedMeta));
            Assert.NotNull(migratedMeta);
            Assert.False(SystemIntegrationModels.ShortcutNeedsHeal(migratedMeta!, newExe, AppInfo.ShortcutDescription));

            // 5. Legacy Desktop shortcut migrates and drifted shortcut auto-heals on launch.
            var legacyDesktop = Path.Combine(desktopDir, "Kerkenez Gaming.lnk");
            ShellLinkHelper.WriteShortcut(legacyDesktop, oldExe, "Old Desktop");
            svc.HealExistingShortcuts();
            Assert.False(File.Exists(legacyDesktop));
            Assert.Equal((true, true), svc.GetShortcutStatus());

            ShellLinkHelper.WriteShortcut(svc.GetDesktopShortcutPath(), oldExe, "Stale");
            svc.HealExistingShortcuts();
            Assert.True(ShellLinkHelper.TryReadShortcut(svc.GetDesktopShortcutPath(), out var healedDesk));
            Assert.NotNull(healedDesk);
            Assert.False(SystemIntegrationModels.ShortcutNeedsHeal(healedDesk!, newExe, AppInfo.ShortcutDescription));

            // 6. Uninstall preserves sibling shortcuts & unrelated legacy Run value, while cleaning owned keys/shortcuts.
            var siblingShortcut = Path.Combine(svc.GetStartMenuFolderPath(), "Other Kerkenez App.lnk");
            File.WriteAllText(siblingShortcut, "sibling");

            svc.Uninstall(stopRunningInstance: false);
            Assert.Null(Registry.CurrentUser.OpenSubKey(uninstallKey, writable: false));
            using (var rk = Registry.CurrentUser.OpenSubKey(runKey, writable: false)!)
            {
                Assert.Null(rk.GetValue(AppInfo.UninstallKeyName));
                Assert.Null(rk.GetValue(AppInfo.AppName));
                Assert.Equal("\"C:\\OtherApp\\OtherTool.exe\"", rk.GetValue("KerkenezGaming"));
            }
            Assert.Equal((false, false), svc.GetShortcutStatus());
            Assert.True(File.Exists(siblingShortcut));

            // 7. Re-create Start Menu shortcut without sibling, uninstall removes empty Programs\Kerkenez folder.
            File.Delete(siblingShortcut);
            Assert.True(svc.CreateOrUpdateStartMenuShortcut().Success);
            Assert.True(Directory.Exists(svc.GetStartMenuFolderPath()));
            svc.Uninstall(stopRunningInstance: false);
            Assert.False(Directory.Exists(svc.GetStartMenuFolderPath()));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(testRootKey, throwOnMissingSubKey: false);
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
