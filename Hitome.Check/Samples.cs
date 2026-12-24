using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

/// <summary>テスト用の写真もどきを作る。</summary>
static class Samples
{
    static BitmapSource Scene(int w, int h, int seed)
    {
        var r = new Random(seed);
        Color Hsv(double hue, double s, double v)
        {
            double f(double n) { double k = (n + hue / 60) % 6; return v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1)); }
            return Color.FromRgb((byte)(f(5) * 255), (byte)(f(3) * 255), (byte)(f(1) * 255));
        }
        double hue = r.Next(360);
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Hsv(hue, .55, .75), Hsv((hue + 40) % 360, .3, .98), 90), null, new Rect(0, 0, w, h));
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(230, 255, 248, 225)), null, new Point(w * r.NextDouble(), h * .3), h * .07, h * .07);
            for (int l = 0; l < 4; l++)
            {
                var g = new StreamGeometry();
                double y = h * (.45 + l * .14);
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(0, h), true, true);
                    double a = r.NextDouble() * 6, b = r.NextDouble() * 6;
                    for (int i = 0; i <= 80; i++)
                        c.LineTo(new Point(w * i / 80.0, y + h * .09 * Math.Sin(i / 9.0 + a) + h * .03 * Math.Sin(i / 2.7 + b)), false, true);
                    c.LineTo(new Point(w, h), false, true);
                }
                dc.DrawGeometry(new SolidColorBrush(Hsv((hue + 190) % 360, .5, .6 - l * .13)), null, g);
            }
        }
        var t = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        t.Render(v);
        return t;
    }

    static void Jpeg(BitmapSource b, string path, DateTime? taken, ushort orient = 1, ColorContext? icc = null, bool exif = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        BitmapMetadata? m = null;
        if (exif)
        {
            m = new BitmapMetadata("jpg");
            m.SetQuery("/app1/ifd/{ushort=274}", orient);
            if (taken is { } t)
            {
                m.SetQuery("/app1/ifd/exif/{ushort=36867}", t.ToString("yyyy:MM:dd HH:mm:ss"));
                m.SetQuery("/app1/ifd/{ushort=271}", "SONY");
                m.SetQuery("/app1/ifd/{ushort=272}", "ILCE-7M3");
                m.SetQuery("/app1/ifd/exif/{ushort=42036}", "35mm F1.4 DG DN | Art 021");
                m.SetQuery("/app1/ifd/exif/{ushort=34855}", (ushort)400);
                m.SetQuery("/app1/ifd/exif/{ushort=33437}", (10UL << 32) | 28);  // 2.8
                m.SetQuery("/app1/ifd/exif/{ushort=33434}", (250UL << 32) | 1);  // 1/250
                m.SetQuery("/app1/ifd/exif/{ushort=37386}", (1UL << 32) | 35);
            }
        }
        var e = new JpegBitmapEncoder { QualityLevel = 90 };
        e.Frames.Add(BitmapFrame.Create(b, null, m, icc == null ? null : new([icc])));
        using (var fs = File.Create(path)) e.Save(fs);
        if (taken is { } d) File.SetLastWriteTime(path, d.AddDays(20));
    }

    public static void Make(string root)
    {
        string[] dirs = ["2024/05_京都/現像", "2024/05_京都/現像/SNS用", "2024/08_北海道/富良野/現像", "2025/01_初詣/edit", "2025/04_桜/Lightroom/書き出し", "2025/04_桜/Lightroom/書き出し/モノクロ"];
        DateTime[] dates = [new(2024, 5, 3, 8, 0, 0), new(2024, 5, 4, 9, 0, 0), new(2024, 8, 12, 10, 0, 0), new(2025, 1, 1, 7, 0, 0), new(2025, 4, 2, 11, 0, 0), new(2025, 4, 3, 15, 0, 0)];
        int seed = 1;
        for (int d = 0; d < dirs.Length; d++)
            for (int i = 0; i < 9; i++, seed++)
            {
                var (w, h) = (seed % 5) switch { 0 => (4000, 6000), 3 => (4500, 4500), _ => (6000, 4000) };
                if (d == 0 && i < 3) (w, h) = (6000, 4000);
                Jpeg(Scene(w, h, seed), Path.Combine(root, dirs[d], $"DSC_{i + 1:0000}.jpg"), dates[d].AddMinutes(i * 37));
            }
        File.WriteAllText(Path.Combine(root, "2024/05_京都/DSC_0001.NEF"), "raw");
        File.WriteAllText(Path.Combine(root, "2024/05_京都/DSC_0001.xmp"), "xmp");

        var t = Path.Combine(root, "テスト");
        Directory.CreateDirectory(t);
        File.WriteAllText(Path.Combine(t, "broken.jpg"), "これは画像ではありません");
        Jpeg(Scene(9000, 1200, 77), Path.Combine(t, "panorama.jpg"), new(2024, 8, 13, 10, 0, 0));
        foreach (var (name, enc) in new (string, BitmapEncoder)[] { ("alpha.png", new PngBitmapEncoder()), ("print16.tif", new TiffBitmapEncoder()) })
        {
            enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(Scene(1800, 1200, name.Length), PixelFormats.Rgb48, null, 0)));
            using var fs = File.Create(Path.Combine(t, name));
            enc.Save(fs);
        }

        // 直した後に 左上=赤 右上=緑 左下=青 右下=白 となるよう、逆変換した画素で保存する
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Red, null, new Rect(0, 0, 300, 200)); dc.DrawRectangle(Brushes.Green, null, new Rect(300, 0, 300, 200));
            dc.DrawRectangle(Brushes.Blue, null, new Rect(0, 200, 300, 200)); dc.DrawRectangle(Brushes.White, null, new Rect(300, 200, 300, 200));
        }
        var q = new RenderTargetBitmap(600, 400, 96, 96, PixelFormats.Pbgra32);
        q.Render(v);
        Transform S(double x, double y) => new ScaleTransform(x, y);
        Transform R(double a) => new RotateTransform(a);
        // EXIFの定義: 2=左右反転 3=180° 4=上下反転 5=転置 6=時計回り90°で直る 7=反転置 8=反時計回り90°で直る
        Transform[] inv = [Transform.Identity, S(-1, 1), R(180), S(1, -1), new MatrixTransform(0, 1, 1, 0, 0, 0), R(-90), new MatrixTransform(0, -1, -1, 0, 0, 0), R(90)];
        for (int i = 0; i < 8; i++)
            Jpeg(new TransformedBitmap(q, inv[i]), Path.Combine(t, "回転", $"orient{i + 1}.jpg"), new(2023, 12, 1 + i), (ushort)(i + 1));

    }

    public static void MakeWideGamut(string path)
    {
        var dir = Path.Combine(Environment.SystemDirectory, @"spool\drivers\color");
        var icc = Directory.EnumerateFiles(dir, "*.ic?", SearchOption.AllDirectories).FirstOrDefault(f => f.Contains("Adobe", StringComparison.OrdinalIgnoreCase))
            ?? Directory.EnumerateFiles(dir, "{*.icm").FirstOrDefault();
        if (icc != null)
        {
            var g = new DrawingVisual();
            using (var dc = g.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(150, 100, 60)), null, new Rect(0, 0, 400, 300));
            var b = new RenderTargetBitmap(400, 300, 96, 96, PixelFormats.Pbgra32);
            b.Render(g);
            Jpeg(new FormatConvertedBitmap(b, PixelFormats.Bgr24, null, 0), path, null, 1, new ColorContext(new Uri(icc)), false);
        }
    }

    /// <summary>実写に近い、細かい模様で埋まった写真。</summary>
    public static void MakeNoise(string path, int w, int h)
    {
        var r = new Random(5);
        var b = new FormatConvertedBitmap(Scene(w, h, 12), PixelFormats.Bgr24, null, 0);
        var px = new byte[w * h * 3];
        b.CopyPixels(px, w * 3, 0);
        for (int i = 0; i < px.Length; i++) px[i] = (byte)Math.Clamp(px[i] + r.Next(-28, 28), 0, 255);
        Jpeg(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, px, w * 3), path, null, 1, null, false);
    }

    public static void MakeMany(string root, int n)
    {
        var src = Enumerable.Range(0, 40).Select(i =>
        {
            var f = Path.Combine(root, "tmp" + i + ".jpg");
            Jpeg(i % 4 == 0 ? Scene(400, 600, i) : Scene(600, 400, i), f, new DateTime(2020, 1, 1).AddDays(i * 41));
            var b = File.ReadAllBytes(f);
            File.Delete(f);
            return b;
        }).ToArray();
        for (int i = 0; i < n; i++)
        {
            var dir = Path.Combine(root, $"{2015 + i / 2000}", $"イベント{i / 100 % 20:00}", "現像");
            if (i % 100 == 0) Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, $"IMG_{i:00000}.jpg"), src[i % 40]);
        }
    }
}
