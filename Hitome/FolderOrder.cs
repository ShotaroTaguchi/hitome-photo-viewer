using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Hitome;

/// <summary>登録したフォルダの並び替え。変えるのはHitomeの中の順番だけで、実際のフォルダには触らない。</summary>
public partial class MainWindow
{
    /// <summary>つかんでいるフォルダ。Moving になるまでは、まだただのクリックかもしれない。</summary>
    sealed class FolderDrag(FolderRow row, Point from)
    {
        public readonly FolderRow Row = row;
        public readonly Point From = from;
        public Point At = from;
        public bool Moving;
        /// <summary>離したときに入る順番。一覧の外にいる間は -1。</summary>
        public int To = -1;
    }

    FolderDrag? _drag;
    bool _altUsed;
    readonly DispatcherTimer _dragScroll = new() { Interval = TimeSpan.FromMilliseconds(15) };
    internal bool FolderMoving => _drag is { Moving: true };

    void InitFolderOrder()
    {
        FolderArea.PreviewMouseLeftButtonDown += FolderArea_Down;
        FolderArea.PreviewMouseMove += FolderArea_Move;
        FolderArea.PreviewMouseLeftButtonUp += FolderArea_Up;
        FolderArea.LostMouseCapture += (_, _) => { if (!FolderArea.IsMouseCaptureWithin) EndDrag(); };
        _dragScroll.Tick += (_, _) => ScrollWhileDragging();
        // Alt+↑↓ のあとにAltを離しただけで、見えないメニューが開いて次のキーが取られるのを防ぐ
        PreviewKeyUp += (_, e) => { if (_altUsed && (e.Key == Key.System ? e.SystemKey : e.Key) is Key.LeftAlt or Key.RightAlt) { _altUsed = false; e.Handled = true; } };
    }

    /// <summary>登録したフォルダを、上から to 番目(0から)へ移す。</summary>
    internal void MoveRoot(string path, int to)
    {
        int from = _s.Roots.IndexOf(path);
        if (from < 0 || to < 0 || to >= _s.Roots.Count || to == from) return;
        _s.Roots.RemoveAt(from);
        _s.Roots.Insert(to, path);
        _s.Save();
        _tree = Folders.Build(_all, _s.Roots, _rules);
        BuildFolderList();
        if (_s.Group == GroupMode.Folder && !_s.Tile) Refresh(false);
    }

    void StepRoot(string path, int by) => MoveRoot(path, _s.Roots.IndexOf(path) + by);

    /// <summary>Alt+↑↓ なら、選んでいるフォルダを1つ動かす。</summary>
    bool MoveByKey(FolderRow r, KeyEventArgs e)
    {
        if (e.Key != Key.System || e.SystemKey is not (Key.Up or Key.Down)) return false;
        _altUsed = true;
        if (r.IsRoot)
        {
            StepRoot(r.Path!, e.SystemKey == Key.Up ? -1 : 1);
            if (FolderList.SelectedItem != null) FolderList.ScrollIntoView(FolderList.SelectedItem);
            RefocusFolder();
        }
        return true;
    }

    internal void AddMoveItems(ContextMenu m, string path)
    {
        if (_s.Roots.Count < 2) return;
        int i = _s.Roots.IndexOf(path);
        MenuItem up = Item("上へ移動", () => StepRoot(path, -1), "Alt+↑"), down = Item("下へ移動", () => StepRoot(path, 1), "Alt+↓");
        up.IsEnabled = i > 0;
        down.IsEnabled = i < _s.Roots.Count - 1;
        m.Items.Add(new Separator());
        m.Items.Add(up);
        m.Items.Add(down);
    }

    // ---- ドラッグ ----

    Point InFolderArea(MouseEventArgs e) => TestPointer is { } t ? TranslatePoint(t, FolderArea) : e.GetPosition(FolderArea);

    /// <summary>開閉の矢印やチェックなど、押すと別のことが起きる場所か。</summary>
    static bool OnRowButton(object source)
    {
        for (var o = source as DependencyObject; o is System.Windows.Media.Visual; o = System.Windows.Media.VisualTreeHelper.GetParent(o))
            if (o is CheckBox or FrameworkElement { Tag: "expander" }) return true;
        return false;
    }

