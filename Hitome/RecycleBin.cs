using System.Runtime.InteropServices;

namespace Hitome;

/// <summary>Windowsのゴミ箱。入れられない場所のファイルは、消さずにそのまま残す。</summary>
static class RecycleBin
{
    /// <summary>ファイルをゴミ箱に移す。Bin はゴミ箱の中での場所で、分からなければ null。</summary>
    public static Task<(bool Ok, string? Bin)> Move(string path)
    {
        var done = new TaskCompletionSource<(bool, string?)>();
        // 途中で窓を閉じても、移し終えるまでは続ける
        var t = new Thread(() => { try { done.SetResult(Run(path)); } catch { done.SetResult((false, null)); } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return done.Task;
    }

    static (bool, string?) Run(string path)
    {
        var id = typeof(IShellItem).GUID;
        SHCreateItemFromParsingName(path, 0, ref id, out var item);
        var op = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new("3ad05575-8857-4850-9277-11b85bdb8e09"))!)!;
        try
        {
            // 元に戻せる形だけ・確認と進捗とエラーの窓なし・関連するファイルを巻き込まない
            op.SetOperationFlags(0x40 | 0x10 | 0x4 | 0x400 | 0x2000 | 0x80000 | 0x100000);
            var sink = new Sink();
            op.DeleteItem(item, sink);
            return op.PerformOperations() >= 0 && sink.Moved && !File.Exists(path) ? (true, sink.Bin) : (false, null);
        }
        finally { Marshal.FinalReleaseComObject(op); }
    }

    /// <summary>ゴミ箱から元の場所へ戻す。元の場所に同じ名前のファイルができていたら、上書きせずに失敗する。</summary>
    public static void Restore(string bin, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Move(bin, path, false);
        // 元の場所を書いた控え。残すと、中身のない項目がゴミ箱に見え続ける
        var name = Path.GetFileName(bin);
        if (name.StartsWith("$R", StringComparison.OrdinalIgnoreCase))
            try { File.Delete(Path.Combine(Path.GetDirectoryName(bin)!, "$I" + name[2..])); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    sealed class Sink : IFileOperationProgressSink
    {
        const int Abort = unchecked((int)0x80004004);
        public bool Moved;
        public string? Bin;

        /// <summary>ゴミ箱に入れられないときは、この印(TSF_DELETE_RECYCLE_IF_POSSIBLE)が付かない。そのまま進めると完全に消えるので、ここで止める。</summary>
        public int PreDeleteItem(uint flags, IShellItem item) => (flags & 0x80) != 0 ? 0 : Abort;
        public int PostDeleteItem(uint flags, IShellItem item, int hr, IShellItem? made)
        {
            Moved = hr >= 0;
            if (Moved && made != null && made.GetDisplayName(0x80058000, out var p) >= 0) { Bin = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); }
            return 0;
        }

        public int StartOperations() => 0;
        public int FinishOperations(int hr) => 0;
        public int PreRenameItem(uint f, IShellItem i, string? n) => 0;
        public int PostRenameItem(uint f, IShellItem i, string? n, int hr, IShellItem? made) => 0;
        public int PreMoveItem(uint f, IShellItem i, IShellItem to, string? n) => 0;
        public int PostMoveItem(uint f, IShellItem i, IShellItem to, string? n, int hr, IShellItem? made) => 0;
        public int PreCopyItem(uint f, IShellItem i, IShellItem to, string? n) => 0;
        public int PostCopyItem(uint f, IShellItem i, IShellItem to, string? n, int hr, IShellItem? made) => 0;
        public int PreNewItem(uint f, IShellItem to, string? n) => 0;
        public int PostNewItem(uint f, IShellItem to, string? n, string? from, uint attr, int hr, IShellItem? made) => 0;
        public int UpdateProgress(uint total, uint now) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, nint ctx, ref Guid id, out IShellItem item);

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(nint ctx, ref Guid handler, ref Guid id, out nint result);
        void GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint kind, out nint name);
        void GetAttributes(uint mask, out uint attr);
        void Compare(IShellItem other, uint hint, out int order);
    }

    // 使わないものも、並びの順番で呼ばれるので省けない
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise(IFileOperationProgressSink sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetProgressDialog(nint dialog);
        void SetProperties(nint props);
        void SetOwnerWindow(nint h);
        void ApplyPropertiesToItem(IShellItem item);
        void ApplyPropertiesToItems(nint items);
        void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IFileOperationProgressSink? sink);
        void RenameItems(nint items, [MarshalAs(UnmanagedType.LPWStr)] string name);
        void MoveItem(IShellItem item, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
        void MoveItems(nint items, IShellItem to);
        void CopyItem(IShellItem item, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
        void CopyItems(nint items, IShellItem to);
        void DeleteItem(IShellItem item, IFileOperationProgressSink? sink);
        void DeleteItems(nint items);
        void NewItem(IShellItem to, uint attr, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? from, IFileOperationProgressSink? sink);
        [PreserveSig] int PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int hr);
        [PreserveSig] int PreRenameItem(uint f, IShellItem i, [MarshalAs(UnmanagedType.LPWStr)] string? n);
        [PreserveSig] int PostRenameItem(uint f, IShellItem i, [MarshalAs(UnmanagedType.LPWStr)] string? n, int hr, IShellItem? made);
        [PreserveSig] int PreMoveItem(uint f, IShellItem i, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? n);
        [PreserveSig] int PostMoveItem(uint f, IShellItem i, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? n, int hr, IShellItem? made);
        [PreserveSig] int PreCopyItem(uint f, IShellItem i, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? n);
        [PreserveSig] int PostCopyItem(uint f, IShellItem i, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? n, int hr, IShellItem? made);
        [PreserveSig] int PreDeleteItem(uint f, IShellItem i);
        [PreserveSig] int PostDeleteItem(uint f, IShellItem i, int hr, IShellItem? made);
        [PreserveSig] int PreNewItem(uint f, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? n);
        [PreserveSig] int PostNewItem(uint f, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? n, [MarshalAs(UnmanagedType.LPWStr)] string? from, uint attr, int hr, IShellItem? made);
        [PreserveSig] int UpdateProgress(uint total, uint now);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }
}