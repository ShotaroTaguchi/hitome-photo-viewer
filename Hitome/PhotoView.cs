using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Hitome;

/// <summary>1枚表示。画面サイズ版を先に出し、拡大したときだけ原寸を読む。前後の写真は先読みする。</summary>
sealed class PhotoView : FrameworkElement
{
    const int MaxLoads = 3;
    readonly Dictionary<string, Task<(BitmapSource? Image, string? Error, bool Away)>> _cache = [];
    int _loading;
    string? _loaded; // 読み終えて、画面に反映したもの
    volatile bool _thumbQueued;
    Photo? _photo;
    Photo? _next, _prev;
    BitmapSource? _screen, _full, _pendingFull, _thumb;
    bool _fit = true, _animating;
    // 拡大中に写真を切り替えても引き継ぐ、倍率と中心。全体表示に戻すと忘れる
    (double Scale, Point Center)? _keep;
    // 原寸は拡大中だけ持つ。1枚が大きいので、読み込みは同時に1つ
    readonly Dictionary<string, Task<BitmapSource?>> _fulls = [];
    readonly SemaphoreSlim _decoding = new(1);
    // 倍率は「画像1px あたりの画面px」。中心は画像の相対座標
    double _scale = 1, _toScale = 1;
    Point _center = new(.5, .5), _toCenter = new(.5, .5);
    double _velocity;
    TimeSpan _lastFrame;
    Point? _drag;
    readonly System.Windows.Threading.DispatcherTimer _resized = new() { Interval = TimeSpan.FromMilliseconds(140) };

    public ThumbLoader? Loader { get; set; }
    public string? Error { get; private set; }
    /// <summary>壊れているのではなく、ドライブが外れているなどで開けなかった。</summary>
    internal bool Unreachable { get; private set; }
    /// <summary>オンラインのみの写真を取り寄せていて、まだ何も見せられない。</summary>
    public bool Fetching => _photo is { Cloud: true } && Shown == null && Error == null;
    public event Action? Changed;
    /// <summary>写真の位置が動いた(拡大・移動の1コマごと)。</summary>
    public event Action? Moved;
    public double ZoomPercent => _toScale * 100;
    public bool IsFit => _fit;
    /// <summary>倍率のつまみ用。どちらも対数で、感じる大きさに合わせる。</summary>
    internal (double Min, double Max, double Now) ZoomRange
    {
        get { double fit = FitScale; return (Math.Log(fit), Math.Log(Math.Max(8, fit)), Math.Log(_fit ? fit : _toScale)); }
    }
    /// <summary>画面に見えている写真の範囲。</summary>
    public Rect VisibleRect
    {
        get
        {
            if (_photo == null || Shown == null) return Rect.Empty;
            var s = ImageSize;
            double k = _scale / Dpi, w = s.Width * k, h = s.Height * k;
            var r = new Rect(ActualWidth / 2 - _center.X * w, ActualHeight / 2 - _center.Y * h, w, h);
            r.Intersect(new Rect(RenderSize));
            return r;
        }
    }
    internal BitmapSource? Shown => _full ?? _screen ?? _thumb;
    internal double ImageWidth => ImageSize.Width * _scale;
    internal bool ScreenReady => _screen != null;
    internal bool FullReady => _full != null;
    internal Point Center => _toCenter;

    public PhotoView()
    {
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null;
        // 窓の大きさを変えている最中は読み直さず、落ち着いてから1回だけ読む
        _resized.Tick += (_, _) => { _resized.Stop(); LoadAll(); };
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
    }

    double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;
    (int W, int H) Box => ((int)Math.Round(ActualWidth * Dpi), (int)Math.Round(ActualHeight * Dpi));
    Size ImageSize => _photo is { W: > 0, H: > 0 } p ? new(p.W, p.H)
        : Shown is { } b ? new(b.PixelWidth, b.PixelHeight) : new(3, 2);
    double FitScale
    {
        get
        {
            var (w, h) = Box; var s = ImageSize;
            return Math.Max(1e-4, Math.Min(1, Math.Min(w / s.Width, h / s.Height)));
        }
    }

