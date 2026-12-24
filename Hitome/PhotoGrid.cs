using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Hitome;

public sealed record PhotoGroup(string Title, int Start, int Count);

/// <summary>縦横比を保って行を敷き詰める一覧。見えている行だけを描画する。</summary>
sealed class PhotoGrid : FrameworkElement
{
    const double Gap = 4, PadX = 20, PadBottom = 24, HeaderH = 52;

    readonly record struct Row(double Y, double H, int Start, int Count, int Group);

    static readonly Brush Back = Frozen("#141414"), Cell = Frozen("#222222"), Fore = Frozen("#F2F2F2"),
        Sub = Frozen("#9A9A9A"), Shade = Frozen("#B0000000"), Accent = Frozen("#6CB6FF");
    static readonly Typeface Bold = new(new FontFamily("Segoe UI Variable Display, Yu Gothic UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static readonly Typeface Regular = new(new FontFamily("Segoe UI Variable Text, Yu Gothic UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    static readonly Pen SelPen = FrozenPen(Accent, 3);

    static Brush Frozen(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c)!; b.Freeze(); return b; }
    static Pen FrozenPen(Brush b, double w) { var p = new Pen(b, w); p.Freeze(); return p; }

    readonly List<Row> _rows = [];
    double[] _x = [], _w = [];
    IReadOnlyList<PhotoGroup> _groups = [];
    double _offset, _target, _rowHeight = 200;
    bool _animating, _redrawQueued;
    TimeSpan _lastFrame;
    int _hover = -1, _current = -1;

    public ThumbLoader? Loader { get; set; }
    public IReadOnlyList<Photo> Items { get; private set; } = [];
    public double Extent { get; private set; }
    public double Offset => _offset;
    public double MaxOffset => Math.Max(0, Extent - ActualHeight);

    public event Action? Scrolled;
    public event Action<int>? Opened;

    public PhotoGrid()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
    }

    public double RowHeight
    {
        get => _rowHeight;
        set
        {
            value = Math.Clamp(value, 90, 420);
            if (value == _rowHeight) return;
            _rowHeight = value;
            Relayout();
        }
    }

    public int Current
    {
        get => _current;
        set { _current = value; InvalidateVisual(); }
    }

    public void SetItems(IReadOnlyList<Photo> items, IReadOnlyList<PhotoGroup> groups, bool toTop)
    {
        var cur = _current >= 0 && _current < Items.Count ? Items[_current].Path : null;
        var anchor = toTop ? null : Anchor();
        Items = items;
        _groups = groups;
        _hover = -1;
        _current = cur == null ? -1 : IndexOf(cur);
        Layout();
        Restore(anchor);
    }

