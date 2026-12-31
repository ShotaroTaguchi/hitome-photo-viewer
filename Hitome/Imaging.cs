using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Hitome;

/// <summary>Windows標準のデコーダー(WIC)による読み込み。</summary>
static class Imaging
{
    static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".tif", ".tiff", ".bmp", ".gif",
        ".webp", ".heic", ".heif", ".hif", ".avif", ".jxl",
    };
    /// <summary>透明な部分を持てる形式か。</summary>
    public static bool MayBeClear(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".jpe" or ".jfif" or ".bmp");

    /// <summary>実際に透明な部分があるか。</summary>
    public static bool HasClear(BitmapSource b)
    {
        if (b.Format != PixelFormats.Bgra32 && b.Format != PixelFormats.Pbgra32)
        {
            if (b.Palette is not { } pal || !pal.Colors.Any(c => c.A < 255)) return false;
            b = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        }
        var px = new byte[b.PixelWidth * 4 * b.PixelHeight];
        b.CopyPixels(px, b.PixelWidth * 4, 0);
        for (int i = 3; i < px.Length; i += 4) if (px[i] < 255) return true;
        return false;
    }

    public static bool IsPhoto(ReadOnlySpan<char> name) => Exts.Contains(Path.GetExtension(name).ToString());

    static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);

    static object? Query(BitmapMetadata? m, string q)
    {
        try { return m?.GetQuery(q); } catch { return null; }
    }

    public static Photo ReadMeta(Photo p)
    {
        using var fs = Open(p.Path);
        try
        {
            var f = BitmapDecoder.Create(fs,
                BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.None).Frames[0];
            var m = f.Metadata as BitmapMetadata;

            // HEIF系はデコーダーが回転済みの画像を返すので、EXIFの回転を重ねない
            byte o = 1;
            if (Path.GetExtension(p.Path).ToLowerInvariant() is not (".heic" or ".heif" or ".hif" or ".avif" or ".jxl")
                && Query(m, "System.Photo.Orientation") is ushort v and >= 1 and <= 8) o = (byte)v;

            long? taken = null;
            if (Query(m, "System.Photo.DateTaken") is FILETIME ft)
            {
                var t = DateTime.FromFileTime(((long)ft.dwHighDateTime << 32) | (uint)ft.dwLowDateTime);
                if (t.Year > 1900) taken = t.Ticks;
            }
            return o >= 5 ? p.With(f.PixelHeight, f.PixelWidth, o, taken) : p.With(f.PixelWidth, f.PixelHeight, o, taken);
        }
        catch (Exception e) when (e is not IOException { HResult: unchecked((int)0x80070020) })
        {
            return p.With(0, 0, 1, null); // 壊れている / 未対応
        }
    }

    /// <summary>指定した枠(px)に収まる大きさで読み込む。0なら原寸。埋め込みプロファイルはsRGBへ変換される。</summary>
    public static BitmapSource Load(Photo p, int boxW, int boxH)
    {
        if (!p.HasMeta || p.W <= 0) p = ReadMeta(p); // 前に読めなかったものも、もう一度確かめる
        int decodeW = 0, decodeH = 0;
        if (boxW > 0 && boxH > 0 && p.W > 0)
        {
            double s = Math.Min((double)boxW / p.W, (double)boxH / p.H);
            if (s < 1)
            {
                (decodeW, decodeH) = (Math.Max(1, (int)Math.Round(p.W * s)), Math.Max(1, (int)Math.Round(p.H * s)));
                if (p.Orientation >= 5) (decodeW, decodeH) = (decodeH, decodeW); // 回転前の向きで指定する
            }
        }
        BitmapSource b;
        try { b = Decode(p.Path, decodeW, decodeH, BitmapCreateOptions.None); }
        catch (Exception e) when (e is not IOException)
        {
            b = Decode(p.Path, decodeW, decodeH, BitmapCreateOptions.IgnoreColorProfile); // 壊れたプロファイル
        }
        if (b.Format.BitsPerPixel > 32)
            b = Bake(new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0));
        if (Orient(p.Orientation) is { } t)
            b = Bake(new TransformedBitmap(b, t));
        // 寸法が分からず縮小を指定できなかったとき、原寸のまま抱え込まない
        if (boxW > 0 && boxH > 0 && p.W <= 0 && Math.Min((double)boxW / b.PixelWidth, (double)boxH / b.PixelHeight) is < 1 and var k)
            b = Bake(new TransformedBitmap(b, new ScaleTransform(k, k)));
        return b;
    }

    public static BitmapSource Decode(string path, int w, int h, BitmapCreateOptions opt)
    {
        using var fs = Open(path);
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.CreateOptions = opt;
        if (w > 0) b.DecodePixelWidth = w;
        if (h > 0) b.DecodePixelHeight = h;
        b.StreamSource = fs;
        b.EndInit();
        b.Freeze();
        return b;
    }

    static BitmapSource Bake(BitmapSource s)
    {
        var c = new CachedBitmap(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        c.Freeze();
        return c;
    }

    static Transform? Orient(int o)
    {
        Matrix? m = o switch
        {
            2 => new(-1, 0, 0, 1, 0, 0),
            3 => new(-1, 0, 0, -1, 0, 0),
            4 => new(1, 0, 0, -1, 0, 0),
            5 => new(0, 1, 1, 0, 0, 0),
            6 => new(0, 1, -1, 0, 0, 0),
            7 => new(0, -1, -1, 0, 0, 0),
            8 => new(0, -1, 1, 0, 0, 0),
            _ => null,
        };
        return m is { } v ? new MatrixTransform(v) : null;
    }

    /// <summary>撮影情報。無い項目は null。</summary>
    public static Exif ReadExif(Photo p) => TryReadExif(p) ?? Exif.None;

    /// <summary>ファイルを開けなかったときは null。</summary>
    public static Exif? TryReadExif(Photo p)
    {
        try
        {
            using var fs = Open(p.Path);
            var m = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.None).Frames[0].Metadata as BitmapMetadata;
            string? S(string q) => Query(m, q)?.ToString()?.Trim('\0', ' ') is { Length: > 0 } s ? s : null;
            double? D(string q)
            {
                try { return Query(m, q) is { } o && Convert.ToDouble(o) is > 0 and < 1e9 and var d ? d : null; } catch { return null; }
            }
            return new(S("System.Photo.CameraManufacturer"), S("System.Photo.CameraModel"),
                S("System.Photo.LensModel") ?? S("/app1/ifd/exif/{ushort=42036}"),
                D("System.Photo.FocalLength") is { } fl ? $"{fl:0.#}" : null,
                D("System.Photo.FNumber") is { } fn ? $"{fn:0.#}" : null,
                D("System.Photo.ExposureTime") is { } t ? (t < 0.3 ? $"1/{Math.Round(1 / t)}" : $"{t:0.#}") : null,
                D("System.Photo.ISOSpeed") is { } iso ? $"{iso:0}" : null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        catch { return Exif.None; }
    }
}

public sealed record Exif(string? Maker, string? Model, string? Lens, string? Focal, string? FNumber, string? Shutter, string? Iso)
{
    public static readonly Exif None = new(null, null, null, null, null, null, null);
    public bool IsEmpty => Model == null && Lens == null && Values.Count == 0;

    /// <summary>前の記号・数値・後ろの単位。数値だけを大きく見せるために分けて持つ。</summary>
    public IReadOnlyList<(string Pre, string Value, string Post)> Values => new (string, string?, string)[]
        { ("", Focal, "mm"), ("f/", FNumber, ""), ("", Shutter, "s"), ("ISO ", Iso, "") }
        .Where(x => x.Item2 != null).Select(x => (x.Item1, x.Item2!, x.Item3)).ToArray();

    /// <summary>ソニーは型番(ILCE-7M3)ではなく、製品名(α7 III)で表す。</summary>
    public string? Camera
    {
        get
        {
            if (Model == null) return null;
            var m = System.Text.RegularExpressions.Regex.Match(Model, @"^ILCE-(\d+)([A-Z]*?)(?:M(\d)([A-Z]?))?$");
            if (!m.Success) return Model;
            string[] roman = ["", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX"];
            var gen = m.Groups[3].Success ? " " + roman[m.Groups[3].Value[0] - '0'] + m.Groups[4].Value : "";
            return $"Sony α{m.Groups[1].Value}{m.Groups[2].Value}{gen}";
        }
    }
}
