using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Hitome;

/// <summary>写真に重ねるExifの文字。1枚表示と一覧で同じ書体と強弱を使う。</summary>
static class ExifText
{
    // 画面用に設計されたセリフ体。大きい文字と小さい文字で、それぞれ専用の字形を使う
    static readonly FontFamily Display = new("Sitka Display, Times New Roman, Yu Mincho"), Small = new("Sitka Text, Times New Roman, Yu Mincho");
    static readonly Brush UnitBrush = White(0xB8), GearBrush = White(0xD0);

    static Brush White(byte a) { var b = new SolidColorBrush(Color.FromArgb(a, 255, 255, 255)); b.Freeze(); return b; }

    static TextBlock Block(double size)
    {
        var t = new TextBlock { FontFamily = size < 20 ? Small : Display, FontSize = size, Foreground = Brushes.White };
        Typography.SetNumeralStyle(t, FontNumeralStyle.Lining); // 数字の高さをそろえる
        return t;
    }

    static void Add(TextBlock t, (string Pre, string Value, string Post) v)
    {
        Run Unit(string s) => new(s) { FontSize = Math.Max(Math.Min(t.FontSize, 11), Math.Round(t.FontSize * 0.7)), Foreground = UnitBrush };
        if (v.Pre.Length > 0) t.Inlines.Add(Unit(v.Pre));
        t.Inlines.Add(new Run(v.Value));
        if (v.Post.Length > 0) t.Inlines.Add(Unit("\u2009" + v.Post));
    }

    /// <summary>数値1つ分。</summary>
    public static TextBlock Value((string, string, string) v, double size) { var t = Block(size); Add(t, v); return t; }

    /// <summary>カメラ名・レンズ名。</summary>
    public static TextBlock Gear(string text, double size) { var t = Block(size); t.Text = text; t.Foreground = GearBrush; return t; }

    /// <summary>一覧用に1行へまとめ、描画結果だけを取り出す。
    /// 幅に入らなければ焦点距離を省き、次に文字を小さくする。それでも3要素がそろわない狭さなら出さない。</summary>
    public static (Drawing Image, Size Size)? Render(Exif e, double size, double max, bool gear)
    {
        var lines = new List<TextBlock>();
        var core = e.Focal == null ? e.Values : e.Values.Skip(1).ToArray();
        foreach (var (v, fs) in new[] { (e.Values, size), (core, size), (core, 11) })
        {
            if (v.Count == 0) continue;
            var t = Block(fs);
            for (int i = 0; i < v.Count; i++)
            {
                if (i > 0) t.Inlines.Add(new Run("\u2003")); // 全角1文字ぶん空ける
                Add(t, v[i]);
            }
            t.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            if (t.DesiredSize.Width > max) continue;
            lines.Add(t);
            break;
        }
        if (gear && string.Join("\u2003", new[] { e.Camera, e.Lens }.OfType<string>()) is { Length: > 0 } s)
        {
            var t = Gear(s, 14);
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.Measure(new(max, double.PositiveInfinity));
            lines.Add(t);
        }
        if (lines.Count == 0) return null;

        var all = new DrawingGroup();
        double y = 0, w = 0;
        foreach (var t in lines)
        {
            t.Arrange(new(new(0, 0), t.DesiredSize));
            all.Children.Add(new DrawingGroup { Children = { VisualTreeHelper.GetDrawing(t) }, Transform = new TranslateTransform(0, y) });
            y += t.DesiredSize.Height;
            w = Math.Max(w, t.DesiredSize.Width);
        }
        all.Freeze();
        return (all, new(w, y));
    }
}

/// <summary>一覧に出すExifを、見えている写真から順に裏で読む。</summary>
sealed class ExifCache
{
    readonly ConcurrentDictionary<string, Exif> _done = new();
    readonly object _lock = new();
    Queue<Photo> _queue = new();
    int _running;

    /// <summary>1枚読めるごとに、裏のスレッドから呼ばれる。</summary>
    public event Action? Loaded;

    readonly HashSet<string> _unread = []; // ドライブが外れているなどで開けなかった。「Exifなし」とは区別する

    /// <summary>開けなかった写真を、もう一度試せるようにする。</summary>
    public void Retry() { lock (_lock) _unread.Clear(); }

    public Exif? Get(Photo p) => _done.GetValueOrDefault(p.Key);

    public void Want(IEnumerable<Photo> photos)
    {
        lock (_lock)
        {
            _queue = new(photos.Where(p => !p.Cloud && !_done.ContainsKey(p.Key) && !_unread.Contains(p.Key)));
            for (; _running < Math.Min(2, _queue.Count); _running++) Task.Run(Work);
        }
    }

    void Work()
    {
        while (true)
        {
            Photo? p;
            lock (_lock) if (!_queue.TryDequeue(out p)) { _running--; return; }
            if (Imaging.TryReadExif(p) is not { } e) lock (_lock) _unread.Add(p.Key);
            else if (_done.TryAdd(p.Key, e)) Loaded?.Invoke();
        }
    }
}