    public int IndexOf(string path)
    {
        for (int i = 0; i < Items.Count; i++)
            if (string.Equals(Items[i].Path, path, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    // ---- レイアウト ----

    (string Path, double Delta)? Anchor()
    {
        if (_offset < 1 || _rows.Count == 0) return null; // 先頭にいるときは先頭のまま
        var r = _rows[Math.Min(FirstRow(_offset), _rows.Count - 1)];
        return (Items[r.Start].Path, r.Y - _offset);
    }

    void Restore((string Path, double Delta)? a)
    {
        double y = 0;
        if (a is { } v)
        {
            int i = IndexOf(v.Path);
            y = i >= 0 ? _rows[RowOf(i)].Y - v.Delta : _offset;
        }
        _offset = _target = Math.Clamp(y, 0, MaxOffset);
        InvalidateVisual();
        Scrolled?.Invoke();
    }

    void Relayout()
    {
        var a = Anchor();
        Layout();
        Restore(a);
    }

    void Layout()
    {
        _rows.Clear();
        int n = Items.Count;
        if (_x.Length < n) { _x = new double[n]; _w = new double[n]; }
        double width = Math.Max(100, ActualWidth - PadX * 2), y = 8;
        for (int g = 0; g < _groups.Count; g++)
        {
            var grp = _groups[g];
            y += grp.Title.Length > 0 ? HeaderH : 12;
            int i = grp.Start, end = grp.Start + grp.Count;
            while (i < end)
            {
                double sum = 0;
                int j = i;
                bool full = false;
                while (j < end)
                {
                    double a = Math.Clamp(Items[j].Aspect, 0.4, 4);
                    double next = (sum + a) * _rowHeight + Gap * (j - i);
                    if (next >= width)
                    {
                        // 入れる/入れない の、希望の高さに近い方を選ぶ
                        double with = (width - Gap * (j - i)) / (sum + a);
                        double without = j > i ? (width - Gap * (j - i - 1)) / sum : double.MaxValue;
                        if (_rowHeight - with <= without - _rowHeight) { sum += a; j++; }
                        full = true;
                        break;
                    }
                    sum += a; j++;
                }
                double h = full ? (width - Gap * (j - i - 1)) / sum : _rowHeight;
                double x = PadX;
                for (int k = i; k < j; k++)
                {
                    _x[k] = x;
                    _w[k] = Math.Clamp(Items[k].Aspect, 0.4, 4) * h;
                    x += _w[k] + Gap;
                }
                _rows.Add(new(y, h, i, j - i, g));
                y += h + Gap;
                i = j;
            }
        }
        Extent = n == 0 ? 0 : y + PadBottom;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (info.WidthChanged) Relayout();
        else { _offset = _target = Math.Clamp(_offset, 0, MaxOffset); Scrolled?.Invoke(); }
    }

    /// <summary>下端が y より下にある最初の行。</summary>
    int FirstRow(double y)
    {
        int lo = 0, hi = _rows.Count;
        while (lo < hi)
        {
            int m = (lo + hi) / 2;
            if (_rows[m].Y + _rows[m].H <= y) lo = m + 1; else hi = m;
        }
        return lo;
    }

    int RowOf(int item)
    {
        int lo = 0, hi = _rows.Count - 1;
        while (lo < hi)
        {
            int m = (lo + hi + 1) / 2;
            if (_rows[m].Start <= item) lo = m; else hi = m - 1;
        }
        return lo;
    }

    // ---- 描画 ----

    public void QueueRedraw()
    {
        if (_redrawQueued) return;
        _redrawQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () => { _redrawQueued = false; InvalidateVisual(); });
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Back, null, new Rect(RenderSize));
        if (_rows.Count == 0 || Loader == null) return;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double Snap(double v) => Math.Round(v * dpi) / dpi;
        bool small = _rowHeight * dpi <= ThumbLoader.SmallPx;
        double off = Snap(_offset), bottom = off + ActualHeight;

        int first = FirstRow(off), last = first;
        for (; last < _rows.Count && _rows[last].Y - HeaderH < bottom; last++)
        {
            var r = _rows[last];
            if (r.Start == _groups[r.Group].Start && _groups[r.Group].Title.Length > 0)
                DrawHeader(dc, _groups[r.Group], r.Y - off, dpi);
            double top = Snap(r.Y) - off, h = Snap(r.H);
            for (int i = r.Start; i < r.Start + r.Count; i++)
            {
                var p = Items[i];
                double x = Snap(_x[i]);
                var cell = new Rect(x, top, Snap(_x[i] + _w[i]) - x, h);
                if (Loader.Get(p, small) is { } b)
                {
                    double s = Math.Min(cell.Width / b.Width, cell.Height / b.Height);
                    // 端数の差だけなら枠いっぱいに、極端なパノラマは収めて表示
                    if (cell.Width - b.Width * s < 3 && cell.Height - b.Height * s < 3) dc.DrawImage(b, cell);
                    else
                    {
                        dc.DrawRectangle(Cell, null, cell);
                        dc.DrawImage(b, new Rect(cell.X + (cell.Width - b.Width * s) / 2, cell.Y + (cell.Height - b.Height * s) / 2, b.Width * s, b.Height * s));
                    }
                }
                else
                {
                    dc.DrawRectangle(Cell, null, cell);
                    if (p.Cloud || Loader.Failed(p))
                        DrawText(dc, p.Cloud ? "オンラインのみ\n" + p.Name : "表示できません\n" + p.Name, Regular, 12, Sub,
                            new Point(cell.X + 10, cell.Y + 10), cell.Width - 20, dpi);
                }
                if (i == _hover && cell.Height > 60)
                {
                    dc.DrawRectangle(Shade, null, new Rect(cell.X, cell.Bottom - 26, cell.Width, 26));
                    DrawText(dc, p.Name, Regular, 12, Fore, new Point(cell.X + 8, cell.Bottom - 22), cell.Width - 16, dpi);
                }
                if (i == _current) dc.DrawRectangle(null, SelPen, Rect.Inflate(cell, -1.5, -1.5));
            }
        }

        // 見えている範囲 → 1画面下 → 半画面上 の順に読み込む
        IEnumerable<Photo> Rows(int a, int b)
        {
            for (int r = Math.Max(0, a); r < Math.Min(b, _rows.Count); r++)
                for (int i = _rows[r].Start; i < _rows[r].Start + _rows[r].Count; i++) yield return Items[i];
        }
        int page = Math.Max(1, last - first);
        Loader.Want(Rows(first, last).Concat(Rows(last, last + page)).Concat(Rows(first - page / 2, first)), small);
    }

    static void DrawHeader(DrawingContext dc, PhotoGroup g, double y, double dpi)
    {
        var t = DrawText(dc, g.Title, Bold, 17, Fore, new Point(PadX, y - 34), 900, dpi);
        DrawText(dc, $"{g.Count:N0}枚", Regular, 12.5, Sub, new Point(PadX + t.WidthIncludingTrailingWhitespace + 12, y - 29), 200, dpi);
    }

    static FormattedText DrawText(DrawingContext dc, string s, Typeface f, double size, Brush b, Point at, double max, double dpi)
    {
        var t = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, f, size, b, dpi)
        { MaxTextWidth = Math.Max(1, max), MaxLineCount = s.Contains('\n') ? 2 : 1, Trimming = TextTrimming.CharacterEllipsis };
        dc.DrawText(t, at);
        return t;
    }

