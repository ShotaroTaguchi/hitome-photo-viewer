using System.Windows.Media.Imaging;

namespace Hitome;

/// <summary>ディスク上のサムネイル。</summary>
sealed partial class ThumbStore
{
    public const int LongEdge = 640;
    static string Root => Path.Combine(Settings.DataDir, "thumbs");
    static string PathOf(Photo p) => Path.Combine(Root, p.Key[..2], p.Key + ".jpg");

    public bool Exists(Photo p) => File.Exists(PathOf(p));

    public void Ensure(Photo p)
    {
        try { if (!Exists(p)) Create(p); } catch { }
    }

    public BitmapSource Load(Photo p, ThumbSize size)
    {
        if (size == ThumbSize.Huge) return Imaging.Load(p, ThumbLoader.HugePx, ThumbLoader.HugePx);
        if (size == ThumbSize.Large) return Imaging.Load(p, ThumbLoader.LargePx, ThumbLoader.LargePx);
        var path = PathOf(p);
        if (File.Exists(path))
        {
            try { return Imaging.Decode(path, 0, size == ThumbSize.Small ? ThumbLoader.SmallPx : 0, BitmapCreateOptions.IgnoreColorProfile); }
            catch { } // 壊れたキャッシュは作り直す
        }
        if (p.Cloud) throw new IOException(); // 作り直すには取り寄せが要る
        return Create(p);
    }