    public void Show(Photo p, Photo? next, Photo? prev)
    {
        (_photo, _next, _prev) = (p, next, prev);
        _full = _pendingFull = _screen = null;
        _loaded = null;
        foreach (var (k, t) in _cache.ToArray()) if (t is { IsCompleted: true, Result.Image: null }) _cache.Remove(k); // 読めなかったものは、開くたびに試し直す
        Error = null;
        Unreachable = false;
        _thumb = Loader?.Get(p, ThumbSize.Normal);
        var keys = new[] { p, next, prev }.Where(x => x != null).Select(x => x!.Key).ToHashSet();
        foreach (var k in _fulls.Keys.Where(k => !keys.Contains(k)).ToArray()) _fulls.Remove(k);
        ResetFit();
        if (Box.W < 8) return;
        Restore();
        LoadAll();
        InvalidateVisual();
        Changed?.Invoke();
    }

    void LoadAll()
    {
        if (_photo is not { } p || Box.W < 8) return;
        Trim(p, _next, _prev);
        Load(p, MaxLoads);
        // 先読みで、見ている写真の分までふさがない。勝手にダウンロードもしない
        if (_next is { Cloud: false }) Load(_next, MaxLoads - 1);
        if (_prev is { Cloud: false }) Load(_prev, MaxLoads - 1);
    }

    public void Clear()
    {
        _resized.Stop();
        _photo = _next = _prev = null;
        _full = _pendingFull = _screen = _thumb = null;
        _keep = null;
        _armed = false;
        _fulls.Clear();
        _cache.Clear();
        _loaded = null;
        InvalidateVisual();
    }

    string CacheKey(Photo p) => $"{p.Key}|{Box}";

    void Trim(params Photo?[] keep)
    {
        var keys = keep.Where(p => p != null).Select(p => CacheKey(p!)).ToHashSet();
        foreach (var k in _cache.Keys.Where(k => !keys.Contains(k)).ToArray()) _cache.Remove(k);
    }

    /// <summary>
    /// 見ている写真、次、前の順に読む。素早く送ると読み終わる前に通り過ぎるので、同時に読む数を限り、空いたらその時点で要るものから読む。
    /// </summary>
    async void Load(Photo p, int limit)
    {
        var key = CacheKey(p);
        if (!_cache.TryGetValue(key, out var task))
        {
            if (p.Cloud) task = Fetch(p); // 取り寄せは時間がかかるので、ほかの写真を待たせない
            else if (_loading >= limit) return; // どれかを読み終えると、もう一度ここへ来る
            else { _loading++; task = Read(p); }
            _cache[key] = task;
            await task;
            if (!p.Cloud) _loading--;
            LoadAll();
            return;
        }
        if (_photo?.Key != p.Key || !task.IsCompleted || _loaded == key) return;
        _loaded = key;
        var (b, error, away) = task.Result;
        Swap(() => _screen = b);
        Unreachable = b == null && away;
        Error = b != null ? null : "この写真は表示できません" + (error == null ? "" : "\n" + error);
        if (_fit && !_animating) ResetFit();
        else if (!_fit) LoadFull();
        InvalidateVisual();
        Changed?.Invoke();
    }

