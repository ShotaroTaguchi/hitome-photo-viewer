using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Hitome;

/// <summary>1枚表示。画面サイズ版を先に出し、拡大したときだけ原寸を読む。前後の写真は先読みする。</summary>
sealed class PhotoView : FrameworkElement
{
    readonly Dictionary<string, Task<BitmapSource?>> _cache = [];
    Photo? _photo;
    BitmapSource? _screen, _full, _thumb;
    bool _fullLoading, _fit = true, _animating;
    // 倍率は「画像1px あたりの画面px」。中心は画像の相対座標
    double _scale = 1, _toScale = 1;
    Point _center = new(.5, .5), _toCenter = new(.5, .5);
    Point? _drag;

    public ThumbLoader? Loader { get; set; }
    public string? Error { get; private set; }
    public event Action? Changed;
    public double ZoomPercent => _toScale * 100;
    public bool IsFit => _fit;
    internal BitmapSource? Shown => _full ?? _screen ?? _thumb;
    internal bool ScreenReady => _screen != null;
    internal bool FullReady => _full != null;

    public PhotoView()
    {
        ClipToBounds = true;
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
        _photo = p;
        _full = _screen = null;
        Error = null;
        _thumb = Loader?.Get(p, false);
        ResetFit();
        if (Box.W < 8) return;
        Trim(p, next, prev);
        Load(p, true);
        if (next != null) Load(next, false);
        if (prev != null) Load(prev, false);
        InvalidateVisual();
        Changed?.Invoke();
    }

    public void Clear()
    {
        _photo = null;
        _full = _screen = _thumb = null;
        _cache.Clear();
        InvalidateVisual();
    }

    string CacheKey(Photo p) => $"{p.Key}|{Box}";

    void Trim(params Photo?[] keep)
    {
        var keys = keep.Where(p => p != null).Select(p => CacheKey(p!)).ToHashSet();
        foreach (var k in _cache.Keys.Where(k => !keys.Contains(k)).ToArray()) _cache.Remove(k);
    }

    async void Load(Photo p, bool show)
    {
        if (!show && p.Cloud) return; // 先読みで勝手にダウンロードしない
        var (w, h) = Box;
        var key = CacheKey(p);
        string? error = null;
        if (!_cache.TryGetValue(key, out var task))
            _cache[key] = task = Task.Run(() =>
            {
                try { return (BitmapSource?)Imaging.Load(p, w, h); }
                catch (Exception e) { error = e.Message; return null; }
            });
        var b = await task;
        if (b == null) _cache.Remove(key); // 次に開いたとき再試行
        if (!show || _photo?.Path != p.Path) return;
        _screen = b;
        if (b == null) Error = "この写真は表示できません" + (error == null ? "" : "\n" + error);
        if (_fit) ResetFit();
        InvalidateVisual();
        Changed?.Invoke();
    }

    async void LoadFull()
    {
        if (_fullLoading || _full != null || _photo is not { } p || _screen == null) return;
        if (p.W > 0 && _screen.PixelWidth >= p.W) return; // すでに原寸
        _fullLoading = true;
        BitmapSource? b = null;
        try { b = await Task.Run(() => Imaging.Load(p, 0, 0)); } catch { }
        _fullLoading = false;
        if (_photo?.Path == p.Path && !_fit) { _full = b; InvalidateVisual(); }
        else if (!_fit && _photo != null) LoadFull();
    }

    void ResetFit()
    {
        _fit = true;
        _scale = _toScale = FitScale;
        _center = _toCenter = new(.5, .5);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (_photo is not { } p || Box.W < 8) return;
        if (_fit) ResetFit();
        Load(p, true);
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
        if (!_fit) LoadFull(); else _full = null;
        if (!_animating) { _animating = true; CompositionTarget.Rendering += Animate; }
        Changed?.Invoke();
    }

    public void ZoomBy(double f, Point? at = null) => ZoomTo(_toScale * f, at);
    public void Fit() => ZoomTo(FitScale);
    public void ToggleActual(Point? at = null) { if (_fit) ZoomTo(FitScale >= 1 ? 2 : 1, at); else Fit(); }

    void Animate(object? s, EventArgs e)
    {
        const double k = 0.3;
        _scale *= Math.Pow(_toScale / _scale, k);
        _center += (_toCenter - _center) * k;
        if (Math.Abs(_scale / _toScale - 1) < 0.002 && (_toCenter - _center).Length < 0.0005)
        {
            _scale = _toScale; _center = _toCenter;
            _animating = false;
            CompositionTarget.Rendering -= Animate;
        }
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ZoomBy(Math.Pow(1.0018, e.Delta), e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        if (e.ClickCount == 2) { ToggleActual(p); return; }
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
        _drag = p;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnLostMouseCapture(MouseEventArgs e) { _drag = null; Cursor = null; }
}
