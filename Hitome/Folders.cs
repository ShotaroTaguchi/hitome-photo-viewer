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

    public void Forget(string dir)
    {
        foreach (var k in rules.Keys.Where(k => Library.IsUnder(k, dir)).ToArray()) rules.Remove(k);
        _cache.Clear();
    }
}

static class Folders
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int StrCmpLogicalW(string a, string b);
    /// <summary>エクスプローラーと同じ、数字を数として比べる並び順。</summary>
    public static readonly Comparer<string> Natural = Comparer<string>.Create(StrCmpLogicalW);

    static readonly Comparer<string[]> ByLevel = Comparer<string[]>.Create((a, b) =>
    {
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++) if (Natural.Compare(a[i], b[i]) is not 0 and var c) return c;
        return a.Length - b.Length;
    });

    /// <summary>写真を含むフォルダだけのツリー。枚数は配下すべての合計。</summary>
    public static List<FolderRow> Build(IReadOnlyCollection<Photo> photos, IEnumerable<string> roots, FolderRules rules)
    {
        var counts = photos.GroupBy(p => p.Dir, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count());
        var result = new List<FolderRow>();
        foreach (var root in roots)
        {
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
            var top = new FolderRow { Name = name.Length > 0 ? name : root, Path = root, IsRoot = true };
            var map = new Dictionary<string, FolderRow>(StringComparer.OrdinalIgnoreCase) { [Path.TrimEndingDirectorySeparator(root)] = top };
            FolderRow Get(string dir)
            {
                dir = Path.TrimEndingDirectorySeparator(dir);
                if (map.TryGetValue(dir, out var r)) return r;
                var parent = Get(Path.GetDirectoryName(dir)!);
                r = new FolderRow { Name = Path.GetFileName(dir), Path = dir, Depth = parent.Depth + 1 };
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
                r.Children.Sort((a, b) => Natural.Compare(a.Name, b.Name));
                r.Count += r.Children.Sum(Sum);
                r.Shown += r.Children.Sum(c => c.Shown);
                return r.Count;
            }
            Sum(top);
            result.Add(top);
        }
        return result;
    }

    /// <summary>並べ替えとグループ分け。</summary>
    public static (List<Photo> Items, List<PhotoGroup> Groups) Arrange(IEnumerable<Photo> photos, SortMode sort, GroupMode group, IReadOnlyList<string> roots)
    {
        var list = photos.ToList();
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (group == GroupMode.Folder)
        {
            // 左のフォルダ一覧と同じ並び。登録した順に、その中は1階層ずつ名前順
            int Root(string d) { for (int i = 0; i < roots.Count; i++) if (Library.IsUnder(d, roots[i])) return i; return roots.Count; }
            foreach (var d in list.Select(p => p.Dir).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Root).ThenBy(d => d.Split('\\'), ByLevel)) rank[d] = rank.Count;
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
