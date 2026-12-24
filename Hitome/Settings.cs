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
    public bool ShowInfo { get; set; }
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
