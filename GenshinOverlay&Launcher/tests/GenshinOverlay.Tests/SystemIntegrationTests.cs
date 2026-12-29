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
        Assert.Equal("Kerkenez Gaming", payload.DisplayName);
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
    public void WindowsIntegrationService_RegistersHealsCreatesShortcutsAndUninstallsCleanly()
    {
        var id = Guid.NewGuid().ToString("N");
        var testRootKey = $@"Software\KerkenezGaming_Test_{id}";
        var uninstallKey = $@"{testRootKey}\Uninstall";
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
                RunSubKey = runKey,
                StartMenuProgramsDir = programsDir,
                DesktopDir = desktopDir,
                ExePathOverride = newExe
            });

            // 1. Register Uninstall key and verify InstallDate is preserved across heals.
            svc.EnsureUninstallRegistration("1.0.0");
            using (var key = Registry.CurrentUser.OpenSubKey(uninstallKey, writable: true)!)
            {
                Assert.Equal("Kerkenez Gaming", key.GetValue("DisplayName"));
                Assert.Equal("1.0.0", key.GetValue("DisplayVersion"));
                Assert.Equal("KerkenezDev", key.GetValue("Publisher"));
                Assert.Equal(newDir, key.GetValue("InstallLocation"));
                Assert.Equal($"{newExe},0", key.GetValue("DisplayIcon"));
                Assert.Equal($"\"{newExe}\" --uninstall", key.GetValue("UninstallString"));
                Assert.Equal($"\"{newExe}\" --uninstall --quiet", key.GetValue("QuietUninstallString"));
                Assert.Equal("https://github.com/KerkenezDev/KerkenezGaming", key.GetValue("URLInfoAbout"));

                // Simulate stale values & a historical InstallDate.
                key.SetValue("InstallDate", "20250101");
                key.SetValue("InstallLocation", oldDir);
                key.SetValue("DisplayIcon", $"{oldExe},0");
                key.SetValue("UninstallString", $"\"{oldExe}\" --uninstall");
            }

            svc.EnsureUninstallRegistration("1.0.1");
            using (var key = Registry.CurrentUser.OpenSubKey(uninstallKey, writable: false)!)
            {
                Assert.Equal("1.0.1", key.GetValue("DisplayVersion"));
                Assert.Equal(newDir, key.GetValue("InstallLocation"));
                Assert.Equal($"{newExe},0", key.GetValue("DisplayIcon"));
                Assert.Equal($"\"{newExe}\" --uninstall", key.GetValue("UninstallString"));
                Assert.Equal("20250101", key.GetValue("InstallDate"));
            }

            // 2. Run key healing must NEVER create missing values, and MUST heal existing stale values.
            svc.HealStartupRunRegistration();
            Assert.Null(Registry.CurrentUser.OpenSubKey(runKey, writable: false));

            using (var rk = Registry.CurrentUser.CreateSubKey(runKey, writable: true)!)
            {
                rk.SetValue(AppInfo.UninstallKeyName, $"\"{oldExe}\" --no-elevate", RegistryValueKind.String);
                rk.SetValue(AppInfo.AppName, $"{oldExe} --steam-launch", RegistryValueKind.String);
            }

            svc.HealStartupRunRegistration();
            using (var rk = Registry.CurrentUser.OpenSubKey(runKey, writable: false)!)
            {
                Assert.Equal($"\"{newExe}\" --no-elevate", rk.GetValue(AppInfo.UninstallKeyName));
                Assert.Equal($"\"{newExe}\" --steam-launch", rk.GetValue(AppInfo.AppName));
            }

            // 3. Auto-heal must NOT recreate missing shortcuts.
            svc.HealExistingShortcuts();
            Assert.Equal((false, false), svc.GetShortcutStatus());

            // 4. Legacy top-level Start Menu shortcut migrates into Programs\Kerkenez on heal.
            var legacyTopLevelStartMenu = Path.Combine(programsDir, AppInfo.ShortcutFileName);
            ShellLinkHelper.WriteShortcut(legacyTopLevelStartMenu, oldExe, "Old");
            svc.HealExistingShortcuts();
            Assert.False(File.Exists(legacyTopLevelStartMenu));
            Assert.True(File.Exists(svc.GetStartMenuShortcutPath()));
            Assert.True(ShellLinkHelper.TryReadShortcut(svc.GetStartMenuShortcutPath(), out var migratedMeta));
            Assert.NotNull(migratedMeta);
            Assert.False(SystemIntegrationModels.ShortcutNeedsHeal(migratedMeta!, newExe, AppInfo.ShortcutDescription));

            // 5. Desktop shortcut created via Settings action & drifted shortcut auto-heals on launch.
            var (deskOk, _) = svc.CreateOrUpdateDesktopShortcut();
            Assert.True(deskOk);
            Assert.Equal((true, true), svc.GetShortcutStatus());

            ShellLinkHelper.WriteShortcut(svc.GetDesktopShortcutPath(), oldExe, "Stale");
            svc.HealExistingShortcuts();
            Assert.True(ShellLinkHelper.TryReadShortcut(svc.GetDesktopShortcutPath(), out var healedDesk));
            Assert.NotNull(healedDesk);
            Assert.False(SystemIntegrationModels.ShortcutNeedsHeal(healedDesk!, newExe, AppInfo.ShortcutDescription));

            // 6. Uninstall preserves sibling shortcuts in Programs\Kerkenez.
            var siblingShortcut = Path.Combine(svc.GetStartMenuFolderPath(), "Other Kerkenez App.lnk");
            File.WriteAllText(siblingShortcut, "sibling");

            svc.Uninstall(stopRunningInstance: false);
            Assert.Null(Registry.CurrentUser.OpenSubKey(uninstallKey, writable: false));
            using (var rk = Registry.CurrentUser.OpenSubKey(runKey, writable: false)!)
            {
                Assert.Null(rk.GetValue(AppInfo.UninstallKeyName));
                Assert.Null(rk.GetValue(AppInfo.AppName));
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
