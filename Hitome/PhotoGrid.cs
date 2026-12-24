using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Hitome;

public sealed record PhotoGroup(string Title, int Start, int Count);

/// <summary>縦横比を保って行を敷き詰める一覧。見えている行だけを描画する。</summary>
sealed class PhotoGrid : FrameworkElement
{
    const double HeaderH = 64;
    public const double MinSize = 90;
    /// <summary>「1行に1枚」を表す大きさ。窓の幅が変わっても1枚のまま保つ。</summary>
    public const double Single = 100000;

    double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;
    /// <summary>線の太さ。画面の画素にそろえ、どの線も同じ太さに見えるようにする。</summary>
    double Gap => Math.Round(_line * Dpi) / Dpi;
    // タイルは写真だけで埋める。線を太くしたときは、額縁のように外側にも同じくらい余白を取る
    double PadX => _tile ? Math.Max(0, Gap - 4) : 24;
    double PadTop => _tile ? Math.Max(0, Gap - 4) : 12;

    readonly record struct Row(double Y, double H, int Start, int Count, int Group);

    // 写真の上に重ねる色は、配色によらず同じにする
    static readonly Brush Shade = Frozen("#B0000000"), Fore = Frozen("#F2F2F2"), Light = Frozen("#1EFFFFFF");
    static readonly Typeface Heading = new("Noto Serif JP, Yu Mincho, Sitka Heading");
    static readonly Typeface Regular = new("Segoe UI Variable Text, Noto Sans JP, Yu Gothic UI");