    void FolderArea_Down(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 1 || _s.Roots.Count < 2 || (e.OriginalSource as FrameworkElement)?.DataContext is not FolderRow { IsRoot: true } r || OnRowButton(e.OriginalSource)) return;
        if (!Mouse.Capture(FolderArea, CaptureMode.SubTree)) return; // マウスを追えないときは、ふつうのクリックに任せる
        // ふつうは押した瞬間に選ばれるが、つかんだだけで写真が切り替わらないよう、選ぶのは離すまで待つ
        e.Handled = true;
        _drag = new(r, InFolderArea(e));
    }

    void FolderArea_Move(object sender, MouseEventArgs e)
    {
        if (_drag is not { } d) return;
        if (e.LeftButton != MouseButtonState.Pressed) return; // 離した知らせの直前にも届く。終えるのは、離したときか、捕捉が外れたとき
        d.At = InFolderArea(e);
        if (!d.Moving)
        {
            if (Math.Abs(d.At.X - d.From.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.At.Y - d.From.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            d.Moving = true;
            FolderList.IsHitTestVisible = false; // 動かしている間は、通り過ぎた行を光らせない
            DragName.Text = d.Row.Name;
            FadeMoving();
            _dragScroll.Start();
        }
        PlaceDrop();
        e.Handled = true;
    }

    void FolderArea_Up(object sender, MouseButtonEventArgs e)
    {
        if (_drag is not { } d) return;
        EndDrag();
        if (d.Moving)
        {
            e.Handled = true;
            if (d.To >= 0) MoveRoot(d.Row.Path!, d.To);
            return;
        }
        // 動かさずに離したので、ただのクリックとして選ぶ
        var row = FolderList.Items.Cast<FolderRow>().FirstOrDefault(r => r.Path == d.Row.Path);
        if (row == null) return;
        (FolderList.ItemContainerGenerator.ContainerFromItem(row) as UIElement)?.Focus();
        FolderList.SelectedItem = row;
    }

    /// <summary>ドラッグを終える。順番はまだ変えない。</summary>
    void EndDrag()
    {
        if (_drag is null) return;
        _drag = null;
        _dragScroll.Stop();
        FolderList.IsHitTestVisible = true;
        DropLine.Visibility = DragLabel.Visibility = Visibility.Collapsed;
        FadeMoving();
        if (FolderArea.IsMouseCaptureWithin) Mouse.Capture(null);
    }

    void FadeMoving()
    {
        foreach (FolderRow r in FolderList.Items) r.Moving = FolderMoving && r.Path != null && Library.IsUnder(r.Path, _drag!.Row.Path!);
    }

    /// <summary>入る場所に線を出す。中のフォルダを開いているときは、見えている範囲の半分を境にする。</summary>
    void PlaceDrop()
    {
        if (_drag is not { Moving: true } d) return;
        double h = FolderArea.ActualHeight;
        DragLabel.Visibility = Visibility.Visible;
        DragLabel.Margin = new(Math.Clamp(d.At.X + 14, 0, Math.Max(0, FolderArea.ActualWidth - 60)), Math.Clamp(d.At.Y + 10, 0, Math.Max(0, h - 30)), 0, 0);

        d.To = -1;
        const double slack = 24;
        bool inside = d.At.X >= -slack && d.At.X <= FolderArea.ActualWidth + slack && d.At.Y >= -slack && d.At.Y <= h + slack;
        if (inside && RowTops() is { } tops)
        {
            int at = 0;
            while (at < tops.Length - 1 && d.At.Y >= (Math.Clamp(tops[at], 0, h) + Math.Clamp(tops[at + 1], 0, h)) / 2) at++;
            int from = _s.Roots.IndexOf(d.Row.Path!);
            d.To = at > from ? at - 1 : at;
            DropLine.Margin = new(12, Math.Clamp(tops[at] - 1, 0, Math.Max(0, h - 2)), 12, 0);
        }
        DropLine.Visibility = d.To >= 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>登録フォルダそれぞれの上端と、最後のフォルダの下端。画面外の行は作られていないので、行の高さから割り出す。</summary>
    double[]? RowTops()
    {
        var rows = FolderList.Items.Cast<FolderRow>().ToList();
        int seen = rows.FindIndex(r => FolderList.ItemContainerGenerator.ContainerFromItem(r) is FrameworkElement { IsVisible: true, ActualHeight: > 0 });
        if (seen < 0) return null;
        var c = (FrameworkElement)FolderList.ItemContainerGenerator.ContainerFromIndex(seen);
        double top = c.TranslatePoint(new(), FolderArea).Y;
        return rows.Select((r, i) => (r.IsRoot, i)).Where(x => x.IsRoot).Select(x => x.i).Append(rows.Count).Select(i => top + (i - seen) * c.ActualHeight).ToArray();
    }

    /// <summary>上下の端に寄せている間は、一覧を送る。</summary>
    void ScrollWhileDragging()
    {
        const double edge = 28;
        if (_drag is not { Moving: true, To: >= 0 } d || Find<ScrollViewer>(FolderList) is not { ScrollableHeight: > 0 } sv) return;
        double by = d.At.Y < edge ? -6 : d.At.Y > FolderArea.ActualHeight - edge ? 6 : 0;
        if (by == 0) return;
        sv.ScrollToVerticalOffset(sv.VerticalOffset + by);
        FolderList.UpdateLayout();
        PlaceDrop();
    }
}