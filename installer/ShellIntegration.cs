using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace BirdsHunterInstaller;

/// <summary>Add/Remove Programs entry and Start menu shortcut for the installer.</summary>
public static class ShellIntegration
{
    private const string DefaultUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BirdsHunterOffline";
    internal static string UninstallKey { get; set; } = DefaultUninstallKey;
    private const string DisplayName = "Birds Hunter Offline Mod";

    internal static string? ShortcutPathOverride { get; set; }

    public static string ShortcutPath => ShortcutPathOverride ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Microsoft", "Windows", "Start Menu", "Programs", "Birds Hunter Offline Installer.lnk");

    public static string StartMenuFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Microsoft", "Windows", "Start Menu", "Programs");

    /// <summary>Records the mod in Settings > Apps so it can be removed without hunting for the exe.</summary>
    public static void Register(string gameDir, string tag, Action<string> log) =>
        RegisterEntry(DesktopAppPath(SelfUpdater.ExecutablePath), gameDir, tag, log);

    internal static string? DesktopAppPath(string? enginePath)
    {
        if (string.IsNullOrWhiteSpace(enginePath)) return null;
        var engineDirectory = Path.GetDirectoryName(enginePath);
        if (engineDirectory == null) return enginePath;

        var candidates = new[]
        {
            Path.Combine(engineDirectory, "Birds Hunter Offline Installer.exe"),
            Path.GetFullPath(Path.Combine(engineDirectory, "..", "Birds Hunter Offline Installer.exe"))
        };
        return candidates.FirstOrDefault(File.Exists) ?? enginePath;
    }

    internal static void RegisterEntry(string? self, string gameDir, string tag, Action<string> log)
    {
        if (self == null)
        {
            log("Skipped Add/Remove Programs entry (running from a development build).");
            return;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
            if (key == null) return;

            key.SetValue("DisplayName", DisplayName, RegistryValueKind.String);
            key.SetValue("DisplayVersion", tag.TrimStart('v', 'V'), RegistryValueKind.String);
            key.SetValue("Publisher", "manifest-dex", RegistryValueKind.String);
            key.SetValue("InstallLocation", gameDir, RegistryValueKind.String);
            key.SetValue("UninstallString", $"\"{self}\"", RegistryValueKind.String);
            key.SetValue("DisplayIcon", IconSource(self, gameDir), RegistryValueKind.String);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            key.SetValue("EstimatedSize", EstimateKb(gameDir), RegistryValueKind.DWord);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            log("Could not add the Add/Remove Programs entry: " + ex.Message);
        }

        CreateShortcut(self);
    }

    public static void Unregister(Action<string> log)
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            log("Could not remove the Add/Remove Programs entry: " + ex.Message);
        }

        try
        {
            if (File.Exists(ShortcutPath)) File.Delete(ShortcutPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log("Could not remove the Start menu shortcut: " + ex.Message);
        }
    }

    private static string IconSource(string self, string gameDir)
    {
        foreach (var name in new[] { "BirdsHunter.exe", "Birds Hunter.exe" })
        {
            var exe = Path.Combine(gameDir, name);
            if (File.Exists(exe)) return exe;
        }
        return self;
    }

    private static int EstimateKb(string gameDir)
    {
        try
        {
            long bytes = 0;
            foreach (var dir in new[] { Path.Combine(gameDir, "BepInEx"), Path.Combine(gameDir, "dotnet") })
                if (Directory.Exists(dir))
                    foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                        bytes += new FileInfo(file).Length;
            return (int)Math.Min(int.MaxValue, bytes / 1024);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    internal static bool CreateShortcut(string target, string? shortcutPath = null)
    {
        var path = shortcutPath ?? ShortcutPath;
        var created = false;
        var thread = new Thread(() =>
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var link = (IShellLinkW)new ShellLink();
                try
                {
                    link.SetPath(target);
                    link.SetArguments("");
                    link.SetDescription("Install or update the Birds Hunter offline mod");
                    link.SetIconLocation(target, 0);
                    link.SetWorkingDirectory(Path.GetDirectoryName(target) ?? "");
                    ((IPersistFile)link).Save(path, true);
                    created = true;
                }
                finally
                {
                    Marshal.ReleaseComObject(link);
                }
            }
            catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or InvalidCastException)
            {
                Ui.Dim("Start menu shortcut not created: " + ex.Message);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join();
        return created;
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink
    {
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath(IntPtr file, int maxPath, IntPtr data, uint flags);
        void GetIDList(out IntPtr itemIdList);
        void SetIDList(IntPtr itemIdList);
        void GetDescription(IntPtr name, int maxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory(IntPtr dir, int maxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments(IntPtr args, int maxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation(IntPtr icon, int maxPath, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string icon, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pathRel, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }

    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid classId);
        void IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string fileName, uint mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string? fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string fileName);
        void GetCurFile(out IntPtr fileName);
    }
}
