using System.Text.Json;

namespace Hitome;

public enum SortMode { Newest, Oldest, Name }
public enum GroupMode { Month, Day, Folder, None }

public sealed class Settings
{
    public List<string> Roots { get; set; } = [];
    public SortMode Sort { get; set; } = SortMode.Newest;
    public GroupMode Group { get; set; } = GroupMode.Month;
    public double RowHeight { get; set; } = 200;
    /// <summary>フォルダ一覧と上のバーの固定。窓、最大化、全画面で別々に覚える。上のバーは、一覧と1枚表示で共通。</summary>
    public bool Sidebar { get; set; } = true;
    public bool SidebarMax { get; set; }
    public bool SidebarFull { get; set; }
    public bool ViewSidebar { get; set; }
    public bool ViewSidebarMax { get; set; }
    public bool ViewSidebarFull { get; set; }
    public bool TopBarPinned { get; set; }
    public bool TopBarPinnedMax { get; set; }
    public bool TopBarPinnedFull { get; set; }
    public bool ShowInfo { get; set; }
    /// <summary>写真に重ねる撮影情報。</summary>
    public bool ShowExif { get; set; } = true;
    /// <summary>一覧の写真にも撮影情報を重ねる。</summary>
    public bool GridExif { get; set; }
    /// <summary>正方形のタイルで敷き詰める。</summary>
    public bool Tile { get; set; }
    /// <summary>写真を区切る線の太さ。通常の並びとタイルで別々に覚える。</summary>
    public double Gap { get; set; } = 4;
    public double TileGap { get; set; } = 2;
    public ThemeChoice Theme { get; set; } = ThemeChoice.Dark;
    /// <summary>フォルダの表示可否。書かれていないフォルダは、いちばん近い上位の指定に従う。</summary>
    public Dictionary<string, bool> FolderRules { get; set; } = [];
    /// <summary>並び替えた階層の順番。親フォルダのパスごとに、中のフォルダ名を並べる。登録したフォルダ自体は "" に、パスで並べる。書かれていない階層は、追加した順か名前順。</summary>
    public Dictionary<string, List<string>> FolderOrder { get; set; } = [];
    public string? Folder { get; set; }
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public double Width { get; set; } = 1280;
    public double Height { get; set; } = 800;
    public bool Maximized { get; set; }
    /// <summary>写真をゴミ箱に移すことを許可する。</summary>
    public bool AllowTrash { get; set; }
    /// <summary>新しい版があるかを、起動したときに確かめる。</summary>
    public bool CheckUpdates { get; set; } = true;
    /// <summary>前回動かした版。1.13までの設定には書かれていない。</summary>
    public string? LastVersion { get; set; }

    /// <summary>設定・索引・サムネイルの保存先。環境変数 HITOME_DATA で変更できる。</summary>
    public static string DataDir { get; } =
        Environment.GetEnvironmentVariable("HITOME_DATA") is { Length: > 0 } d ? Path.GetFullPath(d)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hitome");

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    static string FilePath => Path.Combine(DataDir, "settings.json");

    public static Settings Load()
    {
        for (int i = 0; ; i++)
        {
            try { return (JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new()).Checked(); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return First(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // ほかのソフトが使っている間は少し待つ。それでも読めなければ、元の設定を既定値で上書きしない
                if (i >= 5) { var s = First(); s._unread = true; return s; }
                Thread.Sleep(100);
            }
            catch
            {
                try { File.Copy(FilePath, FilePath + ".bad", true); } catch { } // 壊れた設定は、手で戻せるように残す
                return First();
            }
        }
    }
    bool _unread;
    /// <summary>前の設定がないときの初期値。更新した後とは区別する。</summary>
    static Settings First() => new() { LastVersion = Updater.Current.ToString() };

    /// <summary>手での編集や版の違いで入りうる、扱えない値を直す。</summary>
    Settings Checked()
    {
        var d = new Settings();
        Roots = (Roots ?? []).Where(r => !string.IsNullOrWhiteSpace(r) && Path.IsPathFullyQualified(r)).ToList();
        FolderRules ??= [];
        FolderOrder = (FolderOrder ?? []).Where(o => o.Value != null).ToDictionary(o => o.Key, o => o.Value.Where(n => n != null).ToList());
        if (!Enum.IsDefined(Sort)) Sort = d.Sort;
        if (!Enum.IsDefined(Group)) Group = d.Group;
        if (!Enum.IsDefined(Theme)) Theme = d.Theme;
        static double Or(double v, double min, double max, double other) => v >= min && v <= max ? v : other;
        RowHeight = Or(RowHeight, 1, 1e6, d.RowHeight);
        Gap = Or(Gap, 0, 1000, d.Gap);
        TileGap = Or(TileGap, 0, 1000, d.TileGap);
        Width = Or(Width, 1, 1e5, d.Width);
        Height = Or(Height, 1, 1e5, d.Height);
        Left = Or(Left, -1e6, 1e6, double.NaN);
        Top = Or(Top, -1e6, 1e6, double.NaN);
        return this;
    }

    public void Save()
    {
        if (_unread) return;
        try
        {
            Directory.CreateDirectory(DataDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
