using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hitome;

/// <summary>新しい版。Url が null のときは自動では入れ替えられないので、ダウンロードページを開く。</summary>
sealed record Release(Version Version, string? Url, string? Sha256, string Notes = "");

/// <summary>
/// GitHubのReleasesで新しい版を確かめ、自分のexeを入れ替える。
/// 動いているexeは上書きできないが改名はできるので、自分をどけてから新しい方を元の名前に置く。
/// </summary>
static class Updater
{
    const string Repo = "ShotaroTaguchi/hitome-photo-viewer";
    public const string Home = $"https://github.com/{Repo}";
    public const string Page = $"{Home}/releases/latest";
    public const string History = $"{Home}/releases";
    /// <summary>この版で変わったこと。つながっていなくても見せられるよう、exeに入れておく。</summary>
    public static string Changes
    {
        get
        {
            using var r = new StreamReader(typeof(Updater).Assembly.GetManifestResourceStream("CHANGES.md")!);
            return Summary(r.ReadToEnd());
        }
    }
    const string Asset = "Hitome.exe";

    static readonly HttpClient Http = Client();
    static HttpClient Client()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 100 << 20 };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Hitome"); // GitHubが名乗ることを求めている
        return c;
    }

    /// <summary>末尾の0を省いた、画面に出す版の番号。</summary>
    public static string Short(Version v) => v.ToString(v.Build > 0 ? 3 : 2);
    /// <summary>前回動かした版から新しくなったか。</summary>
    internal static bool Raised(string? last, Version current) => !Version.TryParse(last, out var v) || Three(v) < current;

    public static Version Current { get; } = Three(typeof(Updater).Assembly.GetName().Version!);
    static Version Three(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>今より新しい版があれば返す。つながらないときは例外になる。</summary>
    public static async Task<Release?> Check() => Parse(await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"), Current);

    internal static Release? Parse(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        if (!Version.TryParse(doc.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v'), out var v) || (v = Three(v)) <= current) return null;
        var notes = doc.RootElement.TryGetProperty("body", out var b) ? Summary(b.GetString() ?? "") : "";
        foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            if (a.GetProperty("name").GetString() == Asset
                && a.GetProperty("browser_download_url").GetString() is { } url && url.StartsWith($"https://github.com/{Repo}/releases/download/", StringComparison.Ordinal)
                && a.TryGetProperty("digest", out var d) && d.GetString() is { } sha && sha.StartsWith("sha256:", StringComparison.Ordinal))
                return new(v, url, sha[7..], notes);
        return new(v, null, null, notes);
    }

    /// <summary>説明文のうち、変わったことの部分。「---」より下は、初めての人向けの入れ方なので省く。</summary>
    internal static string Summary(string body)
    {
        var lines = new List<string>();
        foreach (var raw in body.ReplaceLineEndings("\n").Split('\n'))
        {
            var t = raw.Trim();
            if (t.StartsWith("---", StringComparison.Ordinal)) break;
            if (t.Length == 0) continue;
            t = Regex.Replace(t, @"\[([^\]]*)\]\([^)]*\)", "$1").Replace("**", "").Replace("`", ""); // リンクや強調の記号を外す
            t = Regex.Replace(t, @"^#+\s*", "");
            lines.Add(Regex.Replace(t, @"^[-*]\s+", "・"));
        }
        return string.Join("\n", lines.Count > 8 ? lines.Take(8).Append("…") : lines);
    }

    /// <summary>progress には 0〜100 を渡す。</summary>
    public static async Task<byte[]> Download(Release r, Action<int> progress)
    {
        using var res = await Http.GetAsync(r.Url, HttpCompletionOption.ResponseHeadersRead);
        res.EnsureSuccessStatusCode();
        using var body = await res.Content.ReadAsStreamAsync();
        var bytes = await ReadAll(body, res.Content.Headers.ContentLength, progress);
        if (!Matches(bytes, r.Sha256!)) throw new InvalidDataException("ダウンロードしたファイルが壊れています");
        return bytes;
    }
    internal static async Task<byte[]> ReadAll(Stream from, long? total, Action<int> progress)
    {
        using var all = new MemoryStream();
        using var stall = new CancellationTokenSource();
        var buf = new byte[81920];
        while (true)
        {
            stall.CancelAfter(TimeSpan.FromSeconds(30)); // 遅い回線でも進んでいる間は待ち、止まったら諦める
            int n;
            try { n = await from.ReadAsync(buf, stall.Token); }
            catch (OperationCanceledException) { throw new IOException("ダウンロードが途中で止まりました"); }
            if (n == 0) return all.ToArray();
            all.Write(buf, 0, n);
            if (all.Length > 100 << 20) throw new InvalidDataException("ダウンロードしたファイルが大きすぎます");
            if (total > 0) progress((int)Math.Min(100, all.Length * 100 / total.Value));
        }
    }
    internal static bool Matches(byte[] bytes, string sha) => Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha, StringComparison.OrdinalIgnoreCase);

    /// <summary>exeを新しい中身に入れ替える。失敗したら元のまま残す。</summary>
    internal static void Swap(string exe, byte[] bytes)
    {
        string fresh = exe + ".new", old = exe + ".old";
        try
        {
            File.WriteAllBytes(fresh, bytes);
            File.Move(exe, old, true);
            try { File.Move(fresh, exe); }
            catch { File.Move(old, exe); throw; }
        }
        catch { try { File.Delete(fresh); } catch { } throw; }
    }

    /// <summary>入れ替えた後に起動できなかったとき、前の版へ戻す。</summary>
    internal static void Undo(string exe) => File.Move(exe + ".old", exe, true);

    /// <summary>前の版を片付ける。まだ終わりきっていないことがあるので、少し待ちながら試す。</summary>
    public static async Task Tidy(string exe)
    {
        for (int i = 0; i < 10 && File.Exists(exe + ".old"); i++)
        {
            await Task.Delay(2000);
            try { File.Delete(exe + ".old"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