    // ---- スクロール ----

    public void ScrollTo(double y, bool smooth)
    {
        _target = Math.Clamp(y, 0, MaxOffset);
        if (!smooth)
        {
            _offset = _target;
            InvalidateVisual();
            Scrolled?.Invoke();
        }
        else if (!_animating && _target != _offset)
        {
            _animating = true;
            _lastFrame = TimeSpan.Zero;
            CompositionTarget.Rendering += Animate;
        }
    }

    void Animate(object? s, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return;
        double dt = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.05, (now - _lastFrame).TotalSeconds);
        _lastFrame = now;
        _offset += (_target - _offset) * (1 - Math.Exp(-dt * 16));
        if (Math.Abs(_target - _offset) < 0.4)
        {
            _offset = _target;
            _animating = false;
            CompositionTarget.Rendering -= Animate;
        }
        InvalidateVisual();
        Scrolled?.Invoke();
    }

    public void EnsureVisible(int i, bool smooth = true)
    {
        if (i < 0 || i >= Items.Count) return;
        var r = _rows[RowOf(i)];
        double top = r.Y - (r.Start == _groups[r.Group].Start ? HeaderH : 12);
        if (top < _target) ScrollTo(top, smooth);
        else if (r.Y + r.H + 12 > _target + ActualHeight) ScrollTo(r.Y + r.H + 12 - ActualHeight, smooth);
    }

    /// <summary>スクロールバー操作中に出す現在位置の見出し。</summary>
    public Photo? FirstVisible => _rows.Count == 0 ? null : Items[_rows[Math.Min(FirstRow(_offset + 8), _rows.Count - 1)].Start];

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control) return; // 親がサイズ変更に使う
        ScrollTo(_target - e.Delta * 1.3, true);
        e.Handled = true;
    }

    // ---- マウス・キーボード ----

    public int HitTest(Point p)
    {
        double y = p.Y + _offset;
        int r = FirstRow(y);
        if (r >= _rows.Count || y < _rows[r].Y) return -1;
        for (int i = _rows[r].Start; i < _rows[r].Start + _rows[r].Count; i++)
            if (p.X >= _x[i] && p.X < _x[i] + _w[i]) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = HitTest(e.GetPosition(this));
        if (h != _hover) { _hover = h; Cursor = h >= 0 ? Cursors.Hand : null; InvalidateVisual(); }
    }
    protected override void OnMouseLeave(MouseEventArgs e) { _hover = -1; InvalidateVisual(); }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        int h = HitTest(e.GetPosition(this));
        if (h >= 0 && h == _pressed) { Current = h; Opened?.Invoke(h); }
        _pressed = -1;
    }
    int _pressed = -1;
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); _pressed = HitTest(e.GetPosition(this)); }
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        if (HitTest(e.GetPosition(this)) is >= 0 and var h) Current = h;
    }

    public bool HandleKey(Key k)
    {
        if (Items.Count == 0) return false;
        switch (k)
        {
            case Key.PageDown: ScrollTo(_target + ActualHeight * 0.9, true); return true;
            case Key.PageUp: ScrollTo(_target - ActualHeight * 0.9, true); return true;
            case Key.Home: ScrollTo(0, true); return true;
            case Key.End: ScrollTo(MaxOffset, true); return true;
            case Key.Enter or Key.Space when _current >= 0: Opened?.Invoke(_current); return true;
            case Key.Left or Key.Right or Key.Up or Key.Down: break;
            default: return false;
        }
        int next;
        if (_current < 0) next = FirstVisible is { } f ? IndexOf(f.Path) : 0;
        else if (k == Key.Left) next = Math.Max(0, _current - 1);
        else if (k == Key.Right) next = Math.Min(Items.Count - 1, _current + 1);
        else
        {
            int ri = RowOf(_current) + (k == Key.Up ? -1 : 1);
            if (ri < 0 || ri >= _rows.Count) return true;
            double cx = _x[_current] + _w[_current] / 2;
            next = Enumerable.Range(_rows[ri].Start, _rows[ri].Count).MinBy(i => Math.Abs(_x[i] + _w[i] / 2 - cx));
        }
        Current = next;
        EnsureVisible(next);
        return true;
    }
}
