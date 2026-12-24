using System.Windows.Media.Imaging;

namespace Hitome;

/// <summary>ディスク上のサムネイル。</summary>
sealed class ThumbStore
{
    public const int LongEdge = 640;
    static string Root => Path.Combine(Settings.DataDir, "thumbs");
    static string PathOf(Photo p) => Path.Combine(Root, p.Key[..2], p.Key + ".jpg");

    public bool Exists(Photo p) => File.Exists(PathOf(p));

    public void Ensure(Photo p)
    {
        try { if (!Exists(p)) Create(p); } catch { }
    }

    public BitmapSource Load(Photo p, bool small)
    {
        var path = PathOf(p);
        if (File.Exists(path))
        {
            try { return Imaging.Decode(path, 0, small ? ThumbLoader.SmallPx : 0, BitmapCreateOptions.IgnoreColorProfile); }
            catch { } // 壊れたキャッシュは作り直す
        }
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
            var enc = new JpegBitmapEncoder { QualityLevel = 84 };
            enc.Frames.Add(BitmapFrame.Create(b, null, null, null));
            using (var fs = File.Create(tmp)) enc.Save(fs);
            File.Move(tmp, path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(tmp); } catch { }
        }
        return b;
    }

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
                if (keys.Contains(Path.GetFileNameWithoutExtension(f))) continue;
                if (f.EndsWith(".tmp") && DateTime.UtcNow - File.GetLastWriteTimeUtc(f) < TimeSpan.FromHours(1)) continue;
                try { File.Delete(f); } catch { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>画面に必要なサムネイルを、必要な順に読み込むメモリキャッシュ。</summary>
sealed class ThumbLoader
{
    public const int SmallPx = 220;
    const long MaxBytes = 160L << 20;

    readonly record struct Req(Photo Photo, bool Small)
    {
        public string Key => Small ? Photo.Key + "s" : Photo.Key;
    }
    sealed record Entry(string Key, BitmapSource Bitmap, long Bytes);

    readonly ThumbStore _store;
    readonly object _lock = new();
    readonly Dictionary<string, LinkedListNode<Entry>> _map = [];
    readonly LinkedList<Entry> _lru = new();
    readonly HashSet<string> _busy = [], _failed = [];
    Queue<Req> _queue = new();
    long _bytes;

    /// <summary>読み込み完了(ワーカースレッドから呼ばれる)。</summary>
    public event Action? Loaded;

    public ThumbLoader(ThumbStore store)
    {
        _store = store;
        for (int i = 0; i < Math.Clamp(Environment.ProcessorCount / 2, 2, 6); i++)
            new Thread(Work) { IsBackground = true, Name = "Thumb", Priority = ThreadPriority.BelowNormal }.Start();
    }

    public BitmapSource? Get(Photo p, bool small)
    {
        lock (_lock)
        {
            // 別サイズしか無ければ、とりあえずそれを見せる
            if (!_map.TryGetValue(small ? p.Key + "s" : p.Key, out var n)
                && !_map.TryGetValue(small ? p.Key : p.Key + "s", out n)) return null;
            _lru.Remove(n); _lru.AddFirst(n);
            return n.Value.Bitmap;
        }
    }

    public bool Failed(Photo p) { lock (_lock) return _failed.Contains(p.Key); }

    /// <summary>必要なものを優先順に渡す。前回の待ち行列は捨てる(速いスクロールで無駄に読まない)。</summary>
    public void Want(IEnumerable<Photo> photos, bool small)
    {
        lock (_lock)
        {
            _queue = new(photos.Select(p => new Req(p, small)).Where(r =>
                !r.Photo.Cloud && !_map.ContainsKey(r.Key) && !_busy.Contains(r.Key) && !_failed.Contains(r.Photo.Key)));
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
            try { b = _store.Load(r.Photo, r.Small); }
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
                    while (_bytes > MaxBytes && _lru.Last is { } last)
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
