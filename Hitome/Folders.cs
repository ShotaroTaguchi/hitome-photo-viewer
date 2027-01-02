using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;

namespace Hitome;

/// <summary>サイドバーの1行。Path が null なら「すべての写真」。</summary>
public sealed class FolderRow : INotifyPropertyChanged
{
    public required string Name { get; init; }
    public string? Path { get; init; }
    public int Depth { get; init; }
    public int Count { get; set; }
    /// <summary>配下のうち表示対象の枚数。</summary>
    public int Shown { get; set; }
    /// <summary>全部表示なら true、一部だけなら null。</summary>
    public bool? Check => Shown == 0 && Count > 0 ? false : Shown == Count ? true : null;
    public double Dim => Check == false ? 0.45 : 1;
    public bool IsRoot { get; init; }
    /// <summary>親の行。登録したフォルダなら null。</summary>
    public FolderRow? Up { get; init; }
    /// <summary>同じ階層にほかのフォルダがあり、並び替えられるか。</summary>
    public bool Movable { get; set; }
    /// <summary>並び順を覚えるときの名前。</summary>
    public string OrderName => IsRoot ? Path! : Name;
    public bool Expanded { get; set; }
    public List<FolderRow> Children { get; } = [];

    /// <summary>並び替えでつかんでいる間は薄くする。</summary>
    public double Fade => Moving ? 0.4 : 1;
    bool _moving;
    public bool Moving
    {
        get => _moving;
        set { if (_moving == value) return; _moving = value; PropertyChanged?.Invoke(this, new(nameof(Fade))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;

    public Thickness Indent => new(Depth * 16, 0, 0, 0);
    public string CountText => Count.ToString("N0");
    public string Chevron => Expanded ? "\uE70D" : "\uE76C";
    public Visibility ExpanderVisibility => Children.Count > 0 ? Visibility.Visible : Visibility.Hidden;
}

/// <summary>フォルダごとの表示可否。指定のないフォルダは、いちばん近い上位フォルダの指定に従う。</summary>
sealed class FolderRules(Dictionary<string, bool> rules)
{
    static string Norm(string p) => Path.TrimEndingDirectorySeparator(p);
    readonly Dictionary<string, bool> _cache = new(StringComparer.OrdinalIgnoreCase);

    public bool IsVisible(string dir)
    {
        dir = Norm(dir);
        if (_cache.TryGetValue(dir, out var v)) return v;
        var hit = rules.Keys.FirstOrDefault(k => string.Equals(k, dir, StringComparison.OrdinalIgnoreCase));
        v = hit != null ? rules[hit] : Path.GetDirectoryName(dir) is not { } up || IsVisible(up);
        return _cache[dir] = v;
    }

    /// <summary>配下の個別指定も含めて切り替える。</summary>
    public void Set(string dir, bool visible)
    {
        dir = Norm(dir);
        Forget(dir);
        if (IsVisible(dir) != visible) rules[dir] = visible;
        _cache.Clear();
    }

    public Dictionary<string, bool> Copy() => new(rules);
    public void Restore(Dictionary<string, bool> to)
    {
        rules.Clear();
        foreach (var (k, v) in to) rules[k] = v;
        _cache.Clear();
    }

    /// <summary>フォルダの名前が変わった。配下の指定も移す。</summary>
    public void Rename(string from, string to)
    {
        var moved = rules.Where(r => Library.IsUnder(r.Key, from)).ToArray();
        foreach (var (k, _) in moved) rules.Remove(k);
        Forget(to); // 前に同じ名前だったフォルダの指定は引き継がない
        foreach (var (k, v) in moved) rules[to + k[from.Length..]] = v;
        _cache.Clear();
    }

    public void Forget(string dir)
    {
        foreach (var k in rules.Keys.Where(k => Library.IsUnder(k, dir)).ToArray()) rules.Remove(k);
        _cache.Clear();
    }
}

/// <summary>手で付けたフォルダの並び順。実際の親フォルダごとに覚えるので、登録の仕方を変えても残る。</summary>
sealed class FolderOrders(Dictionary<string, List<string>> saved)
{
    readonly Dictionary<string, Dictionary<string, int>> _ranks = new(StringComparer.OrdinalIgnoreCase);
    static string Key(string? parent) => parent?.TrimEnd('\\') ?? "";
    string? Find(string? parent) => saved.Keys.FirstOrDefault(k => string.Equals(k, Key(parent), StringComparison.OrdinalIgnoreCase));

    public bool Any => saved.Count > 0;
    public bool Has(string? parent) => Find(parent) != null;

    /// <summary>付けた順番。付けていないもの(後からできたフォルダなど)は最後。</summary>
    public int Rank(string? parent, string name)
    {
        if (saved.Count == 0) return int.MaxValue;
        if (!_ranks.TryGetValue(Key(parent), out var r))
        {
            _ranks[Key(parent)] = r = new(StringComparer.OrdinalIgnoreCase);
            if (Find(parent) is { } k) foreach (var n in saved[k]) r.TryAdd(n, r.Count);
        }
        return r.GetValueOrDefault(name, int.MaxValue);
    }

    /// <summary>順番を付ける。null なら元の順に戻す。</summary>
    public void Set(string? parent, List<string>? names)
    {
        if (Find(parent) is { } k) saved.Remove(k);
        if (names != null) saved[Key(parent)] = names;
        _ranks.Clear();
    }

    public Dictionary<string, List<string>> Copy() => new(saved);
    public void Restore(Dictionary<string, List<string>> to)
    {
        saved.Clear();
        foreach (var (k, v) in to) saved[k] = v;
        _ranks.Clear();
    }

    /// <summary>フォルダの名前が変わった。位置と、その中で付けた順番を移す。</summary>
    public void Rename(string from, string to) { Rename(saved, from, to); _ranks.Clear(); }
    public static void Rename(Dictionary<string, List<string>> all, string from, string to)
    {
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        var moved = all.Where(o => o.Key.Length > 0 && Library.IsUnder(o.Key, from)).ToArray();
        foreach (var (k, _) in moved) all.Remove(k);
        foreach (var k in all.Keys.Where(k => k.Length > 0 && Library.IsUnder(k, to)).ToArray()) all.Remove(k); // 前に同じ名前だったフォルダの分
        foreach (var (k, v) in moved) all[to + k[from.Length..]] = v;
        string old = Path.GetFileName(from), now = Path.GetFileName(to);
        if (all.Keys.FirstOrDefault(k => Same(k, Key(Path.GetDirectoryName(from)))) is { } up)
            all[up] = all[up].Where(n => Same(n, old) || !Same(n, now)).Select(n => Same(n, old) ? now : n).ToList();
    }

    /// <summary>登録したフォルダを、付けた順に並べる。付けていなければ追加した順。</summary>
    public List<string> Roots(IEnumerable<string> roots) => roots.OrderBy(r => Rank(null, r)).ToList();

    /// <summary>同じ登録フォルダの中にある2つを、左の一覧と同じ順で比べる。</summary>
    public int Compare(string[] a, string[] b)
    {
        int n = Math.Min(a.Length, b.Length), i = 0;
        while (i < n && string.Equals(a[i], b[i], StringComparison.OrdinalIgnoreCase)) i++;
        return i == n ? a.Length - b.Length : Compare(string.Join('\\', a[..i]), a[i], b[i]);
    }
    public int Compare(string? parent, string a, string b)
    {
        int c = Rank(parent, a).CompareTo(Rank(parent, b));
        return c != 0 ? c : Folders.Natural.Compare(a, b);
    }
}

static class Folders
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int StrCmpLogicalW(string a, string b);
    /// <summary>エクスプローラーと同じ、数字を数として比べる並び順。</summary>
    public static readonly Comparer<string> Natural = Comparer<string>.Create(StrCmpLogicalW);

    /// <summary>写真を含むフォルダだけのツリー。枚数は配下すべての合計。</summary>
    public static List<FolderRow> Build(IReadOnlyCollection<Photo> photos, IEnumerable<string> roots, FolderRules rules, FolderOrders orders)
    {
        var counts = photos.GroupBy(p => p.Dir, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count());
        var result = new List<FolderRow>();
        foreach (var root in orders.Roots(roots))
        {
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
            var top = new FolderRow { Name = name.Length > 0 ? name : root, Path = root, IsRoot = true };
            var map = new Dictionary<string, FolderRow>(StringComparer.OrdinalIgnoreCase) { [Path.TrimEndingDirectorySeparator(root)] = top };
            FolderRow Get(string dir)
            {
                dir = Path.TrimEndingDirectorySeparator(dir);
                if (map.TryGetValue(dir, out var r)) return r;
                var parent = Get(Path.GetDirectoryName(dir)!);
                r = new FolderRow { Name = Path.GetFileName(dir), Path = dir, Depth = parent.Depth + 1, Up = parent };
                parent.Children.Add(r);
                return map[dir] = r;
            }
            foreach (var (dir, n) in counts) if (Library.IsUnder(dir, root))
            {
                var row = Get(dir);
                row.Count += n;
                if (rules.IsVisible(dir)) row.Shown += n;
            }
            int Sum(FolderRow r)
            {
                r.Children.Sort((a, b) => orders.Compare(r.Path, a.Name, b.Name));
                foreach (var c in r.Children) c.Movable = r.Children.Count > 1;
                r.Count += r.Children.Sum(Sum);
                r.Shown += r.Children.Sum(c => c.Shown);
                return r.Count;
            }
            Sum(top);
            result.Add(top);
        }
        foreach (var r in result) r.Movable = result.Count > 1;
        return result;
    }

    /// <summary>いま表示しているものの名前。1つのフォルダだけなら、その名前。</summary>
    public static string ShownName(List<FolderRow> tree)
    {
        if (tree.All(r => r.Check == true)) return "すべての写真";
        int all = tree.Sum(r => r.Shown);
        for (var rows = tree; rows.FirstOrDefault(r => r.Shown > 0 && r.Shown == all) is { } r; rows = r.Children)
            if (r.Check == true) return r.Name;
        return "選んだフォルダ";
    }

    /// <summary>並べ替えとグループ分け。</summary>
    public static (List<Photo> Items, List<PhotoGroup> Groups) Arrange(IEnumerable<Photo> photos, SortMode sort, GroupMode group, IReadOnlyList<string> roots, FolderOrders orders)
    {
        var list = photos.ToList();
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (group == GroupMode.Folder)
        {
            // 左のフォルダ一覧と同じ並び
            var top = orders.Roots(roots);
            int Root(string d) { for (int i = 0; i < top.Count; i++) if (Library.IsUnder(d, top[i])) return i; return top.Count; }
            foreach (var d in list.Select(p => p.Dir).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Root).ThenBy(d => d.Split('\\'), Comparer<string[]>.Create(orders.Compare))) rank[d] = rank.Count;
        }

        int KeyOf(Photo p) => group switch
        {
            GroupMode.Month => p.Date.Year * 100 + p.Date.Month,
            GroupMode.Day => (p.Date.Year * 100 + p.Date.Month) * 100 + p.Date.Day,
            GroupMode.Folder => rank[p.Dir],
            _ => 0,
        };
        int dir = group == GroupMode.Folder || sort == SortMode.Oldest ? 1 : -1;
        var keyed = list.Select(p => (Key: KeyOf(p) * dir, Photo: p)).ToArray();
        Array.Sort(keyed, (a, b) =>
        {
            int c = a.Key.CompareTo(b.Key);
            if (c == 0) c = sort switch
            {
                SortMode.Newest => b.Photo.Taken.CompareTo(a.Photo.Taken),
                SortMode.Oldest => a.Photo.Taken.CompareTo(b.Photo.Taken),
                _ => Natural.Compare(a.Photo.Name, b.Photo.Name),
            };
            if (c == 0) c = Natural.Compare(a.Photo.Name, b.Photo.Name);
            return c != 0 ? c : string.CompareOrdinal(a.Photo.Path, b.Photo.Path);
        });

        var groups = new List<PhotoGroup>();
        for (int i = 0; i < keyed.Length;)
        {
            int j = i;
            while (j < keyed.Length && keyed[j].Key == keyed[i].Key) j++;
            groups.Add(new(Title(keyed[i].Photo, group, roots), i, j - i));
            i = j;
        }
        return (keyed.Select(k => k.Photo).ToList(), groups);
    }

    public static string Title(Photo p, GroupMode g, IReadOnlyList<string> roots) => g switch
    {
        GroupMode.Month => $"{p.Date:yyyy年M月}",
        GroupMode.Day => p.Date.ToString("yyyy年M月d日 (ddd)", System.Globalization.CultureInfo.GetCultureInfo("ja-JP")),
        GroupMode.Folder => Relative(p.Dir, roots),
        _ => "",
    };

    /// <summary>登録フォルダからの相対位置を「2024 › 京都 › 現像」の形で返す。</summary>
    public static string Relative(string dir, IReadOnlyList<string> roots)
    {
        var root = roots.Where(r => Library.IsUnder(dir, r)).MaxBy(r => r.Length);
        if (root == null) return dir;
        var rel = Path.GetRelativePath(root, dir);
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
        return rel == "." ? (name.Length > 0 ? name : root) : rel.Replace("\\", " › ");
    }
}
