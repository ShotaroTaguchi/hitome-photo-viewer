using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace Hitome;

/// <summary>写真をゴミ箱に移す。設定で許可した人だけが使える。Hitomeが写真のファイルを動かすのは、ここだけ。</summary>
public partial class MainWindow
{
    /// <summary>ゴミ箱に移した写真と、ゴミ箱の中での場所。</summary>
    sealed record Trashed(Photo Photo, string Bin);

    bool _trashing;
    /// <summary>Ctrl+Zで次に戻す写真の、ゴミ箱の中での場所。</summary>
    internal string? NextRestore => _undo.TryPeek(out var u) ? (u as Trashed)?.Bin : null;

    void TrashOpt_Click(object sender, RoutedEventArgs e)
    {
        if (TrashOpt.IsChecked != true) { _s.AllowTrash = false; _s.Save(); return; }
        TrashOpt.IsChecked = false; // 許可するまでは、オフのまま
        Look.IsOpen = false;
        AskTrash.Visibility = Visibility.Visible;
    }

    void AskTrash_Yes(object? sender, RoutedEventArgs? e) => CloseAsk(true);
    void AskTrash_No(object? sender, RoutedEventArgs? e) => CloseAsk(false);

    void CloseAsk(bool allow)
    {
        if (allow) { _s.AllowTrash = true; _s.Save(); }
        AskTrash.Visibility = Visibility.Collapsed;
        OpenLook((ViewerOpen ? ViewLookBtn : LookBtn).IsVisible ? PlacementMode.Bottom : PlacementMode.Center); // 設定に戻り、切り替わったことを見せる
    }

    /// <summary>Delete。押し続けても1枚だけ。一覧では、青い枠が見えている写真に限る。</summary>
    bool TrashByKey(KeyEventArgs e)
    {
        if (e.Key != Key.Delete || Keyboard.Modifiers != ModifierKeys.None || FolderList.IsKeyboardFocusWithin || !_s.AllowTrash) return false;
        if (!e.IsRepeat && (ViewerOpen || Photos.Ringed >= 0)) _ = MoveToTrash(Target);
        return true;
    }

    internal async Task MoveToTrash(Photo? p)
    {
        if (p == null || _trashing || !_s.AllowTrash) return;
        _trashing = true;
        try
        {
            var (ok, bin) = await RecycleBin.Move(p.Path);
            if (!ok) { Toast((null, "ゴミ箱に移動できませんでした")); return; }
            if (bin != null) _undo.Push(new Trashed(p, bin));
            _lib.Forget(p);
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Normal); // 先に届いていた古い一覧で、写真が戻って見えないように
            int i = Photos.IndexOf(p.Path);
            if (ViewerOpen && _viewPath == p.Path)
            {
                var next = i < 0 ? null : i + 1 < Photos.Items.Count ? Photos.Items[i + 1] : i > 0 ? Photos.Items[i - 1] : null;
                if (next != null) _viewPath = next.Path; else CloseViewer();
            }
            bool chosen = i >= 0 && Photos.Current == i;
            OnLibrary(_all.Where(x => x.Path != p.Path).ToArray());
            if (!ViewerOpen && chosen) Photos.Current = Math.Min(i, Photos.Items.Count - 1);
            if (bin != null) Toast((null, "ゴミ箱に移動しました"), ("Ctrl+Z", "元に戻す")); else Toast((null, "ゴミ箱に移動しました"));
        }
        finally { _trashing = false; }
    }

    async Task Restore(Trashed t)
    {
        _trashing = true;
        try
        {
            var p = t.Photo;
            try { await Task.Run(() => RecycleBin.Restore(t.Bin, p.Path)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast((null, "元に戻せませんでした")); return; }
            _lib.Remember(p);
            OnLibrary(_all.Where(x => x.Path != p.Path).Append(p).ToArray());
            HideToast(null, EventArgs.Empty);
            int i = Photos.IndexOf(p.Path);
            if (i < 0) return; // 別のフォルダを見ているときは、場所を移らない
            if (ViewerOpen) ShowAt(i); else { Photos.Current = i; Photos.EnsureVisible(i, false); }
        }
        finally { _trashing = false; }
    }
}