    static Brush Frozen(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c)!; b.Freeze(); return b; }

    readonly List<Row> _rows = [];
    double[] _x = [], _w = [];
    IReadOnlyList<PhotoGroup> _groups = [];
    double _offset, _target, _rowHeight = 200, _line = 4, _viewH, _drawn = 200, _wheel;
    bool _animating, _redrawQueued, _tile, _fitted, _wall, _byKey;
    Mark? _mark;
    Point _markPoint;
    TimeSpan _lastFrame;
    int _hover = -1, _current = -1;

    public ThumbLoader? Loader { get; set; }
    public ExifCache Exifs { get; } = new();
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
        Exifs.Loaded += () => Dispatcher.BeginInvoke(QueueRedraw);
    }

    double Inner => Math.Max(100, ActualWidth - PadX * 2);
    double SingleAt => Math.Max(160, _tile ? Inner / 1.5 : Math.Min(Inner / 1.5, ActualHeight));
    bool IsSingle => _rowHeight >= SingleAt;
    int Columns => IsSingle ? 1 : Math.Max(1, (int)Math.Round(Inner / _rowHeight));
    /// <summary>大きさの上限。ここまで上げると1行に1枚になる。</summary>
    public double MaxSize => SingleAt * 1.1;

    /// <summary>1行の高さの目安(タイルでは1辺の目安)。</summary>
    public double RowHeight
    {
        get => _rowHeight;
        set
        {
            value = Math.Max(MinSize, value);
            if (ActualWidth > 0 && value >= SingleAt) value = Single;
            if (value == _rowHeight) return;
            _rowHeight = value;
            Relayout();
        }
    }

    public string SizeText => IsSingle ? "1枚ずつ" : _tile ? $"横に{Columns}枚" : $"高さ {_rowHeight:0} px";

    /// <summary>指している写真をその場に保ったまま、1段階大きく(小さく)する。</summary>
    public void StepSize(int dir, Point at)
    {
        if (_mark == null || at != _markPoint) (_mark, _markPoint) = (MarkAt(at), at);
        if (_tile)
        {
            int c = Columns, n = dir > 0 ? Math.Min(c - 1, (int)(c / 1.12)) : Math.Max(c + 1, (int)Math.Ceiling(c * 1.12));
            RowHeight = n <= 1 ? Single : Inner / n;
        }
        else RowHeight = Math.Min(_rowHeight, SingleAt) * (dir > 0 ? 1.15 : 1 / 1.15);
    }

    /// <summary>写真を区切る線の太さ。</summary>
    public double LineWidth
    {
        get => _line;
        set { if (value != _line) { _line = value; Relayout(); } }
    }

    bool _exif;
    /// <summary>それぞれの写真に撮影情報を重ねる。</summary>
    public bool ShowExif
    {
        get => _exif;
        set { if (value != _exif) { _exif = value; InvalidateVisual(); } }
    }

    /// <summary>写真だけを見せる全画面。選択の枠は、キーで選んでいるときだけ出す。</summary>
    public bool Wall
    {
        get => _wall;
        set { _wall = value; _byKey = false; InvalidateVisual(); }
    }

    /// <summary>正方形に切り抜いて敷き詰める。</summary>
    public bool Tile
    {
        get => _tile;
        set { if (value != _tile) { _tile = value; Relayout(); } }
    }

    public int Current
    {
        get => _current;
        set { _current = value; InvalidateVisual(); }
    }

    public void SetItems(IReadOnlyList<Photo> items, IReadOnlyList<PhotoGroup> groups, bool toTop)
    {
        var cur = _current >= 0 && _current < Items.Count ? Items[_current].Path : null;
        var mark = _mark = toTop ? null : _mark ?? Center();
        Items = items;
        _groups = groups;
        _hover = -1;
        _current = cur == null ? -1 : IndexOf(cur);
        Layout();
        Restore(mark);
    }

    public int IndexOf(string path)
    {
        for (int i = 0; i < Items.Count; i++)
            if (string.Equals(Items[i].Path, path, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    // ---- レイアウト ----

    /// <summary>並べ直しても同じ場所を見続けるための目印。写真の中の位置と、画面の中の位置(どちらも0-1)。
    /// スクロールするまで同じ目印を使うので、大きさや全画面を行き来しても元の場所に戻る。</summary>
    readonly record struct Mark(string Path, double In, double At);

    Mark? MarkAt(Point p)
    {
        if (_rows.Count == 0 || _viewH < 1) return null;
        var r = _rows[Math.Min(FirstRow(_offset + p.Y), _rows.Count - 1)];
        int i = Enumerable.Range(r.Start, r.Count).MinBy(k => Math.Abs(_x[k] + _w[k] / 2 - p.X));
        return new(Items[i].Path, (_offset + p.Y - r.Y) / r.H, p.Y / _viewH);
    }

    Mark? Center() => _offset < 1 ? null : MarkAt(new(ActualWidth / 2, _viewH / 2)); // 先頭にいるときは先頭のまま

    void Restore(Mark? m)
    {
        double y = 0;
        if (m is { } v)
        {
            y = _offset;
            if (IndexOf(v.Path) is >= 0 and var i)
            {
                var r = _rows[RowOf(i)];
                y = IsSingle ? RowTop(r) : r.Y + v.In * r.H - v.At * _viewH;
            }
        }
        _offset = _target = Math.Clamp(y, 0, MaxOffset);
        InvalidateVisual();
        Scrolled?.Invoke();
    }

    void Relayout()
    {
        _mark ??= Center();
        _viewH = ActualHeight;
        Layout();
        Restore(_mark);
    }

    void Layout()
    {
        _rows.Clear();
        int n = Items.Count;
        if (_x.Length < n) { _x = new double[n]; _w = new double[n]; }
        double width = Inner, y = 0;
        _fitted = IsSingle;
        if (_tile)
        {
            int cols = Columns;
            double side = (width - Gap * (cols - 1)) / cols;
            // 横1枚の正方形は画面からはみ出すので、画面いっぱいの大きさにする
            double high = cols == 1 && ActualHeight > 100 ? Math.Min(side, ActualHeight - PadTop * 2) : side;
            _drawn = Math.Max(high, side / 1.5);
            y = PadTop;
            for (int i = 0; i < n; i += cols)
            {
                int c = Math.Min(cols, n - i);
                for (int k = 0; k < c; k++) { _x[i + k] = PadX + k * (side + Gap); _w[i + k] = side; }
                _rows.Add(new(y, high, i, c, 0));
                y += high + Gap;
            }
            Extent = n == 0 ? 0 : y - Gap + PadTop;
            return;
        }
        // 大きくしても、1枚の全体が見出しごと画面に収まるようにする
        bool one = _fitted;
        double view = Math.Max(160, ActualHeight - PadTop * 2 - (_groups.Any(g => g.Title.Length > 0) ? HeaderH : 0));
        double want = _drawn = Math.Min(_rowHeight, view);
        y = 8;
        for (int g = 0; g < _groups.Count; g++)
        {
            var grp = _groups[g];
            y += grp.Title.Length > 0 ? HeaderH : PadTop;
            int i = grp.Start, end = grp.Start + grp.Count;
            while (i < end)
            {
                double sum = 0;
                int j = i;
                bool full = false;
                while (j < end)
                {
                    double a = Math.Clamp(Items[j].Aspect, 0.4, 4);
                    if (one && j > i) break;
                    double next = (sum + a) * want + Gap * (j - i);
                    if (next >= width)
                    {
                        // 入れる/入れない の、希望の高さに近い方を選ぶ
                        double with = (width - Gap * (j - i)) / (sum + a);
                        double without = j > i ? (width - Gap * (j - i - 1)) / sum : double.MaxValue;
                        if (want - with <= without - want) { sum += a; j++; }
                        full = true;
                        break;
                    }
                    sum += a; j++;
                }
                double h = full ? (width - Gap * (j - i - 1)) / sum : want, x = PadX;
                if (h > view) { h = view; _fitted = true; }
                if (one || h == view) x += Math.Max(0, width - sum * h - Gap * (j - i - 1)) / 2;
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
        Extent = n == 0 ? 0 : y + 24;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (info.WidthChanged || _fitted || IsSingle) { Relayout(); return; }
        _viewH = ActualHeight;
        _mark = null;
        _offset = _target = Math.Clamp(_offset, 0, MaxOffset);
        Scrolled?.Invoke();
    }
    protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Relayout(); }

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
        dc.DrawRectangle(Theme.Get("Bg"), null, new Rect(RenderSize));
        if (_rows.Count == 0 || Loader == null) return;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double Snap(double v) => Math.Round(v * dpi) / dpi;
        Brush cellBrush = Theme.Get("Cell"), sub = Theme.Get("Sub");
        var ring = new Pen(Theme.Get("Accent"), 3);
        int ringed = _wall && !_byKey ? -1 : _current;
        // タイルは短辺が枠を満たす必要があるので、同じ大きさでも細かい画像が要る
        double need = _drawn * dpi;
        var size = need <= (_tile ? ThumbLoader.SmallPx / 1.5 : ThumbLoader.SmallPx) ? ThumbSize.Small : need <= 470 ? ThumbSize.Normal
            : need <= 960 ? ThumbSize.Large : ThumbSize.Huge;
        double off = Snap(_offset), bottom = off + ActualHeight;

        int first = FirstRow(off), last = first;
        for (; last < _rows.Count && _rows[last].Y - HeaderH < bottom; last++)
        {
            var r = _rows[last];
            if (r.Start == _groups[r.Group].Start && _groups[r.Group].Title.Length > 0)
                DrawHeader(dc, _groups[r.Group], r.Y - off, dpi);
            double top = Snap(r.Y) - off, h = Snap(r.Y + r.H) - Snap(r.Y);
            for (int i = r.Start; i < r.Start + r.Count; i++)
            {
                var p = Items[i];
                double x = Snap(_x[i]);
                var cell = new Rect(x, top, Snap(_x[i] + _w[i]) - x, h);
                if (Loader.Get(p, size) is { } b)
                {
                    if (_tile)
                    {
                        double z = Math.Max(cell.Width / b.Width, cell.Height / b.Height), w = b.Width * z, t = b.Height * z;
                        var clip = new RectangleGeometry(cell);
                        clip.Freeze();
                        dc.PushClip(clip);
                        dc.DrawImage(b, new Rect(cell.X + (cell.Width - w) / 2, cell.Y + (cell.Height - t) / 2, w, t));
                        dc.Pop();
                        if (_exif) DrawExif(dc, p, cell, dpi);
                        if (i == _hover) dc.DrawRectangle(Light, null, cell);
                        if (i == ringed) dc.DrawRectangle(null, ring, Rect.Inflate(cell, -1.5, -1.5));
                        continue;
                    }
                    double s = Math.Min(cell.Width / b.Width, cell.Height / b.Height);
                    // 端数の差だけなら枠いっぱいに、極端なパノラマは収めて表示
                    if (cell.Width - b.Width * s < 3 && cell.Height - b.Height * s < 3) dc.DrawImage(b, cell);
                    else
                    {
                        dc.DrawRectangle(cellBrush, null, cell);
                        dc.DrawImage(b, new Rect(cell.X + (cell.Width - b.Width * s) / 2, cell.Y + (cell.Height - b.Height * s) / 2, b.Width * s, b.Height * s));
                    }
                }
                else
                {
                    dc.DrawRectangle(cellBrush, null, cell);
                    if (p.Cloud || Loader.Failed(p))
                        DrawText(dc, p.Cloud ? "オンラインのみ\n" + p.Name : "表示できません\n" + p.Name, Regular, 12, sub,
                            new Point(cell.X + 10, cell.Y + 10), cell.Width - 20, dpi);
                }
                bool labeled = _exif && DrawExif(dc, p, cell, dpi);
                if (i == _hover && cell.Height > 60)
                {
                    double y = labeled ? cell.Y : cell.Bottom - 26; // Exifが下にあるときは、名前を上に出す
                    dc.DrawRectangle(Shade, null, new Rect(cell.X, y, cell.Width, 26));
                    DrawText(dc, p.Name, Regular, 12, Fore, new Point(cell.X + 8, y + 4), cell.Width - 16, dpi);
                }
                if (i == ringed) dc.DrawRectangle(null, ring, Rect.Inflate(cell, -1.5, -1.5));
            }
        }

        // 見えている範囲 → 1画面下 → 半画面上 の順に読み込む
        IEnumerable<Photo> Rows(int a, int b)
        {
            for (int r = Math.Max(0, a); r < Math.Min(b, _rows.Count); r++)
                for (int i = _rows[r].Start; i < _rows[r].Start + _rows[r].Count; i++) yield return Items[i];
        }
        int page = Math.Max(1, last - first);
        Loader.Want(Rows(first, last).ToArray(), Rows(last, last + page).Concat(Rows(first - page / 2, first)), size);
        if (_exif) Exifs.Want(Rows(first, last + page).Concat(Rows(first - page / 2, first)));
    }

    readonly Dictionary<(string, double, double), (Drawing Image, Size Size)?> _labels = [];
    static readonly Brush Fade = FadeBrush();
    static Brush FadeBrush()
    {
        var b = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
        foreach (var (a, at) in new[] { (0x00, 0.0), (0x1C, 0.3), (0x62, 0.65), (0x98, 1.0) }) b.GradientStops.Add(new(Color.FromArgb((byte)a, 0, 0, 0), at));
        b.Freeze();
        return b;
    }

    /// <summary>枠の下端に撮影情報を重ねる。文字の大きさと情報の量は、枠の大きさに合わせる。</summary>
    bool DrawExif(DrawingContext dc, Photo p, Rect cell, double dpi)
    {
        if (cell.Width < 120 || cell.Height < 90 || Exifs.Get(p) is not { IsEmpty: false } e) return false;
        double size = Math.Clamp(Math.Round(cell.Width * 0.0375), 13, 26), pad = Math.Round(size * 0.9), max = Math.Floor(cell.Width - pad * 2);
        var key = (p.Key, size, max);
        if (!_labels.TryGetValue(key, out var label))
        {
            if (_labels.Count > 600) _labels.Clear();
            _labels[key] = label = ExifText.Render(e, size, max, cell.Width >= 700);
        }
        if (label is not { } l) return false;
        double high = Math.Min(cell.Height, l.Size.Height + pad * 2.6);
        dc.DrawRectangle(Fade, null, new Rect(cell.X, cell.Bottom - high, cell.Width, high));
        var at = new TranslateTransform(Math.Round((cell.X + pad) * dpi) / dpi, Math.Round((cell.Bottom - pad * 0.8 - l.Size.Height) * dpi) / dpi);
        at.Freeze();
        dc.PushTransform(at);
        dc.DrawDrawing(l.Image);
        dc.Pop();
        return true;
    }

    void DrawHeader(DrawingContext dc, PhotoGroup g, double y, double dpi)
    {
        var t = DrawText(dc, g.Title, Heading, 24, Theme.Get("Fg"), new Point(PadX, 0), 900, dpi, y - 18);
        DrawText(dc, $"{g.Count:N0}枚", Regular, 13, Theme.Get("Sub"), new Point(PadX + t.WidthIncludingTrailingWhitespace + 12, 0), 200, dpi, y - 18);
    }

    static FormattedText DrawText(DrawingContext dc, string s, Typeface f, double size, Brush b, Point at, double max, double dpi, double? baseline = null)
    {
        var t = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, f, size, b, dpi)
        { MaxTextWidth = Math.Max(1, max), MaxLineCount = s.Contains('\n') ? 2 : 1, Trimming = TextTrimming.CharacterEllipsis };
        if (baseline is { } y) at.Y = Math.Round((y - t.Baseline) * dpi) / dpi; // 書体が違っても文字の下端をそろえる
        dc.DrawText(t, at);
        return t;
    }

    // ---- スクロール ----

    public void ScrollTo(double y, bool smooth)
    {
        _mark = null;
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
        double top = r.Y - (!_tile && r.Start == _groups[r.Group].Start ? HeaderH : PadTop);
        if (top < _target) ScrollTo(top, smooth);
        else if (r.Y + r.H + PadTop > _target + ActualHeight) ScrollTo(r.Y + r.H + PadTop - ActualHeight, smooth);
    }

    /// <summary>スクロールバー操作中に出す現在位置の見出し。</summary>
    public Photo? FirstVisible => _rows.Count == 0 ? null : Items[_rows[Math.Min(FirstRow(_offset + 8), _rows.Count - 1)].Start];

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control) return; // 親がサイズ変更に使う
        e.Handled = true;
        if (!IsSingle) { ScrollTo(_target - e.Delta * 1.3, true); return; }
        _wheel += e.Delta;
        for (; Math.Abs(_wheel) >= 120; _wheel -= Math.Sign(_wheel) * 120) StepRow(-Math.Sign(_wheel));
    }

    /// <summary>1行1枚のときに止める位置。写真を画面の中央に置く。見出しがある写真は、見出しから見せる。</summary>
    double RowTop(Row r) => Math.Clamp(!_tile && r.Start == _groups[r.Group].Start && _groups[r.Group].Title.Length > 0
        ? r.Y - HeaderH : r.Y - (ActualHeight - r.H) / 2, 0, MaxOffset);

    /// <summary>1行1枚のときは、次の写真が画面の中央に来るように1枚ずつ送る。</summary>
    void StepRow(int dir)
    {
        if (_rows.Count == 0) return;
        int i = Math.Min(FirstRow(_target + ActualHeight / 2), _rows.Count - 1);
        // 途中で止まっているときは、まず進む向きで最初に当たる写真に合わせる
        if (dir > 0) { while (i < _rows.Count - 1 && RowTop(_rows[i]) <= _target + 1) i++; }
        else while (i > 0 && RowTop(_rows[i]) >= _target - 1) i--;
        ScrollTo(RowTop(_rows[i]), true);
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
            case Key.PageDown or Key.PageUp when IsSingle: StepRow(k == Key.PageDown ? 1 : -1); return true;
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
        _byKey = true;
        Current = next;
        EnsureVisible(next);
        return true;
    }
}
