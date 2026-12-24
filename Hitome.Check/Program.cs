// 動作確認用。テスト写真を作り、画面外に実物のウィンドウを開いて操作し、結果と画面画像を出力する。
//   Hitome.Check <作業フォルダ> samples|decode|browse|large
// samples を先に1回実行しておけば、残りは同時に実行できる。
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Hitome;

static class Program
{
    static int _fail;
    static string _work = "";
    static void Check(string name, bool ok, object? info = null)
    {
        Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {name}{(info == null ? "" : "  [" + info + "]")}");
        if (!ok) _fail++;
    }

    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        _work = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(_work);
        var part = args[1];
        var photos = Path.Combine(_work, "写真");
        var many = Path.Combine(_work, "many");
        if (part == "samples")
        {
            if (!Directory.Exists(photos)) Samples.Make(photos);
            if (!Directory.Exists(many)) Samples.MakeMany(many, 20000);
            Samples.MakeWideGamut(Path.Combine(photos, "テスト", "wide_gamut.jpg"));
            return 0;
        }
        var data = Path.Combine(_work, "data-" + part);
        if (Directory.Exists(data)) Directory.Delete(data, true);
        Environment.SetEnvironmentVariable("HITOME_DATA", data);
        Console.WriteLine("Runtime " + Environment.Version);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Hitome;component/Theme.xaml", UriKind.Relative) });
        app.DispatcherUnhandledException += (_, e) => { Check("例外なし", false, e.Exception); e.Handled = true; };

