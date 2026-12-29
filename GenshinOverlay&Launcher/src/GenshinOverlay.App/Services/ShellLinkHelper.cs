using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using GenshinOverlay.Core.SystemIntegration;

namespace GenshinOverlay.App.Services;

internal static class ShellLinkHelper
{
    private const int MaxPathBuffer = 1024;
    private const int MaxDescriptionBuffer = 1024;
    private const uint SLGP_RAWPATH = 4;

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private sealed class ShellLink
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, nint pfd, uint fFlags);
        void GetIDList(out nint ppidl);
        void SetIDList(nint pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(nint hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    public static bool TryReadShortcut(string lnkPath, out ShortcutMetadata? metadata)
    {
        metadata = null;
        if (!File.Exists(lnkPath))
        {
            return false;
        }

        object? comObject = null;
        try
        {
            comObject = new ShellLink();
            var link = (IShellLinkW)comObject;
            var persist = (IPersistFile)comObject;
            persist.Load(lnkPath, 0);

            var target = new StringBuilder(MaxPathBuffer);
            link.GetPath(target, target.Capacity, nint.Zero, SLGP_RAWPATH);
            if (target.Length == 0)
            {
                link.GetPath(target, target.Capacity, nint.Zero, 0);
            }

            var workDir = new StringBuilder(MaxPathBuffer);
            link.GetWorkingDirectory(workDir, workDir.Capacity);

            var iconPath = new StringBuilder(MaxPathBuffer);
            link.GetIconLocation(iconPath, iconPath.Capacity, out var iconIndex);

            var description = new StringBuilder(MaxDescriptionBuffer);
            link.GetDescription(description, description.Capacity);

            metadata = new ShortcutMetadata(
                TargetPath: target.ToString(),
                WorkingDirectory: workDir.ToString(),
                IconLocation: iconPath.ToString(),
                IconIndex: iconIndex,
                Description: description.ToString());
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (comObject is not null && Marshal.IsComObject(comObject))
            {
                Marshal.FinalReleaseComObject(comObject);
            }
        }
    }

    public static void WriteShortcut(string lnkPath, string targetExePath, string description)
    {
        var fullTarget = Path.GetFullPath(targetExePath);
        var workingDir = Path.GetDirectoryName(fullTarget) ?? string.Empty;
        var parentDir = Path.GetDirectoryName(lnkPath);
        if (!string.IsNullOrEmpty(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        object? comObject = null;
        try
        {
            comObject = new ShellLink();
            var link = (IShellLinkW)comObject;
            link.SetPath(fullTarget);
            link.SetWorkingDirectory(workingDir);
            link.SetIconLocation(fullTarget, 0);
            link.SetDescription(description);

            var persist = (IPersistFile)comObject;
            persist.Save(lnkPath, fRemember: true);
        }
        finally
        {
            if (comObject is not null && Marshal.IsComObject(comObject))
            {
                Marshal.FinalReleaseComObject(comObject);
            }
        }
    }
}