    /// <summary>ほかの処理の順番待ちに巻き込まれないよう、専用のスレッドで読む。</summary>
    Task<(BitmapSource?, string?, bool)> Read(Photo p)
    {
        var (w, h) = Box;
        return Task.Factory.StartNew<(BitmapSource?, string?, bool)>(() =>
        {
            try { return (Imaging.Load(p, w, h), null, false); }
            catch (Exception e) { return (null, e.Message, e is IOException or UnauthorizedAccessException); }
        }, default, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>オンラインのみの写真は、通り過ぎただけでダウンロードしないよう、少し止まってから取り寄せる。</summary>
    async Task<(BitmapSource?, string?, bool)> Fetch(Photo p)
    {
        await Task.Delay(250);
        return _photo?.Key == p.Key ? await Read(p) : default;
    }

    /// <summary>小さな画像が届いた。大きい方が届くまでの間、代わりに見せる。</summary>
    public void QueueThumb()
    {
        if (_thumbQueued) return;
        _thumbQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () =>
        {
            _thumbQueued = false;
            if (_photo is not { } p || Shown is { } s && s != _thumb || Loader?.Get(p, ThumbSize.Normal) is not { } b || b == _thumb) return;
            Swap(() => _thumb = b);
            if (_fit && !_animating) ResetFit();
            InvalidateVisual();
            Changed?.Invoke();
        });
    }

    async void LoadFull()
    {
        if (_fit || _full != null || _pendingFull != null || _photo is not { } p || _screen == null) return;
        if (p.W <= 0 || _screen.PixelWidth < p.W) // 画面サイズ版がすでに原寸なら要らない
        {
            var b = await FullOf(p);
            if (b == null) { _fulls.Remove(p.Key); return; }
            if (_photo?.Key != p.Key || _fit) return;
            // 動いている最中に大きな画像へ差し替えると引っかかるので、止まってから替える
            if (_animating) _pendingFull = b;
            else { Swap(() => _full = b); InvalidateVisual(); }
        }
        // 次の写真も原寸で用意して、切り替えた瞬間からくっきり見えるようにする
        if (_next is { Cloud: false } n && !_fit) _ = FullOf(n);
    }

    /// <summary>寸法がまだ分からない写真は、表示中の画像を基準にしている。差し替えても見た目の大きさが跳ばないようにする。</summary>
    void Swap(Action set)
    {
        double was = ImageSize.Width;
        bool had = Shown != null;
        set();
        double r = was / ImageSize.Width;
        if (_fit || !had || Shown == null || Math.Abs(r - 1) < 1e-9) return;
        _scale *= r; _toScale *= r;
        if (_keep is { } k) _keep = (k.Scale * r, k.Center);
    }

    Task<BitmapSource?> FullOf(Photo p) => _fulls.TryGetValue(p.Key, out var t) ? t : _fulls[p.Key] = DecodeFull(p);

    async Task<BitmapSource?> DecodeFull(Photo p)
    {
        await _decoding.WaitAsync();
        try
        {
            if (p.Path != _photo?.Path && p.Path != _next?.Path) { _fulls.Remove(p.Key); return null; } // 通り過ぎた写真は読まない。戻ってきたら読み直す
            return await Task.Run(() => { try { return (BitmapSource?)Imaging.Load(p, 0, 0); } catch { return null; } });
        }
        finally { _decoding.Release(); }
    }

    /// <summary>前の写真で拡大していたら、同じ倍率・同じ位置で表示する。</summary>
    void Restore()
    {
        if (_keep is not { } keep) return;
        if (_photo != null && _fulls.TryGetValue(_photo.Key, out var t) && t.IsCompletedSuccessfully) _full = t.Result;
        double fit = FitScale;
        _scale = _toScale = Math.Clamp(keep.Scale, fit, Math.Max(8, fit));
        _toCenter = keep.Center;
        Clamp(); // この写真に収まらない分だけ寄せる。覚えている値は変えないので、次の写真では元の位置に戻る
        _center = _toCenter;
        _fit = _scale <= fit * 1.001;
        if (_fit) _full = null;
    }

    void ResetFit()
    {
        _fit = true;
        _velocity = 0;
        _scale = _toScale = FitScale;
        _center = _toCenter = new(.5, .5);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (_photo == null || Box.W < 8) return;
        if (_fit) ResetFit();
        else { Clamp(); if (!_animating) _center = _toCenter; }
        if (_screen == null) LoadAll();
        else { _resized.Stop(); _resized.Start(); }
        InvalidateVisual(); // この知らせは描いた後に届く。描き直さないと、読み直すまで前の倍率のまま残る
        Changed?.Invoke();
        Moved?.Invoke();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_photo == null || Shown is not { } b) return;
        double d = Dpi, s = _scale / d;
        var size = ImageSize;
        double w = size.Width * s, h = size.Height * s;
        double x = ActualWidth / 2 - _center.X * w, y = ActualHeight / 2 - _center.Y * h;
        if (!_animating) { x = Math.Round(x * d) / d; y = Math.Round(y * d) / d; w = Math.Round(w * d) / d; h = Math.Round(h * d) / d; }
        // 全体表示のときは、画面サイズぴったりに読んだ方を使うと最もくっきりする
        if (_screen != null && _scale <= FitScale * 1.001) b = _screen;
        dc.DrawImage(b, new Rect(x, y, w, h));
    }

    // ---- 拡大・移動 ----

    void Clamp()
    {
        var (bw, bh) = Box; var s = ImageSize;
        double Axis(double c, double img, double box)
        {
            double half = box / (img * _toScale) / 2;
            return half >= .5 ? .5 : Math.Clamp(c, half, 1 - half);
        }
        _toCenter = new(Axis(_toCenter.X, s.Width, bw), Axis(_toCenter.Y, s.Height, bh));
    }

