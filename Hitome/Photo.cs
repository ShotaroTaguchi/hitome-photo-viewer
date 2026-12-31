using System.Security.Cryptography;
using System.Text;

namespace Hitome;

/// <summary>1枚の写真。不変なので、スレッド間でそのまま受け渡せる。</summary>
public sealed class Photo(string path, long size, long mtimeUtc, bool cloud)
{
    public readonly string Path = path;
    public readonly long Size = size;
    public readonly long MtimeUtc = mtimeUtc;
    /// <summary>OneDrive等のオンラインのみのファイル。勝手にダウンロードしないよう、開くまで中身を読まない。</summary>
    public readonly bool Cloud = cloud;

    public bool HasMeta { get; init; }
    /// <summary>回転適用後のピクセルサイズ。読めないファイルは 0。</summary>
    public int W { get; init; }
    public int H { get; init; }
    public byte Orientation { get; init; } = 1;
    /// <summary>撮影日時(ローカル時刻)。EXIFに無ければ更新日時。</summary>
    public long Taken { get; init; } = new DateTime(mtimeUtc, DateTimeKind.Utc).ToLocalTime().Ticks;

    public string Name => System.IO.Path.GetFileName(Path);
    public string Dir => _dir ??= System.IO.Path.GetDirectoryName(Path) ?? "";
    string? _dir;
    public DateTime Date => new(Taken);
    public double Aspect => W > 0 && H > 0 ? (double)W / H : 1.5;

    /// <summary>サムネイルのキー。ファイルが更新されると変わる。</summary>
    public string Key => _key ??= Convert.ToHexString(
        SHA1.HashData(Encoding.UTF8.GetBytes($"{Path.ToUpperInvariant()}|{MtimeUtc}|{Size}{(Imaging.MayBeClear(Path) ? "|a" : "")}")));
    string? _key;

    public bool SameFile(Photo o) => Size == o.Size && MtimeUtc == o.MtimeUtc;

    /// <summary>中身は同じまま、置き場所(OneDriveの「空き容量を増やす」など)や、名前の大文字・小文字だけが変わったもの。</summary>
    public Photo At(Photo now) => now.Cloud == Cloud && now.Path == Path ? this : new(now.Path, Size, MtimeUtc, now.Cloud)
    {
        HasMeta = HasMeta, W = W, H = H, Orientation = Orientation, Taken = Taken,
    };

    /// <summary>フォルダの名前が変わった後の、同じ写真。</summary>
    public Photo Moved(string from, string to) => Library.IsUnder(Path, from) ? At(new(to + Path[from.Length..], Size, MtimeUtc, Cloud)) : this;

    public Photo With(int w, int h, byte orientation, long? taken) => new(Path, Size, MtimeUtc, Cloud)
    {
        HasMeta = true, W = w, H = h, Orientation = orientation, Taken = taken ?? Taken,
    };
}
