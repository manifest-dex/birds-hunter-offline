using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BirdsHunterInstaller;

/// <summary>Allows the engine to run only when launched by the desktop UI.</summary>
internal static class DesktopUiGuard
{
    private const string ParentPidVariable = "BHO_DESKTOP_UI_PARENT_PID";
    private const uint SnapshotProcesses = 0x00000002;
    private const string ReleaseUiName = "Birds Hunter Offline Installer.exe";
    private const string DevelopmentUiName = "birds-hunter-installer.exe";

    internal static bool IsAuthorized(out string reason)
    {
        reason = "Open the Birds Hunter Offline desktop app and use its controls to manage the mod.";
        if (!uint.TryParse(Environment.GetEnvironmentVariable(ParentPidVariable), out var expectedParentPid)
            || expectedParentPid == 0
            || !TryGetParentProcessId((uint)Environment.ProcessId, out var parentPid)
            || parentPid != expectedParentPid)
            return false;

        try
        {
            using var parent = Process.GetProcessById((int)parentPid);
            var executable = parent.MainModule?.FileName;
            var name = executable == null ? null : Path.GetFileName(executable);
            return string.Equals(name, ReleaseUiName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, DevelopmentUiName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static bool TryGetParentProcessId(uint processId, out uint parentProcessId)
    {
        parentProcessId = 0;
        var snapshot = CreateToolhelp32Snapshot(SnapshotProcesses, 0);
        if (snapshot == new IntPtr(-1)) return false;

        try
        {
            var entry = new ProcessEntry32
            {
                Size = (uint)Marshal.SizeOf<ProcessEntry32>(),
                ExecutableFile = string.Empty
            };
            if (!Process32First(snapshot, ref entry)) return false;
            do
            {
                if (entry.ProcessId != processId) continue;
                parentProcessId = entry.ParentProcessId;
                return parentProcessId != 0;
            } while (Process32Next(snapshot, ref entry));
            return false;
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int BasePriority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExecutableFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