    static BitmapSource Create(Photo p)
    {
        var b = Imaging.Load(p, LongEdge, LongEdge);
        var path = PathOf(p);
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // 透明な部分はJPEGにすると黒くなるので、PNGのまま保存する(読むときは中身で見分けるので、名前は同じでよい)
            BitmapEncoder enc = Imaging.MayBeClear(p.Path) && Imaging.HasClear(b) ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 84 };
            enc.Frames.Add(BitmapFrame.Create(b, null, null, null));
            using (var fs = File.Create(tmp)) enc.Save(fs);
            File.Move(tmp, path, true);
        }
        catch // 空き容量がないなど。写真は読めているので、保存だけを諦める
        {
            try { File.Delete(tmp); } catch { }
        }
        return b;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^[0-9A-F]{40}\.jpg(\.[0-9a-f]{32}\.tmp)?$")]
    private static partial System.Text.RegularExpressions.Regex Ours();

    /// <summary>もう存在しない写真のサムネイルを片付ける。</summary>
    public void Prune(Photo[] live, CancellationToken ct)
    {
        try
        {
            if (!Directory.Exists(Root)) return;
            var keys = live.Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                if (!Ours().IsMatch(Path.GetFileName(f))) continue; // 自分で作ったもの以外は、何があっても消さない
                if (keys.Contains(Path.GetFileNameWithoutExtension(f))) continue;
                if (f.EndsWith(".tmp") && DateTime.UtcNow - File.GetLastWriteTimeUtc(f) < TimeSpan.FromHours(1)) continue;
                try { File.Delete(f); } catch { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Large と Huge はディスクに保存せず、元の写真から直接読む。</summary>
enum ThumbSize { Small, Normal, Large, Huge }

/// <summary>画面に必要なサムネイルを、必要な順に読み込むメモリキャッシュ。</summary>
sealed class ThumbLoader
{
    public const int SmallPx = 220, LargePx = 1400;
    /// <summary>横1枚で並べるときの長辺。画面の大きさに合わせて決める。</summary>
    public static int HugePx { get; set; } = 2400;
    const long BaseBytes = 160L << 20;

    readonly record struct Req(Photo Photo, ThumbSize Size)
    {
        public string Key => KeyOf(Photo, Size);
    }
    static string KeyOf(Photo p, ThumbSize s) => s switch { ThumbSize.Small => p.Key + "s", ThumbSize.Large => p.Key + "L", ThumbSize.Huge => p.Key + "H", _ => p.Key };
    static long Estimate(Photo p, ThumbSize s)
    {
        double a = p.Aspect;
        if (s == ThumbSize.Small) return (long)(SmallPx * SmallPx * a * 4);
        double e = s switch { ThumbSize.Huge => HugePx, ThumbSize.Large => LargePx, _ => ThumbStore.LongEdge };
        return (long)(e * e * Math.Min(a, 1 / a) * 4);
    }
    sealed record Entry(string Key, BitmapSource Bitmap, long Bytes);

    readonly ThumbStore _store;
    readonly object _lock = new();
    readonly Dictionary<string, LinkedListNode<Entry>> _map = [];
    readonly LinkedList<Entry> _lru = new();
    readonly HashSet<string> _busy = [], _failed = [], _absent = []; // _absent: オンラインのみで、保存済みのサムネイルもない
    Queue<Req> _queue = new();
    long _bytes, _max = BaseBytes;

    /// <summary>読み込み完了(ワーカースレッドから呼ばれる)。</summary>
    public event Action? Loaded;

    public ThumbLoader(ThumbStore store)
    {
        _store = store;
        for (int i = 0; i < Math.Clamp(Environment.ProcessorCount / 2, 2, 6); i++)
            new Thread(Work) { IsBackground = true, Name = "Thumb", Priority = ThreadPriority.BelowNormal }.Start();
    }

    public BitmapSource? Get(Photo p, ThumbSize size)
    {
        lock (_lock)
        {
            if (!_map.TryGetValue(KeyOf(p, size), out var n) && (n = Any(p)) == null) return null;
            _lru.Remove(n); _lru.AddFirst(n);
            return n.Value.Bitmap;
        }
    }

    /// <summary>読み込み済みのうち、いちばん細かいもの。目的の大きさが届くまでの代わりに使う。</summary>
    LinkedListNode<Entry>? Any(Photo p)
    {
        for (var s = ThumbSize.Huge; s >= ThumbSize.Small; s--)
            if (_map.TryGetValue(KeyOf(p, s), out var n)) return n;
        return null;
    }

    public bool Failed(Photo p) { lock (_lock) return _failed.Contains(p.Key); }

    /// <summary>読めなかった写真を、もう一度試せるようにする。</summary>
    public void Retry() { lock (_lock) { _failed.Clear(); _absent.Clear(); } }

    /// <summary>必要なものを優先順に渡す。前回の待ち行列は捨てる(速いスクロールで無駄に読まない)。</summary>
    public void Want(IReadOnlyCollection<Photo> visible, IEnumerable<Photo> ahead, ThumbSize size)
    {
        lock (_lock)
        {
            // 見えている分は必ず収まる上限にし、先読みは余りの範囲だけにする
            // (上限を超えて読むと、追い出しと再読み込みを繰り返してしまう)
            long need = visible.Sum(p => Estimate(p, size));
            _max = Math.Max(BaseBytes, need * 5 / 4);
            long room = _max * 9 / 10 - need;
            _queue = new();
            void Add(Photo p, ThumbSize size)
            {
                var r = new Req(p, size);
                if (_map.TryGetValue(r.Key, out var n)) { _lru.Remove(n); _lru.AddFirst(n); }
                else if (p.Cloud && (size >= ThumbSize.Large || _absent.Contains(p.Key))) return; // 中身は取り寄せない
                else if (!_busy.Contains(r.Key) && !_failed.Contains(p.Key)) _queue.Enqueue(r);
            }
            // 大きい画像は読むのに時間がかかるので、何も無い枠には先に保存済みのサムネイルを出す
            if (size >= ThumbSize.Large) foreach (var p in visible) if (Any(p) == null) Add(p, ThumbSize.Normal);
            foreach (var p in visible) Add(p, size);
            foreach (var p in ahead)
            {
                if ((room -= Estimate(p, size)) < 0) break;
                Add(p, size);
            }
            if (_queue.Count > 0) Monitor.PulseAll(_lock);
        }
    }

    void Work()
    {
        while (true)
        {
            Req r;
            lock (_lock)
            {
                while (!_queue.TryDequeue(out r)) Monitor.Wait(_lock);
                if (_map.ContainsKey(r.Key) || !_busy.Add(r.Key)) continue;
            }
            BitmapSource? b = null;
            bool retry = false;
            if (r.Photo.Cloud && !_store.Exists(r.Photo)) { lock (_lock) { _busy.Remove(r.Key); _absent.Add(r.Photo.Key); } continue; }
            try { b = _store.Load(r.Photo, r.Size); }
            catch (IOException) { retry = true; }
            catch { }
            lock (_lock)
            {
                _busy.Remove(r.Key);
                if (b != null)
                {
                    var e = new Entry(r.Key, b, (long)b.PixelWidth * b.PixelHeight * 4);
                    _map[r.Key] = _lru.AddFirst(e);
                    _bytes += e.Bytes;
                    while (_bytes > _max && _lru.Last is { } last)
                    {
                        _lru.RemoveLast(); _map.Remove(last.Value.Key); _bytes -= last.Value.Bytes;
                    }
                }
                else if (!retry) _failed.Add(r.Photo.Key);
            }
            if (b != null || !retry) Loaded?.Invoke();
        }
    }
}
