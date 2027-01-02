using System.Collections.Concurrent;
using System.IO.Enumeration;

namespace Hitome;

/// <summary>登録フォルダを再帰的に走査し、索引を保持する。写真ファイルには一切書き込まない。</summary>
sealed class Library : IDisposable
{
    const int Magic = 0x48544D31;
    static string IndexPath => Path.Combine(Settings.DataDir, "index.bin");

    readonly ThumbStore _store;
    readonly ConcurrentDictionary<string, Photo> _known = new(StringComparer.OrdinalIgnoreCase);
    readonly AutoResetEvent _wake = new(false);
    readonly object _lock = new();
    readonly List<FileSystemWatcher> _watchers = [];
    readonly Timer _debounce;
    /// <summary>変更の通知に対応していないフォルダ(一部のNASなど)。見張り直しても失敗を繰り返すだけなので、覚えておく。</summary>
    readonly ConcurrentDictionary<string, bool> _unwatchable = new(StringComparer.OrdinalIgnoreCase);
    string[] _roots = [];
    CancellationTokenSource? _cts;
    volatile bool _disposed, _retry;

    /// <summary>直前の走査が失敗で終わった。</summary>
    public volatile bool Failed;

    /// <summary>写真一覧が変わった(バックグラウンドスレッドから呼ばれる)。</summary>
    public event Action<Photo[]>? Changed;
    /// <summary>フォルダの名前が変わった(元のパス、新しいパス)。同じ親の中での変更だけで、写真一覧より先に届く。</summary>
    public event Action<string, string>? Renamed;
    readonly object _publish = new();
    int _renames;
    /// <summary>進捗表示。null で完了。</summary>
    public event Action<string?>? Status;
    /// <summary>登録フォルダを変えた回数。変える前の「完了」が遅れて届いても、見分けられるように。</summary>
    public volatile int Round;

    public Library(ThumbStore store)
    {
        _store = store;
        _debounce = new Timer(_ => Settle());
    }

    public void Start(IEnumerable<string> roots)
    {
        LoadIndex();
        new Thread(Loop) { IsBackground = true, Name = "Library", Priority = ThreadPriority.BelowNormal }.Start();
        SetRoots(roots, publishKnown: true);
    }

    public void SetRoots(IEnumerable<string> roots, bool publishKnown = false)
    {
        lock (_lock) { _roots = roots.ToArray(); Round++; }
        _unwatchable.Clear();
        if (publishKnown && !_known.IsEmpty)
            Changed?.Invoke(_known.Values.Where(p => _roots.Any(r => IsUnder(p.Path, r))).ToArray());
        Rescan();
    }

    public void Rescan()
    {
        if (_disposed) return;
        lock (_lock) _cts?.Cancel();
        _wake.Set();
    }

    /// <summary>前に読めなかった写真も含めて、確かめ直す。</summary>
    public void Reload() { _retry = true; _unwatchable.Clear(); Rescan(); }
    /// <summary>外付けドライブがつながった。</summary>
    public void Reconnected() { _unwatchable.Clear(); RescanSoon(); }
    long _since, _listMs; // 確かめ直しを待ち始めた時刻と、前回フォルダを調べるのにかかった時間
    volatile bool _listing;

    /// <summary>
    /// 変更が続くことが多いので、少し落ち着いてから確かめ直す。書き出しなどで長く続くときは、数秒ごとに途中まで出す。
    /// 写真が多くて調べるのに時間がかかる場合は、その分だけ間を空ける。
    /// </summary>
    public void RescanSoon()
    {
        long now = Environment.TickCount64, first = Interlocked.CompareExchange(ref _since, now, 0);
        long wait = first == 0 ? 1500 : Math.Clamp(first + Math.Max(4000, Interlocked.Read(ref _listMs) * 10) - now, 0, 1500);
        try { if (!_disposed) _debounce.Change(wait, Timeout.Infinite); }
        catch (ObjectDisposedException) { } // ちょうど閉じたところ
    }

