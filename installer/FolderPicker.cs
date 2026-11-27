using System.Runtime.InteropServices;

namespace BirdsHunterInstaller;

/// <summary>Native Windows folder dialog (IFileOpenDialog with FOS_PICKFOLDERS).</summary>
public static class FolderPicker
{
    private const uint FosPickFolders = 0x00000020;
    private const uint FosForceFileSystem = 0x00000040;
    private const uint FosPathMustExist = 0x00000800;
    private const uint SigdnFileSysPath = 0x80058000;

    private static Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");

    public static string? Pick(string title, string? initialFolder, out string? error)
    {
        string? result = null;
        string? failure = null;

        var thread = new Thread(() =>
        {
            try
            {
                result = PickCore(title, initialFolder);
            }
            catch (Exception ex)
            {
                failure = ex.Message;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join();

        error = failure;
        return result;
    }

    private static string? PickCore(string title, string? initialFolder)
    {
        var dialog = (IFileOpenDialog)new FileOpenDialog();
        try
        {
            dialog.SetOptions(FosPickFolders | FosForceFileSystem | FosPathMustExist);
            dialog.SetTitle(title);
            dialog.SetOkButtonLabel("select folder");

            if (!string.IsNullOrWhiteSpace(initialFolder) && Directory.Exists(initialFolder))
            {
                var folder = SHCreateItemFromParsingName(initialFolder, IntPtr.Zero, ref IidShellItem);
                dialog.SetFolder(folder);
                Marshal.ReleaseComObject(folder);
            }

            if (dialog.Show(IntPtr.Zero) != 0) return null;

            var item = dialog.GetResult();
            try
            {
                return item?.GetDisplayName(SigdnFileSysPath);
            }
            finally
            {
                if (item != null) Marshal.ReleaseComObject(item);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(dialog);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern IShellItem SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid riid);

    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    private class FileOpenDialog
    {
    }

    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint count, IntPtr filterSpec);
        void SetFileTypeIndex(uint index);
        uint GetFileTypeIndex();
        uint Advise(IntPtr events);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        uint GetOptions();
        void SetDefaultFolder(IShellItem item);
        void SetFolder(IShellItem item);
        IShellItem GetFolder();
        IShellItem GetCurrentSelection();
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetFileName();
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        IShellItem GetResult();
        void AddPlace(IShellItem item, int placement);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr filter);
        void GetResults(out IntPtr results);
        void GetSelectedItems(out IntPtr items);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr bindCtx, ref Guid handler, ref Guid riid, out IntPtr result);
        void GetParent(out IShellItem parent);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetDisplayName(uint format);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(IShellItem other, uint hint, out int order);
    }
}
