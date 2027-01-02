using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Hitome;

/// <summary>フォルダ一覧の並び替え。動かせるのは同じ親の中だけ。変えるのはHitomeの中の順番だけで、実際のフォルダには触らない。</summary>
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

    readonly FolderOrders _orders;
    /// <summary>Ctrl+Zで戻せるもの。並び替える前の順番か、ゴミ箱に移した写真。新しいものから戻す。</summary>
    readonly Stack<object> _undo = new();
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

    FolderRow? RowOf(string? path) => FolderList.Items.Cast<FolderRow>().FirstOrDefault(r => r.Path == path);
    /// <summary>同じ親を持つフォルダ。</summary>
    List<FolderRow> Siblings(FolderRow r) => r.Up?.Children ?? _tree;

    /// <summary>フォルダを、同じ階層の上から to 番目(0から)へ移す。</summary>
    internal void MoveFolder(string path, int to)
    {
        if (RowOf(path) is not { } row) return;
        var all = Siblings(row).ToList();
        int from = all.IndexOf(row);
        if (from < 0 || to < 0 || to >= all.Count || to == from) return;
        all.RemoveAt(from);
        all.Insert(to, row);
        var names = all.Select(r => r.OrderName).ToList();
        // 動かした結果が元の順と同じなら、並び替えていないものとして扱う
        var plain = row.IsRoot ? _s.Roots.ToList() : names.Order(Folders.Natural).ToList();
        ChangeOrder(() => _orders.Set(row.Up?.Path, names.SequenceEqual(plain) ? null : names));
    }

    void StepFolder(string path, int by) { if (RowOf(path) is { } r) MoveFolder(path, Siblings(r).IndexOf(r) + by); }

    /// <summary>並び順を変え、Ctrl+Zで戻せるようにする。</summary>
    void ChangeOrder(Action change)
    {
        _undo.Push(_orders.Copy());
        change();
        ShowOrder();
    }

    void ShowOrder()
    {
        _s.Save();
        _tree = Folders.Build(_all, _s.Roots, _rules, _orders);
        BuildFolderList();
        if (_s.Group == GroupMode.Folder && !_s.Tile) Refresh(false);
    }

    bool Undo()
    {
        if (_trashing) return true;
        if (!_undo.TryPop(out var last)) return false;
        if (last is Trashed t) { _ = Restore(t); return true; }
        var before = (Dictionary<string, List<string>>)last;
        bool focused = FolderList.IsKeyboardFocusWithin;
        _orders.Restore(before);
        ShowOrder();
        if (focused) RefocusFolder();
        return true;
    }

    /// <summary>
    /// フォルダの名前が変わった。位置、中の順番、表示・非表示、開閉を引き継ぐ。
    /// 写真の場所もすぐ書き換えるので、調べ直すのを待たずに新しい名前で出る。
    /// </summary>
    void OnRenamed(string from, string to)
    {
        if (!_all.Any(p => Library.IsUnder(p.Path, from))) return; // 写真のないフォルダか、もう引き継いだもの
        string Map(string path) => Library.IsUnder(path, from) ? to + path[from.Length..] : path;
        _rules.Rename(from, to);
        if (_s.RulesBefore != null) new FolderRules(_s.RulesBefore).Rename(from, to);
        _orders.Rename(from, to);
        var undo = _undo.Reverse().Select(u => u is Trashed t ? t with { Photo = t.Photo.Moved(from, to) } : u).ToArray();
        _undo.Clear();
        foreach (var u in undo)
        {
            if (u is Dictionary<string, List<string>> before) FolderOrders.Rename(before, from, to);
            _undo.Push(u);
        }
        var open = _expanded.Select(Map).ToArray();
        _expanded.Clear();
        _expanded.UnionWith(open);
        if (_at != null) _at = Map(_at);
        if (_viewPath != null) _viewPath = Map(_viewPath);
        _s.Save();
        OnLibrary(_all.Select(p => p.Moved(from, to)).ToArray());
    }

    void ResetAllOrders() => ChangeOrder(() => _orders.Restore([]));

    /// <summary>Alt+↑↓ なら、選んでいるフォルダを1つ動かす。</summary>
    bool MoveByKey(FolderRow r, KeyEventArgs e)
    {
        if (e.Key != Key.System || e.SystemKey is not (Key.Up or Key.Down)) return false;
        _altUsed = true;
        if (r.Movable)
        {
            StepFolder(r.Path!, e.SystemKey == Key.Up ? -1 : 1);
            if (FolderList.SelectedItem != null) FolderList.ScrollIntoView(FolderList.SelectedItem);
            RefocusFolder();
        }
        return true;
    }

    void AddMoveItems(ContextMenu m, FolderRow r)
    {
        if (!r.Movable) return;
        var path = r.Path!;
        var all = Siblings(r);
        MenuItem up = Item("上へ移動", () => StepFolder(path, -1), "Alt+↑"), down = Item("下へ移動", () => StepFolder(path, 1), "Alt+↓");
        var reset = Item("この階層の並び順をリセット", () => ChangeOrder(() => _orders.Set(r.Up?.Path, null)));
        up.IsEnabled = all.IndexOf(r) > 0;
        down.IsEnabled = all.IndexOf(r) < all.Count - 1;
        reset.IsEnabled = _orders.Has(r.Up?.Path);
        m.Items.Add(new Separator());
        m.Items.Add(up);
        m.Items.Add(down);
        m.Items.Add(reset);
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
        if (e.ClickCount != 1 || (e.OriginalSource as FrameworkElement)?.DataContext is not FolderRow { Path: not null } r || OnRowButton(e.OriginalSource)) return;
        if (!Mouse.Capture(FolderArea, CaptureMode.SubTree)) return; // マウスを追えないときは、ふつうのクリックに任せる
        // つかんだだけで中のフォルダが開かないよう、離すまで待つ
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
            if (!d.Row.Movable) { EndDrag(); return; }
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
        if (d.Moving) { FolderList.UpdateLayout(); PlaceDrop(); } // つかんでいる間に一覧が変わっていても、見えている線の場所に入れる
        EndDrag();
        if (d.Moving)
        {
            e.Handled = true;
            if (d.To >= 0) MoveFolder(d.Row.Path!, d.To);
            return;
        }
        // 動かさずに離したので、ただのクリックとして、中のフォルダを開く・閉じる
        if (RowOf(d.Row.Path) is not { } row) return;
        FolderList.SelectedItem = row;
        Toggle(row);
        RefocusFolder();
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
        if (inside && RowOf(d.Row.Path) is { } row && RowTops(row) is { } tops
            && (row.IsRoot || (d.At.Y >= tops[0] - slack / 2 && d.At.Y <= tops[^1] + slack / 2))) // 別の親の中へは入れない
        {
            int at = 0;
            while (at < tops.Length - 1 && d.At.Y >= (Math.Clamp(tops[at], 0, h) + Math.Clamp(tops[at + 1], 0, h)) / 2) at++;
            int from = Siblings(row).IndexOf(row);
            d.To = at > from ? at - 1 : at;
            DropLine.Margin = new(12 + row.Depth * 16, Math.Clamp(tops[at] - 1, 0, Math.Max(0, h - 2)), 12, 0);
        }
        DropLine.Visibility = d.To >= 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>同じ階層のフォルダそれぞれの上端と、最後のフォルダの(開いている中身も含めた)下端。画面外の行は作られていないので、行の高さから割り出す。</summary>
    double[]? RowTops(FolderRow row)
    {
        var rows = FolderList.Items.Cast<FolderRow>().ToList();
        int seen = rows.FindIndex(r => FolderList.ItemContainerGenerator.ContainerFromItem(r) is FrameworkElement { IsVisible: true, ActualHeight: > 0 });
        if (seen < 0) return null;
        var c = (FrameworkElement)FolderList.ItemContainerGenerator.ContainerFromIndex(seen);
        double top = c.TranslatePoint(new(), FolderArea).Y;
        var at = Siblings(row).Select(r => rows.IndexOf(r)).ToList();
        if (at.Contains(-1)) return null;
        int end = rows.FindIndex(at[^1] + 1, r => r.Depth <= row.Depth);
        return at.Append(end < 0 ? rows.Count : end).Select(i => top + (i - seen) * c.ActualHeight).ToArray();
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