    void Settle()
    {
        Interlocked.Exchange(ref _since, 0);
        // フォルダを調べている途中でやり直すと、変更が続く間ずっと終わらない。調べ終えてから、もう一度調べる
        if (_listing) _wake.Set(); else Rescan();
    }

    public static bool IsUnder(string path, string dir)
    {
        dir = Path.TrimEndingDirectorySeparator(dir);
        return path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)
            && (path.Length == dir.Length || path[dir.Length] == '\\' || dir.EndsWith('\\'));
    }

    void Loop()
    {
        while (true)
        {
            _wake.WaitOne();
            if (_disposed) return;
            CancellationTokenSource cts;
            string[] roots;
            lock (_lock) { _cts = cts = new(); roots = _roots; }
            Failed = false;
            // つながっていないフォルダは確かめるだけで時間がかかることがあるので、画面とは別のスレッドで見張り直す
            try { Watch(roots); Scan(roots, cts.Token); }
            catch (OperationCanceledException) { }
            catch (Exception e) { Failed = true; Status?.Invoke("読み込みエラー: " + e.Message); }
            finally { _listing = false; }
        }
    }

    /// <summary>
    /// 開いている間に、フォルダの名前が変わった。索引も移しておき、写真を読み直さずに済ませる。
    /// 変わる前から続いている走査の結果は、もう古いので出さない。このあと必ず調べ直す。
    /// </summary>
    void Rename(string from, string to)
    {
        if (!string.Equals(Path.GetDirectoryName(from), Path.GetDirectoryName(to), StringComparison.OrdinalIgnoreCase)) return;
        lock (_publish)
        {
            _renames++;
            foreach (var p in _known.Values)
                if (IsUnder(p.Path, from) && _known.TryRemove(p.Path, out _)) { var q = p.Moved(from, to); _known[q.Path] = q; }
            Renamed?.Invoke(from, to);
        }
    }

    /// <summary>写真をゴミ箱に移した。続いている走査の結果にはまだ載っているので、出さずに調べ直す。</summary>
    public void Forget(Photo p)
    {
        lock (_publish) { _renames++; _known.TryRemove(p.Path, out _); }
        RescanSoon();
    }

    /// <summary>ゴミ箱から戻した。</summary>
    public void Remember(Photo p)
    {
        lock (_publish) { _renames++; _known[p.Path] = p; }
        RescanSoon();
    }

    /// <summary>名前が変わったのはフォルダか。続けて変えると、知らせが届くころには新しい名前もないことがあるので、元の名前の下に写真があったかも見る。</summary>
    bool WasFolder(string from, string to) => Directory.Exists(to)
        || (!File.Exists(to) && _known.Values.Any(p => p.Path.Length > from.Length && IsUnder(p.Path, from)));

    /// <summary>閉じている間などに名前が変わったフォルダを探す。同じ親の中で、消えたものと増えたものの写真がすべて同じで、組み合わせが1つに決まるときだけ。</summary>
    static List<(string From, string To)> FindRenames(string[] roots, ICollection<Photo> before, Dictionary<string, Photo> now)
    {
        var result = new List<(string, string)>();
        var old = new HashSet<string>(before.Select(p => p.Path), StringComparer.OrdinalIgnoreCase);
        Photo[] gone = before.Where(p => !now.ContainsKey(p.Path)).ToArray(), came = now.Values.Where(p => !old.Contains(p.Path)).ToArray();
        if (gone.Length == 0 || came.Length == 0) return result;
        foreach (var root in roots.Select(Path.TrimEndingDirectorySeparator))
        {
            HashSet<string> Tree(IEnumerable<Photo> photos)
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var dir in photos.Select(p => p.Dir).Distinct(StringComparer.OrdinalIgnoreCase))
                    if (IsUnder(dir, root))
                        for (var d = dir; d != null && set.Add(d) && d.Length > root.Length; d = Path.GetDirectoryName(d)) { }
                return set;
            }
            HashSet<string> was = Tree(before), has = Tree(now.Values);
            // 親はそのままで、そのフォルダだけがなくなった(増えた)もの
            ILookup<(string, string), string> Only(HashSet<string> a, HashSet<string> b, Photo[] photos) => a
                .Where(d => !b.Contains(d) && Path.GetDirectoryName(d) is { } up && a.Contains(up) && b.Contains(up))
                .ToLookup(d => (Path.GetDirectoryName(d)!.ToUpperInvariant(), string.Join('\n', photos.Where(p => IsUnder(p.Path, d))
                    .Select(p => $"{p.Path[d.Length..].ToUpperInvariant()}|{p.Size}|{p.MtimeUtc}").Order(StringComparer.Ordinal))));
            var to = Only(has, was, came);
            foreach (var g in Only(was, has, gone))
                if (g.Count() == 1 && to[g.Key].ToArray() is [var one]) result.Add((g.First(), one));
        }
        return result;
    }

    void Scan(string[] roots, CancellationToken ct)
    {
        int seq;
        lock (_publish) seq = _renames;
        void Publish(Photo[] photos) { lock (_publish) if (seq == _renames) Changed?.Invoke(photos); }
        Status?.Invoke("フォルダを確認中…");
        var found = new Dictionary<string, Photo>(StringComparer.OrdinalIgnoreCase);
        bool allOnline = true;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _listing = true;
        foreach (var root in roots)
        {
            try
            {
                if (!Directory.Exists(root)) throw new DirectoryNotFoundException();
                using var files = new Walker(root);
                while (files.MoveNext())
                {
                    var p = files.Current;
                    ct.ThrowIfCancellationRequested();
                    found[p.Path] = _known.TryGetValue(p.Path, out var k) && k.SameFile(p) && !(_retry && k.HasMeta && k.W == 0) ? k.At(p) : p;
                }
                // 途中で抜かれると、残りは「空」に見えるだけのことがある。消えたと取り違えない
                if (!Directory.Exists(root)) throw new DirectoryNotFoundException();
                if (files.Denied) KeepDenied(root);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // 外付けドライブ等が未接続、または途中で切れた: 索引は消さずに残し、ほかのフォルダは続ける
                allOnline = false;
                foreach (var p in _known.Values) if (IsUnder(p.Path, root)) found.TryAdd(p.Path, p);
            }
        }
        _listing = false;
        Interlocked.Exchange(ref _listMs, clock.ElapsedMilliseconds);

        // 権限がなくて中を見られなかったフォルダの写真は、消えたと取り違えずに残す
        void KeepDenied(string root)
        {
            var denied = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in _known.Values)
            {
                if (!IsUnder(p.Path, root) || found.ContainsKey(p.Path)) continue;
                ct.ThrowIfCancellationRequested();
                if (!denied.TryGetValue(p.Dir, out var no)) denied[p.Dir] = no = IsDenied(p.Dir);
                if (no || File.Exists(p.Path)) found[p.Path] = p;
            }
        }
        var renames = FindRenames(roots, _known.Values, found);
        lock (_publish)
        {
            if (seq != _renames) throw new OperationCanceledException(); // 調べている間に名前が変わった。すぐに調べ直す
            foreach (var (from, to) in renames) Renamed?.Invoke(from, to);
        }
        foreach (var (from, to) in renames)
            foreach (var p in _known.Values)
                if (IsUnder(p.Path, from) && found.TryGetValue(to + p.Path[from.Length..], out var n)) found[n.Path] = p.At(n);
        _retry = false;
        foreach (var path in _known.Keys) if (!found.ContainsKey(path)) _known.TryRemove(path, out _);
        foreach (var (path, p) in found) _known[path] = p;

        var all = found.Values.ToArray();
        Publish((Photo[])all.Clone());

        // 撮影日時と寸法の読み取り
        var todo = Enumerable.Range(0, all.Length).Where(i => !all[i].HasMeta && !all[i].Cloud)
            .OrderByDescending(i => all[i].MtimeUtc).ToArray();
        if (todo.Length > 0)
        {
            int done = 0;
            var saved = System.Diagnostics.Stopwatch.StartNew();
            RunWorkers(Math.Clamp(Environment.ProcessorCount / 2, 2, 6), todo.Length, ct, n =>
            {
                int i = todo[n];
                try { _known[all[i].Path] = all[i] = Imaging.ReadMeta(all[i]); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // 書き出し中など。次の走査で再試行
                Interlocked.Increment(ref done);
            }, () =>
            {
                Status?.Invoke($"写真を読み込み中 {done:N0} / {todo.Length:N0}");
                Publish((Photo[])all.Clone());
                if (saved.ElapsedMilliseconds > 30000) { SaveIndex((Photo[])all.Clone()); saved.Restart(); } // 途中で閉じても、続きから始められる
            });
            Publish((Photo[])all.Clone());
        }
        SaveIndex(all);

        // 手が空いているうちに、残りのサムネイルを作っておく
        var missing = all.Where(p => !p.Cloud && p.W > 0 && !_store.Exists(p))
            .OrderByDescending(p => p.Taken).ToArray();
        ct.ThrowIfCancellationRequested();
        if (missing.Length > 0)
        {
            int made = 0;
            RunWorkers(Math.Clamp(Environment.ProcessorCount / 4, 1, 3), missing.Length, ct, n =>
            {
                _store.Ensure(missing[n]);
                Interlocked.Increment(ref made);
            }, () => Status?.Invoke($"サムネイルを作成中 {made:N0} / {missing.Length:N0}"));
        }
        if (allOnline) _store.Prune(all, ct);
        lock (_lock) if (ReferenceEquals(roots, _roots)) Status?.Invoke(null);
    }

    static void RunWorkers(int threads, int count, CancellationToken ct, Action<int> work, Action tick)
    {
        int next = -1;
        var ts = new Thread[threads];
        for (int t = 0; t < threads; t++)
        {
            ts[t] = new Thread(() =>
            {
                int i;
                while (!ct.IsCancellationRequested && (i = Interlocked.Increment(ref next)) < count) work(i);
            }) { IsBackground = true, Priority = ThreadPriority.Lowest };
            ts[t].Start();
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        tick();
        foreach (var t in ts)
            while (!t.Join(100))
                if (sw.ElapsedMilliseconds > 1500 && !ct.IsCancellationRequested) { tick(); sw.Restart(); }
        ct.ThrowIfCancellationRequested();
    }

    static bool IsDenied(string dir)
    {
        try { using var e = Directory.EnumerateFileSystemEntries(dir).GetEnumerator(); e.MoveNext(); return false; }
        catch (UnauthorizedAccessException) { return true; }
        catch (IOException) { return false; }
    }

    /// <summary>フォルダの中の写真を順に返す。権限のない場所は飛ばし、飛ばしたことを覚えておく。</summary>
    sealed class Walker(string root) : FileSystemEnumerator<Photo>(root,
        new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, MaxRecursionDepth = 32 })
    {
        const FileAttributes Offline = FileAttributes.Offline | (FileAttributes)0x400000; // RECALL_ON_DATA_ACCESS
        public bool Denied { get; private set; }

        protected override Photo TransformEntry(ref FileSystemEntry e) =>
            new(e.ToFullPath(), e.Length, e.LastWriteTimeUtc.Ticks, (e.Attributes & Offline) != 0);
        protected override bool ShouldIncludeEntry(ref FileSystemEntry e) => !e.IsDirectory && Imaging.IsPhoto(e.FileName);
        protected override bool ShouldRecurseIntoEntry(ref FileSystemEntry e) =>
            (e.Attributes & FileAttributes.ReparsePoint) == 0 || !LoopsBack(e.ToFullPath());
        protected override bool ContinueOnError(int error)
        {
            if (error != 5) return false; // ERROR_ACCESS_DENIED
            return Denied = true;
        }
    }

    /// <summary>自分の上位を指すリンク。たどると同じ写真が何重にも増える。</summary>
    static bool LoopsBack(string dir)
    {
        try { return Directory.ResolveLinkTarget(dir, true) is { } to && IsUnder(dir, to.FullName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    void Watch(string[] roots)
    {
        lock (_watchers)
        {
            if (_disposed) return;
            foreach (var w in _watchers) w.Dispose();
            _watchers.Clear();
            foreach (var r in roots)
            {
                try
                {
                    if (_unwatchable.ContainsKey(r) || !Directory.Exists(r)) continue;
                    var w = new FileSystemWatcher(r)
                    {
                        IncludeSubdirectories = true, InternalBufferSize = 65536,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.Attributes,
                    };
                    void On(object s, FileSystemEventArgs e)
                    {
                        if (IsUnder(e.FullPath, Settings.DataDir)) return;
                        bool renamed = e is RenamedEventArgs { OldFullPath: { } old } && WasFolder(old, e.FullPath);
                        if (renamed) Rename(((RenamedEventArgs)e).OldFullPath, e.FullPath);
                        bool folderEvent = e.ChangeType != WatcherChangeTypes.Changed && !Path.HasExtension(e.FullPath);
                        if (renamed || folderEvent || Imaging.IsPhoto(e.FullPath)
                            || (e is RenamedEventArgs n && Imaging.IsPhoto(n.OldFullPath))
                            || (e.ChangeType is WatcherChangeTypes.Deleted or WatcherChangeTypes.Created && !File.Exists(e.FullPath)))
                            RescanSoon();
                    }
                    w.Created += On; w.Deleted += On; w.Changed += On;
                    w.Renamed += (s, e) => On(s, e);
                    w.Error += (_, e) =>
                    {
                        // 通知があふれたか、フォルダが見えなくなったときだけ確かめ直す
                        if (e.GetException() is InternalBufferOverflowException || !Directory.Exists(r)) RescanSoon();
                        else _unwatchable[r] = true;
                    };
                    w.EnableRaisingEvents = true;
                    _watchers.Add(w);
                }
                catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { }
            }
        }
    }

    void LoadIndex()
    {
        try
        {
            using var r = new BinaryReader(new BufferedStream(File.OpenRead(IndexPath), 1 << 16));
            if (r.ReadInt32() != Magic) return;
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var p = new Photo(r.ReadString(), r.ReadInt64(), r.ReadInt64(), r.ReadBoolean())
                {
                    HasMeta = r.ReadBoolean(), W = r.ReadInt32(), H = r.ReadInt32(),
                    Orientation = r.ReadByte(), Taken = r.ReadInt64(),
                };
                _ = p.Date; // 日時として扱えない値なら、ここで壊れていると分かる
                _known[p.Path] = p;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        catch { _known.Clear(); } // 壊れていたら、読み直して作り直す
    }

    static void SaveIndex(Photo[] all)
    {
        try
        {
            Directory.CreateDirectory(Settings.DataDir);
            var tmp = IndexPath + ".tmp";
            using (var w = new BinaryWriter(new BufferedStream(File.Create(tmp), 1 << 16)))
            {
                w.Write(Magic); w.Write(all.Length);
                foreach (var p in all)
                {
                    w.Write(p.Path); w.Write(p.Size); w.Write(p.MtimeUtc); w.Write(p.Cloud); w.Write(p.HasMeta && p.W > 0); // 読めなかったものは、次の起動で試し直す
                    w.Write(p.W); w.Write(p.H); w.Write(p.Orientation); w.Write(p.Taken);
                }
            }
            File.Move(tmp, IndexPath, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_lock) _cts?.Cancel();
        // 応答のないフォルダを確かめている最中なら、待たずに閉じる
        if (Monitor.TryEnter(_watchers))
            try { foreach (var w in _watchers) w.Dispose(); } finally { Monitor.Exit(_watchers); }
        _debounce.Dispose();
        _wake.Set();
    }
}
