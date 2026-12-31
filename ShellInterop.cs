using System.Runtime.InteropServices;

namespace ExplorerUtils;

internal static class ShellInterop {

    private const int RecycleBin = 10;

    // FOF_NO_UI = SILENT | NOCONFIRMATION | NOCONFIRMMKDIR | NOERRORUI
    internal const uint NoUi = 0x0004 | 0x0010 | 0x0200 | 0x0400;
    internal const uint RenameOnCollision = 0x0008;
    internal const uint AllowUndo = 0x0040;
    internal const uint NoRecursion = 0x1000;
    internal const uint NoConnectedElements = 0x2000;
    internal const uint RecycleOnDelete = 0x00080000;
    internal const uint PreserveFileExtensions = 0x00200000;
    internal const uint AddUndoRecord = 0x20000000;
    internal const uint DeleteRecycleIfPossible = 0x0080; // TRANSFER_SOURCE_FLAGS in PreDeleteItem

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, nint context, in Guid id, out IShellItem item);

    [DllImport("shell32.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void SHGetItemFromObject([MarshalAs(UnmanagedType.IUnknown)] object source, in Guid id,
        out IShellItem item);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern void SHChangeNotify(int eventId, uint flags, string path, nint unused);

    public static IShellItem Item(string path) {

        SHCreateItemFromParsingName(path, 0, typeof(IShellItem).GUID, out var item);

        return item;
    }

    public static void RestoreRecycled(Change change) {

        // Resolve the exact item returned by PostDeleteItem. A filename alone is ambiguous in the bin.
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!;
        dynamic? bin = null;
        dynamic? item = null;

        try {

            bin = shell.NameSpace(RecycleBin);
            item = bin.ParseName(change.NewPath);

            if (item is null || !FilePlan.PathComparer.Equals((string)item.Path, change.NewPath) ||
                !FilePlan.PathComparer.Equals((string)item.ExtendedProperty("System.Recycle.DeletedFrom"),
                    Path.GetDirectoryName(change.OriginalPath)) ||
                !FilePlan.PathComparer.Equals((string)item.ExtendedProperty("System.FileName"),
                    Path.GetFileName(change.OriginalPath))) {
                throw new IOException("The original Recycle Bin entry could not be verified.");
            }

            RestoreWithoutUi((object)item);

            if (File.Exists(change.NewPath) || !change.Matches(change.OriginalPath)) {
                throw new IOException("Windows could not restore the file from the Recycle Bin.");
            }

        } finally {

            if (item is not null) {
                Marshal.ReleaseComObject(item);
            }

            if (bin is not null) {
                Marshal.ReleaseComObject(bin);
            }

            Marshal.ReleaseComObject(shell);
        }
    }

    // FolderItem.InvokeVerb cannot suppress Shell dialogs. Invoke the same verb on the verified bin item.
    private static void RestoreWithoutUi(object item) {

        SHGetItemFromObject(item, typeof(IShellItem).GUID, out var entry);
        var handler = new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5"); // BHID_SFUIObject

        try {

            entry.BindToHandler(0, handler, typeof(IContextMenu).GUID, out var menu);

            try {

                menu.InvokeCommand(new InvokeCommandInfo {
                    Size = Marshal.SizeOf<InvokeCommandInfo>(),
                    Mask = 0x0400, // CMIC_MASK_FLAG_NO_UI
                    Verb = "undelete"
                });

            } finally {

                Marshal.ReleaseComObject(menu);
            }

        } finally {

            Marshal.ReleaseComObject(entry);
        }
    }

    public static void Refresh(string folder) {

        // SHCNE_UPDATEDIR, SHCNF_PATHW | SHCNF_FLUSHNOWAIT
        SHChangeNotify(0x1000, 0x2005, folder, 0);
    }
}

// Keep the COM method order from shobjidl_core.h, including the slots we never call.
[ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
internal class FileOperation;

[ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem {

    void BindToHandler(nint context, in Guid handler, in Guid id, out IContextMenu result);
    void GetParent(out IShellItem parent);
    void GetDisplayName(uint format, [MarshalAs(UnmanagedType.LPWStr)] out string name);
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
internal struct InvokeCommandInfo {
    public int Size, Mask;
    public nint Window;
    public string Verb;
    public nint Parameters, Directory;
    public int Show, HotKey;
    public nint Icon;
}

[ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IContextMenu {

    void QueryContextMenu(nint menu, uint index, uint first, uint last, uint flags);
    void InvokeCommand(in InvokeCommandInfo info);
}

[ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[CoClass(typeof(FileOperation))]
internal interface IFileOperation {

    void Advise(IFileOperationProgressSink sink, out uint cookie);
    void Unadvise(uint cookie);
    void SetOperationFlags(uint flags);
    void SetProgressMessage(nint message);
    void SetProgressDialog(nint dialog);
    void SetProperties(nint properties);
    void SetOwnerWindow(nint hwnd);
    void ApplyPropertiesToItem(nint item);
    void ApplyPropertiesToItems(nint items);
    void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IFileOperationProgressSink sink);
    void RenameItems(nint items, nint name);

    void MoveItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string name,
        IFileOperationProgressSink sink);

    void MoveItems(nint items, nint folder);
    void CopyItem(nint item, nint folder, nint name, nint sink);
    void CopyItems(nint items, nint folder);
    void DeleteItem(IShellItem source, IFileOperationProgressSink progress);
    void DeleteItems(nint items);
    void NewItem(nint folder, uint attributes, nint name, nint template, nint sink);
    void PerformOperations();
    void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
}

[ComVisible(true), Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IFileOperationProgressSink {

    void StartOperations();
    void FinishOperations(int result);
    void PreRenameItem(uint flags, nint item, nint name);
    void PostRenameItem(uint flags, nint item, nint name, int result, nint created);
    void PreMoveItem(uint flags, nint item, nint folder, nint name);
    void PostMoveItem(uint flags, nint item, nint folder, nint name, int result, nint created);
    void PreCopyItem(uint flags, nint item, nint folder, nint name);
    void PostCopyItem(uint flags, nint item, nint folder, nint name, int result, nint created);
    void PreDeleteItem(uint flags, nint item);
    void PostDeleteItem(uint flags, nint item, int result, nint created);
    void PreNewItem(uint flags, nint folder, nint name);
    void PostNewItem(uint flags, nint folder, nint name, nint template, uint attributes, int result, nint created);
    void UpdateProgress(uint total, uint completed);
    void ResetTimer();
    void PauseTimer();
    void ResumeTimer();
}
