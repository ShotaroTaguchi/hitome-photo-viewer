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
        if (!p.HasMeta) p = ReadMeta(p);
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

    /// <summary>情報パネル用の撮影情報。</summary>
    public static List<(string Label, string Value)> ReadExif(Photo p)
    {
        var r = new List<(string, string)>();
        try
        {
            using var fs = Open(p.Path);
            var m = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.None).Frames[0].Metadata as BitmapMetadata;
            string? S(string q) => Query(m, q)?.ToString()?.Trim('\0', ' ') is { Length: > 0 } s ? s : null;
            double? D(string q)
            {
                try { return Query(m, q) is { } o ? Convert.ToDouble(o) : null; } catch { return null; }
            }
            if (S("System.Photo.CameraModel") is { } cam) r.Add(("カメラ", cam));
            if ((S("System.Photo.LensModel") ?? S("/app1/ifd/exif/{ushort=42036}")) is { } lens) r.Add(("レンズ", lens));
            var e = new List<string>();
            if (D("System.Photo.FocalLength") is > 0 and var fl) e.Add($"{fl:0.#}mm");
            if (D("System.Photo.FNumber") is > 0 and var fn) e.Add($"f/{fn:0.#}");
            if (D("System.Photo.ExposureTime") is > 0 and var et) e.Add(et < 0.3 ? $"1/{Math.Round(1 / et)}秒" : $"{et:0.#}秒");
            if (D("System.Photo.ISOSpeed") is > 0 and var iso) e.Add($"ISO {iso:0}");
            if (e.Count > 0) r.Add(("撮影設定", string.Join("   ", e)));
        }
        catch { }
        return r;
    }
}