        if (part == "decode") Decoding(photos);
        else if (part == "browse") Browse(photos);
        else Large(many);
        Console.WriteLine(_fail == 0 ? "すべて成功" : $"{_fail}件失敗");
        return _fail;
    }

    static MainWindow Open()
    {
        var w = new MainWindow { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, Width = 1360, Height = 860 };
        w.Show();
        return w;
    }

    static bool Until(Func<bool> f, int ms = 30000)
    {
        var sw = Stopwatch.StartNew();
        while (!f())
        {
            if (sw.ElapsedMilliseconds > ms) return false;
            Pump(15);
        }
        return true;
    }
    static void Pump(int ms)
    {
        var fr = new DispatcherFrame();
        var t = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Background, (_, _) => fr.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(fr);
        t.Stop();
    }
    static void Shot(MainWindow w, string name)
    {
        w.UpdateLayout();
        Pump(400);
        var c = (FrameworkElement)w.Content;
        var r = new RenderTargetBitmap((int)(c.ActualWidth * 1.5), (int)(c.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen()) dc.DrawRectangle(w.Background, null, new Rect(0, 0, c.ActualWidth, c.ActualHeight));
        r.Render(bg); r.Render(c);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(r));
        using var fs = File.Create(Path.Combine(_work, name + ".png"));
        e.Save(fs);
    }
    static void Key(MainWindow w, Key k) => w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, k) { RoutedEvent = UIElement.PreviewKeyDownEvent });

    static Color At(BitmapSource b, double fx, double fy)
    {
        var c = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0);
        var px = new byte[4];
        c.CopyPixels(new Int32Rect((int)(fx * b.PixelWidth), (int)(fy * b.PixelHeight), 1, 1), px, 4, 0);
        return Color.FromRgb(px[2], px[1], px[0]);
    }

    static Photo P(string path)
    {
        var f = new FileInfo(path);
        return Imaging.ReadMeta(new Photo(path, f.Length, f.LastWriteTimeUtc.Ticks, false));
    }

    static void Decoding(string root)
    {
        Console.WriteLine("-- 読み込み");
        var o = Path.Combine(root, "テスト", "回転");
        for (int i = 1; i <= 8; i++)
        {
            // どの向きの値でも、正しく直せば左上が赤・右上が緑・左下が青になるよう作ってある
            var p = P(Path.Combine(o, $"orient{i}.jpg"));
            foreach (var box in new[] { 0, 200 })
            {
                var b = Imaging.Load(p, box, box);
                Color tl = At(b, .1, .1), tr = At(b, .9, .1), bl = At(b, .1, .9);
                Check($"回転 {i} ({(box == 0 ? "原寸" : "縮小")})", p.W == 600 && p.H == 400 && b.PixelWidth == (box == 0 ? 600 : 200)
                    && tl.R > 200 && tl.G < 60 && tr.G > 100 && tr.R < 60 && bl.B > 200 && bl.R < 60, $"{b.PixelWidth}x{b.PixelHeight}");
            }
        }
        var d = P(Path.Combine(root, "2024", "05_京都", "現像", "DSC_0001.jpg"));
        Check("撮影日時", d.Date == new DateTime(2024, 5, 3, 8, 0, 0), d.Date);
        var bad = P(Path.Combine(root, "テスト", "broken.jpg"));
        Check("破損ファイルを判別", bad is { HasMeta: true, W: 0 });
        var icc = Path.Combine(root, "テスト", "wide_gamut.jpg");
        if (File.Exists(icc))
        {
            var with = At(Imaging.Load(P(icc), 0, 0), .5, .5);
            var thumb = At(Imaging.Load(P(icc), 100, 100), .5, .5);
            var raw = At(Imaging.Decode(icc, 0, 0, BitmapCreateOptions.IgnoreColorProfile), .5, .5);
            Check("カラープロファイルを反映", with != raw && Math.Abs(with.R - thumb.R) < 6 && Math.Abs(with.G - thumb.G) < 6, $"変換前 {raw} → 変換後 {with} / 縮小 {thumb}");
        }
        else Console.WriteLine("SKIP カラープロファイル (ICCファイルなし)");
        var big = P(Path.Combine(root, "2024", "05_京都", "現像", "DSC_0001.jpg"));
        var sw = Stopwatch.StartNew(); for (int i = 0; i < 5; i++) Imaging.Load(big, 640, 640);
        Console.WriteLine($"     24MP JPEG サムネイル生成 {sw.ElapsedMilliseconds / 5}ms");
        sw.Restart(); for (int i = 0; i < 5; i++) Imaging.Load(big, 2880, 1800);
        Console.WriteLine($"     24MP JPEG 画面サイズ {sw.ElapsedMilliseconds / 5}ms");
        sw.Restart(); for (int i = 0; i < 3; i++) Imaging.Load(big, 0, 0);
        Console.WriteLine($"     24MP JPEG 原寸 {sw.ElapsedMilliseconds / 3}ms");
    }

    static void Browse(string root)
    {
        Console.WriteLine("-- 一覧と1枚表示");
        int expected = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Count(f => Imaging.IsPhoto(f));
        var w = Open();
        Pump(200);
        Shot(w, "0-empty");
        w.AddRoots([root]);
        Check("走査完了", Until(() => !w.Busy, 90000));
        Check("サブフォルダ込みの枚数", w.LibraryCount == expected && w.Photos.Items.Count == expected, $"{w.LibraryCount} / {expected}");
        Check("RAWや他のファイルは出さない", w.Photos.Items.All(p => !p.Name.EndsWith(".NEF") && !p.Name.EndsWith(".xmp")));
        var t = w.Photos.Items.Select(p => p.Taken).ToArray();
        Check("新しい順", t.SequenceEqual(t.OrderDescending()));
        Shot(w, "1-month");

        w.SetView(SortMode.Oldest, GroupMode.Folder);
        Shot(w, "2-folder");
        w.SetView(SortMode.Name, GroupMode.None);
        var names = w.Photos.Items.Where(p => p.Name.StartsWith("DSC_")).Select(p => p.Name).ToArray();
        Check("ファイル名順", names.SequenceEqual(names.Order(Folders.Natural)));
        w.SetView(SortMode.Newest, GroupMode.Month);

        w.Search.Text = "京都 現像";
        Pump(500);
        Check("絞り込み", w.Photos.Items.Count > 0 && w.Photos.Items.All(p => p.Path.Contains("京都") && p.Path.Contains("現像")), w.Photos.Items.Count);
        w.Search.Text = "";
        Pump(500);
        var kyoto = Path.Combine(root, "2024", "05_京都");
        w.GoToFolder(kyoto);
        Check("フォルダ選択は配下も含む", w.Photos.Items.Count == Directory.EnumerateFiles(kyoto, "*", SearchOption.AllDirectories).Count(f => Imaging.IsPhoto(f)), w.Photos.Items.Count);
        Shot(w, "3-selected-folder");
        w.FolderList.SelectedIndex = 0;
        Pump(100);

        // 一覧のキー操作
        Key(w, System.Windows.Input.Key.Right); Key(w, System.Windows.Input.Key.Right); Key(w, System.Windows.Input.Key.Down);
        Check("矢印キーで選択", w.Photos.Current > 1, w.Photos.Current);
        Key(w, System.Windows.Input.Key.Enter);
        Check("Enterで開く", w.ViewerOpen);
        int at = w.Photos.Current;
        Check("画面サイズで表示", Until(() => w.View.ScreenReady));
        Shot(w, "4-viewer");
        Pump(600); // 先読み待ち
        var sw = Stopwatch.StartNew();
        Key(w, System.Windows.Input.Key.Right);
        Until(() => w.View.ScreenReady);
        Check("次の写真 (先読み済み)", w.Photos.Current == at + 1 && sw.ElapsedMilliseconds < 100, sw.ElapsedMilliseconds + "ms");
        w.OpenViewer(w.Photos.IndexOf(Path.Combine(kyoto, "現像", "DSC_0003.jpg")));
        Until(() => w.View.ScreenReady);
        w.View.ZoomTo(1);
        Check("拡大すると原寸を読む", Until(() => w.View.FullReady) && w.View.Shown!.PixelWidth == 6000, w.View.Shown!.PixelWidth);
        w.ToggleInfo();
        Pump(500);
        Shot(w, "5-zoom-info");
        w.ToggleInfo();
        w.OpenViewer(w.Photos.IndexOf(Path.Combine(root, "テスト", "broken.jpg")));
        Check("破損ファイルでも止まらない", Until(() => w.View.Error != null), w.View.Error?.Split('\n')[0]);

        // 閲覧中に書き出しが増えても、見ている写真は変わらない
        w.OpenViewer(w.Photos.IndexOf(Path.Combine(kyoto, "現像", "DSC_0003.jpg")));
        var added = Path.Combine(kyoto, "現像", "新規", "NEW_0001.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(added)!);
        File.Copy(Path.Combine(kyoto, "現像", "DSC_0002.jpg"), added);
        Check("追加を自動反映", Until(() => w.LibraryCount == expected + 1, 15000));
        Check("閲覧中の写真を維持", w.ViewName.Text == "DSC_0003.jpg" && w.Photos.Items[w.Photos.Current].Name == "DSC_0003.jpg");
        double before = w.ActualWidth;
        Key(w, System.Windows.Input.Key.F11);
        Pump(400);
        Check("全画面", w.WindowStyle == WindowStyle.None && w.ActualWidth >= SystemParameters.PrimaryScreenWidth && w.ActualHeight >= SystemParameters.PrimaryScreenHeight, $"{w.ActualWidth}x{w.ActualHeight}");
        Key(w, System.Windows.Input.Key.Escape);
        Pump(200);
        Check("Escで全画面を解除", w.ViewerOpen && w.WindowStyle != WindowStyle.None && Math.Abs(w.ActualWidth - before) < 2);
        Key(w, System.Windows.Input.Key.Escape);
        Check("Escで一覧へ", !w.ViewerOpen);
        File.Delete(added);
        Check("削除を自動反映", Until(() => w.LibraryCount == expected, 15000));
        Until(() => !w.Busy);
        w.Close();

        // 再起動
        sw.Restart();
        w = Open();
        Check("再起動後すぐ表示", Until(() => w.LibraryCount == expected, 5000), sw.ElapsedMilliseconds + "ms");
        Until(() => !w.Busy);
        w.Close();
    }

    static void Large(string root)
    {
        Console.WriteLine("-- 2万枚");
        var w = Open();
        var sw = Stopwatch.StartNew();
        w.AddRoots([root]);
        Until(() => w.LibraryCount >= 20000, 60000);
        Console.WriteLine($"     一覧に出るまで {sw.ElapsedMilliseconds}ms");
        Check("索引とサムネイル作成", Until(() => !w.Busy, 400000), $"{sw.Elapsed.TotalSeconds:0.0}秒");
        w.Close();
        Pump(200);

        w = null!;
        sw.Restart();
        w = Open();
        Until(() => w.LibraryCount >= 20000);
        Console.WriteLine($"     2回目の起動で一覧が出るまで {sw.ElapsedMilliseconds}ms");
        Until(() => !w.Busy);
        foreach (var (s, g) in new[] { (SortMode.Newest, GroupMode.Day), (SortMode.Name, GroupMode.Folder) })
        {
            sw.Restart(); w.SetView(s, g); w.UpdateLayout();
            Check($"並べ替え {s}/{g}", sw.ElapsedMilliseconds < 1000, sw.ElapsedMilliseconds + "ms");
        }
        sw.Restart(); w.Photos.RowHeight = 120; w.UpdateLayout();
        Check("サイズ変更", sw.ElapsedMilliseconds < 200, sw.ElapsedMilliseconds + "ms");

        // 描画1回あたりの時間
        double worst = 0, sum = 0; int n = 200;
        for (int i = 0; i < n; i++)
        {
            sw.Restart();
            w.Photos.ScrollTo(w.Photos.MaxOffset * i / n, false);
            w.UpdateLayout();
            double ms = sw.Elapsed.TotalMilliseconds;
            sum += ms; if (i > 0) worst = Math.Max(worst, ms);
        }
        Check("スクロール1回の描画処理", sum / n < 8, $"平均 {sum / n:0.0}ms 最大 {worst:0.0}ms");
        Pump(1500);
        Shot(w, "6-large");
        GC.Collect(); GC.WaitForPendingFinalizers();
        Console.WriteLine($"     メモリ {Process.GetCurrentProcess().PrivateMemorySize64 >> 20}MB (テスト全体)");
        w.Close();
    }
}
