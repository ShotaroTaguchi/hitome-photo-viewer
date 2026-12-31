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
    public bool Sidebar { get; set; } = true;
    public bool TopBarPinned { get; set; }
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
    public string? Folder { get; set; }
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public double Width { get; set; } = 1280;
    public double Height { get; set; } = 800;
    public bool Maximized { get; set; }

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
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new(); }
        catch { return new(); }
    }

    public void Save()
    {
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