    public void ZoomTo(double scale, Point? at = null)
    {
        if (_photo == null || ActualWidth < 8) return;
        double fit = FitScale;
        scale = Math.Clamp(scale, fit, Math.Max(8, fit));
        var a = at ?? new Point(ActualWidth / 2, ActualHeight / 2);
        var s = ImageSize;
        double d = Dpi, dx = (a.X - ActualWidth / 2) * d, dy = (a.Y - ActualHeight / 2) * d;
        // カーソルの下の点を動かさない
        double px = _toCenter.X + dx / (s.Width * _toScale), py = _toCenter.Y + dy / (s.Height * _toScale);
        _toScale = scale;
        _toCenter = new(px - dx / (s.Width * scale), py - dy / (s.Height * scale));
        Clamp();
        _fit = scale <= fit * 1.001;
        _keep = _fit ? null : (_toScale, _toCenter);
        if (!_fit) LoadFull(); else
        {
            _full = _pendingFull = null;
            _fulls.Clear();
            // 寸法の分からない写真では、原寸を手放すと基準の大きさが変わる
            fit = FitScale;
            _scale *= fit / _toScale;
            _toScale = fit;
        }
        if (!_animating) { _animating = true; _lastFrame = TimeSpan.Zero; CompositionTarget.Rendering += Animate; }
        Changed?.Invoke();
    }

    public void ZoomBy(double f, Point? at = null) => ZoomTo(_toScale * f, at);
    public void Fit() => ZoomTo(FitScale);
    public void ToggleActual(Point? at = null) { if (_fit) ZoomTo(FitScale >= 1 ? 2 : 1, at); else Fit(); }

    /// <summary>
    /// ばねの動き(行き過ぎない強さ)で目標へ寄せる。経過時間で進めるので、画面の更新回数やコマ落ちに左右されない。
    /// </summary>
    void Animate(object? s, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return;
        double dt = _lastFrame == TimeSpan.Zero ? 1 / 120.0 : Math.Min((now - _lastFrame).TotalSeconds, 1 / 30.0);
        _lastFrame = now;

        const double stiff = 24;
        double from = _scale, decay = Math.Exp(-stiff * dt);
        double d = Math.Log(_scale / _toScale), step = (_velocity + stiff * d) * dt;
        _velocity = (_velocity - stiff * step) * decay;
        _scale = _toScale * Math.Exp((d + step) * decay);

        // 中心は倍率の逆数に沿って動かす。こうするとカーソルの下の点が途中でもずれない
        double left = 1 / from - 1 / _toScale;
        double keep = Math.Abs(from / _toScale - 1) > 0.002 ? Math.Clamp((1 / _scale - 1 / _toScale) / left, -1, 1) : decay;
        _center = _toCenter + (_center - _toCenter) * keep;

        if (Math.Abs(_scale / _toScale - 1) < 0.001 && (_toCenter - _center).Length < 0.0004)
        {
            (_scale, _center, _velocity) = (_toScale, _toCenter, 0);
            _animating = false;
            CompositionTarget.Rendering -= Animate;
            if (_pendingFull != null) Swap(() => (_full, _pendingFull) = (_pendingFull, null));
        }
        InvalidateVisual();
        Moved?.Invoke();
    }

    bool _armed;
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        var p = e.GetPosition(this);
        // 一覧でのダブルクリックは、1回目で開いて2回目がここに届く。拡大するのは、両方ともここで押されたときだけ
        if (e.ClickCount == 1) _armed = true;
        else if (e.ClickCount == 2 && _armed) { _armed = false; ToggleActual(p); return; }
        if (!_fit) { _drag = p; CaptureMouse(); Cursor = Cursors.SizeAll; }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_drag is not { } from) return;
        var p = e.GetPosition(this);
        var s = ImageSize;
        double d = Dpi;
        _toCenter -= new Vector((p.X - from.X) * d / (s.Width * _toScale), (p.Y - from.Y) * d / (s.Height * _toScale));
        Clamp();
        if (!_animating) _center = _toCenter;
        // 画面より小さい向きは動かせないので、覚えている位置はそのままにする
        if (_keep is { } k)
        {
            var (bw, bh) = Box;
            _keep = (_toScale, new(s.Width * _toScale > bw ? _toCenter.X : k.Center.X, s.Height * _toScale > bh ? _toCenter.Y : k.Center.Y));
        }
        _drag = p;
        InvalidateVisual();
        Moved?.Invoke();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnLostMouseCapture(MouseEventArgs e) { _drag = null; Cursor = null; }
}
