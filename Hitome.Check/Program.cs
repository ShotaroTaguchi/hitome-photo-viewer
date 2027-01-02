// 動作確認用。テスト写真を作り、画面に出ない場所に実物のウィンドウを開いて操作し、結果と画面画像を出力する。
//   Hitome.Check <作業フォルダ> samples|decode|browse|large
//   Hitome.Check <作業フォルダ> shots <写真フォルダ> <出力先> [1枚表示にするファイル名]  READMEの画像を撮る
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
        if (part == "reveal") { MainWindow.RevealFile(args[2]); Thread.Sleep(4000); return 0; }
        if (part == "samples")
        {
            if (!Directory.Exists(photos)) Samples.Make(photos);
            if (!Directory.Exists(many)) Samples.MakeMany(many, 20000);
            Samples.MakeWideGamut(Path.Combine(photos, "テスト", "wide_gamut.jpg"));
            return 0;
        }
        // 裏のデスクトップでは描画の間隔が乱れるので、動きの途中を測る2つだけは、ふだんのデスクトップの画面外で動かす
        if (part is not ("zoom" or "safe") && Hidden.Run(args) is { } code) return code;
        var data = Path.Combine(_work, "data-" + part);
        if (Directory.Exists(data)) Directory.Delete(data, true);
        Environment.SetEnvironmentVariable("HITOME_DATA", data);
        Console.WriteLine("Runtime " + Environment.Version);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Hitome;component/Theme.xaml", UriKind.Relative) });
        app.DispatcherUnhandledException += (_, e) => { Check("例外なし", false, e.Exception); e.Handled = true; };

        if (part == "shots") Shots(args[2], args[3], args.ElementAtOrDefault(4));
        else if (part == "decode") Decoding(photos);
        else if (part == "browse") Browse(photos);
        else if (part == "zoom") Zoom(photos);
        else if (part == "keep") KeepZoom(args[0]);
        else if (part == "look") Look(photos);
        else if (part == "full") Full(photos);
        else if (part == "wall") WallMenu(photos);
        else if (part == "side") SideTab(photos);
        else if (part == "order") Order(photos);
        else if (part == "rename") Rename(photos);
        else if (part == "pins") Pins(photos);
        else if (part == "wheel") Wheel(photos);
        else if (part == "fast") Fast(args[0]);
        else if (part == "checks") Checks(photos);
        else if (part == "trash") Trash(photos);
        else if (part == "pick") Pick(photos);
        else if (part == "edge") Edge(photos);
        else if (part == "view") ViewFull(photos);
        else if (part == "input") Input(photos);
        else if (part == "safe") Safe(photos);
        else if (part == "update") Update(photos);
        else if (part == "unread") Unread(photos);
        else if (part == "same") Same(photos);
        else Large(many);
        Console.WriteLine(_fail == 0 ? "すべて成功" : $"{_fail}件失敗");
        return _fail;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int f);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr m, int[] info);
    /// <summary>窓が、いまあるモニターの全面をぴったり覆っているか。</summary>
    static bool FillsScreen(MainWindow w)
    {
        var info = new int[10]; info[0] = 40;
        GetMonitorInfo(MonitorFromWindow(new System.Windows.Interop.WindowInteropHelper(w).Handle, 2), info);
        double d = VisualTreeHelper.GetDpi(w).DpiScaleX;
        return w.FullOn && Math.Abs(w.ActualWidth * d - (info[3] - info[1])) < 1.5 && Math.Abs(w.ActualHeight * d - (info[4] - info[2])) < 1.5;
    }

    static MainWindow Open()
    {
        FullScreen.TestOffscreen = true;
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
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] state);
    static void Key(MainWindow w, Key k) => w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, k) { RoutedEvent = UIElement.PreviewKeyDownEvent });

    static string ExifText(MainWindow w) => string.Join(" | ", w.ExifMain.Children.Cast<TextBlock>().Concat(w.ExifGear.Children.Cast<TextBlock>())
        .Select(t => new System.Windows.Documents.TextRange(t.ContentStart, t.ContentEnd).Text));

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
        w.ShowOnly(kyoto);
        Check("「このフォルダだけ表示」は配下も含む", w.Photos.Items.Count == Directory.EnumerateFiles(kyoto, "*", SearchOption.AllDirectories).Count(f => Imaging.IsPhoto(f)), w.Photos.Items.Count);
        Shot(w, "3-selected-folder");
        w.RestoreChecks();
        Pump(100);

        // フォルダの表示可否
        FolderRow Row(string p) => w.FolderList.Items.Cast<FolderRow>().First(r => r.Path == p);
        var y2024 = Path.Combine(root, "2024");
        w.SetFolderVisible(Row(kyoto), false);
        Check("チェックを外すと非表示", w.Photos.Items.Count == expected - 18 && w.Photos.Items.All(p => !p.Path.Contains("京都")) && Row(kyoto).Check == false && Row(y2024).Check == null);
        Shot(w, "7-folder-check");
        w.SetFolderVisible((FolderRow)w.FolderList.Items[0]!, false);
        w.SetFolderVisible(Row(kyoto), true);
        Check("親を外して子だけ表示", w.Photos.Items.Count == 18 && w.Photos.Items.All(p => p.Path.Contains("京都")));
        Check("設定を保存", Settings.Load().FolderRules.Count == 2);
        w.SetFolderVisible((FolderRow)w.FolderList.Items[0]!, true);
        Check("すべて表示に戻す", w.Photos.Items.Count == expected && Settings.Load().FolderRules.Count == 0);

        // タイル
        w.ToggleTile();
        Shot(w, "8-tile");
        w.Sidebar_Click(null, null);
        Key(w, System.Windows.Input.Key.F11);
        Pump(300);
        Check("全画面タイルは写真だけ", FillsScreen(w) && w.Photos.ActualWidth == w.ActualWidth && w.Photos.ActualHeight == w.ActualHeight);
        w.Sidebar_Click(null, null);
        w.OpenViewer(3);
        Key(w, System.Windows.Input.Key.Escape);
        Check("1枚表示からタイルの全画面へ戻る", !w.ViewerOpen && w.FullOn);
        w.Photos.RowHeight = 420;
        Pump(800);
        var bigPhoto = w.Photos.Items.First(p => p.W == 6000);
        double cellPx = w.Photos.ActualWidth / Math.Round(w.Photos.ActualWidth / 420) * VisualTreeHelper.GetDpi(w).DpiScaleX;
        int px = 0, want = cellPx > 470 ? 1400 : 640;
        for (int i = 0; i < 50 && px != want; i++) { px = w.Photos.Loader!.Get(bigPhoto, ThumbSize.Large)?.PixelWidth ?? 0; if (px != want) Pump(100); } // ほかの確認と同時に動かすと、読み込みに時間がかかる
        Check("タイルの大きさに見合う解像度", px == want, $"枠 {cellPx:0}px / 画像 {px}px");
        Check("高精細版の読み込み", new ThumbStore().Load(bigPhoto, ThumbSize.Large).PixelWidth == 1400);
        w.Photos.RowHeight = 200;
        Key(w, System.Windows.Input.Key.Escape);
        Check("Escで元の画面へ", !w.FullOn && !w.TopBar.IsVisible && Grid.GetRow(w.TopBar) == 1);
        w.ToggleTile();

        // 一覧のキー操作
        Pump(300);
        Key(w, System.Windows.Input.Key.Right); Key(w, System.Windows.Input.Key.Right); Key(w, System.Windows.Input.Key.Down);
        Check("矢印キーで選択", w.Photos.Current > 1, w.Photos.Current);
        int picked = w.Photos.Current;
        for (int i = 0; i < 12; i++) Key(w, System.Windows.Input.Key.Down);
        double landed = w.Photos.Offset;
        Pump(300);
        Check("一覧の矢印キーも流れずに移る", landed > 0 && Math.Abs(w.Photos.Offset - landed) < 0.01, $"{landed} → {w.Photos.Offset} / 最大 {w.Photos.MaxOffset}");
        w.Photos.Current = picked; w.Photos.EnsureVisible(picked, false);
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
        Until(() => w.ExifBox.IsVisible, 3000);
        Check("Exifを重ねて表示", w.ExifBox.IsVisible && ExifText(w) == "35\u2009mm | f/2.8 | 1/250\u2009s | ISO 400 | Sony α7 III | 35mm F1.4 DG DN | Art 021", ExifText(w));
        Shot(w, "9-exif");
        Key(w, System.Windows.Input.Key.E);
        Check("Eキーで隠す", !w.ExifBox.IsVisible);
        Key(w, System.Windows.Input.Key.I);
        Check("Iキーは情報パネルだけ", w.Info.IsVisible && !w.ExifBox.IsVisible);
        Key(w, System.Windows.Input.Key.I);
        Key(w, System.Windows.Input.Key.E);
        // 枠の大きさが変わったら、読み直しを待たずにその場で合わせる
        bool DrawnToFit()
        {
            w.UpdateLayout();
            var image = VisualTreeHelper.GetDrawing(w.View)?.Children.OfType<ImageDrawing>().FirstOrDefault();
            if (image == null) return false;
            Rect a = image.Rect, b = w.View.VisibleRect;
            return Math.Abs(a.X - b.X) < 1.5 && Math.Abs(a.Y - b.Y) < 1.5 && Math.Abs(a.Width - b.Width) < 1.5 && Math.Abs(a.Height - b.Height) < 1.5;
        }
        Until(() => w.View.ScreenReady); Pump(300);
        bool still = DrawnToFit();
        w.ToggleInfo(); bool opened = DrawnToFit(); Pump(500);
        w.ToggleInfo(); bool closed = DrawnToFit(); Pump(500);
        w.Width -= 200; bool narrowed = DrawnToFit(); Pump(500);
        w.Width += 200; DrawnToFit(); Pump(500);
        Check("情報パネルや窓の大きさを変えても、写真が跳ねない", still && opened && closed && narrowed, $"そのまま {still} / 開く {opened} / 閉じる {closed} / 窓 {narrowed}");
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
        Shot(w, "11-full");
        Check("全画面", FillsScreen(w), $"{w.ActualWidth}x{w.ActualHeight}");
        Key(w, System.Windows.Input.Key.Escape);
        Pump(200);
        Check("Escで全画面を解除", w.ViewerOpen && !w.FullOn && Math.Abs(w.ActualWidth - before) < 2);
        Key(w, System.Windows.Input.Key.Escape);
        Check("Escで一覧へ", !w.ViewerOpen);
        Shot(w, "10-back");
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

    /// <summary>拡大の動きの滑らかさ。画面に出ていないと描画の待ちが起きないので、短時間だけ実際に表示する。</summary>
    /// <summary>大きさ・線の太さ・配色。</summary>
    static void Look(string root)
    {
        Console.WriteLine("-- 見た目");
        var w = Open();
        w.AddRoots([root]);
        Until(() => !w.Busy, 60000);
        w.SetTheme(ThemeChoice.Light);
        Pump(600);
        Shot(w, "20-light");
        w.ToggleTile();
        w.Photos.ScrollTo(w.Photos.MaxOffset * 0.4, false);
        w.SetGap(12);
        Shot(w, "21-light-tile");
        w.SetGap(0);
        Check("線なし", w.GapLabel.Text == "なし");
        w.SetGap(7); w.ToggleTile();
        bool same = w.Photos.LineWidth == 7 && w.GapLabel.Text == "7 px"; w.SetGap(2); w.ToggleTile();
        Check("線の太さは、通常の並びとタイルで共通", same && w.Photos.LineWidth == 2 && w.GapLabel.Text == "2 px", w.GapLabel.Text);

        // 大きさを上げ切って戻しても、見ている写真が変わらない
        Point mid = new(w.Photos.ActualWidth * 0.45, w.Photos.ActualHeight * 0.5);
        double from = w.Photos.Offset;
        while (w.Photos.HitTest(mid) < 0) mid.Y += 5;
        int seen = w.Photos.HitTest(mid);
        var steps = new List<string>();
        int under = -1;
        for (int i = 0; i < 20 && !w.ViewerOpen; i++) { under = w.Photos.HitTest(mid); w.StepSize(1, mid); steps.Add(w.ViewerOpen ? "1枚表示" : w.Photos.SizeText); }
        Check("最大からさらに上げると、指している写真の1枚表示になる", w.ViewerOpen && under >= 0 && w.Photos.Current == under && steps[^2] == "横に2枚", string.Join(" → ", steps));
        Until(() => w.View.ScreenReady); Pump(200);
        Check("クリックで開いたときと同じ全体表示", w.View.IsFit);
        Shot(w, "22-light-one");
        Key(w, System.Windows.Input.Key.Right);
        Check("矢印キーで次の写真", w.Photos.Current == under + 1);
        Key(w, System.Windows.Input.Key.Left);
        w.CloseViewer();
        Check("閉じると横に2枚の一覧", w.Photos.SizeText == "横に2枚" && w.Photos.HitTest(mid) == under);
        Check("つまみも右端", w.SizeSlider.Maximum - w.SizeSlider.Value < 1e-6);
        Pump(1500);
        var p = w.Photos.Items[seen];
        double cover = w.Photos.ActualWidth / 2 * VisualTreeHelper.GetDpi(w).DpiScaleX;
        var got = Enum.GetValues<ThumbSize>().Select(z => w.Photos.Loader!.Get(p, z)).Where(b => b != null).Max(b => Math.Min(b!.PixelWidth, b.PixelHeight));
        Check("横2枚の解像度", got >= Math.Min(Math.Min(p.W, p.H), cover) * 0.98, $"枠 {cover:0}px / 画像の短辺 {got}px / 元 {p.W}x{p.H}");
        for (int i = 0; i < steps.Count - 1; i++) w.StepSize(-1, mid);
        Check("元の大きさで同じ写真のまま", w.Photos.HitTest(mid) == seen, $"{from:0} → {w.Photos.Offset:0} ({w.Photos.SizeText})");

        w.ToggleTile();
        w.SizeSlider.Value = w.SizeSlider.Maximum;
        w.Photos.ScrollTo(0, false); w.UpdateLayout();
        Shot(w, "23-light-one-row");
        Point first = new(w.Photos.ActualWidth * 0.3, w.Photos.ActualHeight * 0.4);
        w.StepSize(1, first);
        Check("通常の並びでも1枚表示になる", w.ViewerOpen);
        w.CloseViewer();
        w.Width = 1000; w.UpdateLayout(); Pump(100);
        Check("窓を狭めても上限に収まる", w.SizeSlider.Value <= w.SizeSlider.Maximum && !w.ViewerOpen);
        w.Width = 1360;
        w.SizeSlider.Value = Math.Log(200);
        w.OpenViewer(w.Photos.Items.ToList().FindIndex(x => x.Name == "DSC_0003.jpg"));
        Until(() => w.View.ScreenReady);
        w.ToggleInfo();
        Shot(w, "24-light-view");
        w.SetTheme(ThemeChoice.Dark);
        w.ToggleInfo();
        Shot(w, "25-dark-view");
        w.CloseViewer();
        w.Photos.ScrollTo(300, false);
        Shot(w, "26-dark");
        w.OpenLook(System.Windows.Controls.Primitives.PlacementMode.Bottom);
        Pump(400);
        var c = (FrameworkElement)w.Look.Child;
        var r = new RenderTargetBitmap((int)(c.ActualWidth * 2), (int)(c.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        r.Render(c);
        var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(r));
        using (var fs = File.Create(Path.Combine(_work, "27-panel.png"))) e.Save(fs);
        w.Look.IsOpen = false;
        w.SetTheme(ThemeChoice.Light);
        w.Close();
        Check("設定を保存", Settings.Load() is { Theme: ThemeChoice.Light, Gap: 2 });
    }

    /// <summary>マウスがそこへ動いたものとして扱う。</summary>
    static void MoveMouse(MainWindow w, double x, double y) { w.TestPointer = new(x, y); w.PointerMoved(new(x, y), false); }

    /// <summary>マウス移動の入力を、WPFの入力処理から流す。その位置で一番手前にある窓にしか届かないので、ほかの確認と同時には使えない。</summary>
    static void SendMouse(MainWindow w, double x, double y, int button = 0, int wheel = 0)
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var asm = typeof(InputManager).Assembly;
        double d = VisualTreeHelper.GetDpi(w).DpiScaleX;
        var act = Enum.ToObject(asm.GetType("System.Windows.Input.RawMouseActions")!, 0x10 | 0x2 | button); // AbsoluteMove | Activate
        var report = asm.GetType("System.Windows.Input.RawMouseInputReport")!.GetConstructors(all)[0]
            .Invoke([InputMode.Foreground, Environment.TickCount, PresentationSource.FromVisual(w)!, act, (int)(x * d), (int)(y * d), wheel, IntPtr.Zero]);
        var e = (InputEventArgs)asm.GetType("System.Windows.Input.InputReportEventArgs")!.GetConstructors(all)[0].Invoke([Mouse.PrimaryDevice, report]);
        e.RoutedEvent = (RoutedEvent)typeof(InputManager).GetField("PreviewInputReportEvent", all)!.GetValue(null)!;
        w.TestPointer = new(x, y); // 実際のカーソルがどこにあっても、ここにいるものとして扱う
        InputManager.Current.ProcessInput(e);
    }

    /// <summary>マウスの入力が、端の処理まで実際に届くか。</summary>
    static void Input(string root)
    {
        Console.WriteLine("-- マウス入力の経路");
        var w = Open();
        w.AddRoots([root]);
        Until(() => !w.Busy, 60000);
        w.ToggleTile(); w.Sidebar_Click(null, null); w.ToggleFull(); Pump(400);
        SendMouse(w, 600, 400); Pump(50);
        SendMouse(w, 600, 0); Pump(50);
        Check("上端の入力でメニューが出る", w.BarShown);
        SendMouse(w, 600, 400); Pump(900);
        SendMouse(w, 2, 400); Pump(400);
        Check("左端の入力でフォルダ一覧が出る", w.SideShown && !w.BarShown);
        w.Close();
    }

    /// <summary>ホイールの向きと役割が、一覧と1枚表示で同じ。ホイールだけなら移動、Ctrlを押しながらなら大きさ。</summary>
    static void Wheel(string root)
    {
        Console.WriteLine("-- ホイール");
        var w = Open();
        w.AddRoots([root]);
        Until(() => w.LibraryCount > 0 && !w.Busy, 60000);
        void Ctrl(bool on) { var k = new byte[256]; if (on) k[0x11] = k[0xA2] = 0x80; SetKeyboardState(k); }
        void Roll(double x, double y, int delta, bool ctrl = false, int wait = 60) { SendMouse(w, x, y); Ctrl(ctrl); SendMouse(w, x, y, 0x10000, delta); Ctrl(false); if (wait > 0) Pump(wait); }
        int At() => w.Photos.Current;
        SendMouse(w, 700, 400); Pump(100);
        Roll(700, 400, -120); Pump(500);
        Check("一覧: 下へ回すとスクロール", w.Photos.Offset > 0 && !w.ViewerOpen, $"{w.Photos.Offset:0}");

        w.OpenViewer(5); Until(() => w.View.ScreenReady); Pump(300);
        Check("最初の案内が、一番狭い窓にも収まる", w.ToastBox.ActualWidth <= w.MinWidth - 16, $"{w.ToastBox.ActualWidth:0} / {w.MinWidth:0}");
        Shot(w, "98-wheel-hint");
        Roll(600, 400, -120); int down = At(); Roll(600, 400, 120); int up = At();
        Check("1枚表示: 下で次、上で前", down == 6 && up == 5 && w.View.IsFit, $"{down} {up}");
        Roll(600, 400, -360);
        Check("まとめて届いた分は、その段数だけ進む", At() == 8, $"{At()}");
        w.OpenViewer(5); Pump(100);
        Roll(600, 400, -40); Roll(600, 400, -40); int part = At(); Roll(600, 400, -40);
        Check("細かく届くときは、1段分たまったら1枚", part == 5 && At() == 6, $"{part} {At()}");
        Roll(600, 400, -80); Roll(600, 400, 80); Roll(600, 400, 40);
        Check("向きを変えたら、数え直す", At() == 5, $"{At()}");

        w.OpenViewer(5); Until(() => w.View.ScreenReady);
        Roll(600, 400, 120, true); Pump(500); Until(() => w.View.FullReady);
        double zoom = w.View.ZoomPercent;
        Check("Ctrlを押しながら上で拡大。写真は変わらない", !w.View.IsFit && At() == 5 && w.ViewerOpen, $"{zoom:0}%");
        Roll(600, 400, -120); Until(() => w.View.ScreenReady); Pump(400);
        Check("拡大中もホイールだけで次へ。拡大したまま", At() == 6 && !w.View.IsFit, $"{At()} {w.View.ZoomPercent:0}%");
        var steps = new List<double> { w.View.ZoomPercent }; // 写真の寸法が違うと、全体表示までの段数も違う
        while (!w.View.IsFit && steps.Count < 12) { Roll(600, 400, -120, true); Pump(400); steps.Add(w.View.ZoomPercent); }
        bool fit = w.View.IsFit && w.ViewerOpen && At() == 6 && steps.Zip(steps.Skip(1)).All(x => x.Second < x.First);
        Pump(300); Roll(600, 400, -120, true); Pump(300);
        Check("Ctrlを押しながら下で縮小、全体表示からは一覧へ戻る", fit && !w.ViewerOpen, string.Join(" → ", steps.Select(x => $"{x:0}%")));

        // 端で止まる
        w.OpenViewer(0); Until(() => w.View.ScreenReady); Roll(600, 400, 240); int first = At();
        int last = w.Photos.Items.Count - 1; w.OpenViewer(last - 1); Until(() => w.View.ScreenReady); Roll(600, 400, -600); int end = At(); Roll(600, 400, -120);
        Check("最初と最後で止まる", first == 0 && end == last && At() == last && w.ViewerOpen, $"{first} {end} {At()} / {last}");

        // 写真以外の上
        w.OpenViewer(5); Until(() => w.View.ScreenReady); w.UpdateLayout();
        double right = w.View.ActualWidth - 30; SendMouse(w, right, w.View.ActualHeight / 2); Pump(300);
        Roll(w.NextBtn.TranslatePoint(new(20, 32), w).X, w.NextBtn.TranslatePoint(new(20, 32), w).Y, -120);
        Check("矢印の上でも進む", At() == 6, $"{At()}");
        w.ToggleInfo(); Pump(300); w.UpdateLayout();
        Roll(w.Info.TranslatePoint(new(100, 300), w).X, 400, -120);
        Check("情報パネルの上では、写真は変わらない", At() == 6, $"{At()}");
        w.ToggleInfo(); w.Sidebar_Click(null, null); Pump(200); w.UpdateLayout();
        Roll(140, 300, -120);
        Check("フォルダ一覧の上では、写真は変わらない", At() == 6 && w.ViewerOpen, $"{At()}");
        w.Sidebar_Click(null, null);

        // 一覧からCtrl+ホイールで開いた勢いのまま、写真は進まない
        w.CloseViewer(); Pump(300); w.Photos.ScrollTo(0, false); w.UpdateLayout();
        for (int i = 0; i < 40 && !w.ViewerOpen; i++) Roll(600, 400, 120, true, 0);
        bool opened = w.ViewerOpen; int at = At(); Roll(600, 400, -120, wait: 0); Roll(600, 400, -120, wait: 0); bool held = At() == at;
        Pump(400); Roll(600, 400, -120);
        Check("Ctrl+ホイールで開いた直後は進まず、止まってから回すと進む", opened && held && At() == at + 1, $"{opened} {held} {at} {At()}");
        w.Close();
    }

    /// <summary>マウスのボタンを、実際の入力と同じ経路で押して放す。続けて呼ぶと、ダブルクリックになる。</summary>
    static void Tap(MainWindow w, Point p)
    {
        void Hold(bool on) { var k = new byte[256]; if (on) k[1] = 0x80; SetKeyboardState(k); }
        SendMouse(w, p.X, p.Y); Hold(true); SendMouse(w, p.X, p.Y, 0x40); Hold(false); SendMouse(w, p.X, p.Y, 0x80);
    }

    /// <summary>クリックで選び、ダブルクリックで開く。枠がないときの矢印キーは、全体が映っている左上の写真から始める。</summary>
    static void Pick(string root)
    {
        Console.WriteLine("-- 写真を選ぶ");
        var w = Open();
        w.AddRoots([root]);
        Until(() => w.LibraryCount > 0 && !w.Busy, 60000); Pump(300); w.UpdateLayout();
        var g = w.Photos;
        // 画面を細かく調べて、映っている写真と、上下の端で切れている写真を見分ける
        (int[] Seen, int[] Cut) Look()
        {
            var seen = new HashSet<int>(); var cut = new HashSet<int>();
            for (double x = 1; x < g.ActualWidth; x += 6)
            {
                for (double y = 0.6; y < g.ActualHeight; y += 4) seen.Add(g.HitTest(new(x, y)));
                foreach (double y in new[] { 0.6, g.ActualHeight - 0.6 }) cut.Add(g.HitTest(new(x, y)));
            }
            seen.Remove(-1); cut.Remove(-1);
            return ([.. seen.Order()], [.. cut]);
        }
        Point On(int i)
        {
            for (double y = 2; y < g.ActualHeight; y += 8)
                for (double x = 2; x < g.ActualWidth; x += 8)
                    if (g.HitTest(new(x, y)) == i && g.HitTest(new(x + 20, y + 20)) == i) return g.TranslatePoint(new(x + 10, y + 10), w);
            throw new Exception($"{i} が映っていない");
        }

        g.ScrollTo(0, false); w.UpdateLayout();
        Tap(w, On(2)); Pump(100);
        Check("クリックでは選ぶだけで、開かない", g.Current == 2 && g.Ringed == 2 && !w.ViewerOpen && g.Offset == 0, $"{g.Current} {w.ViewerOpen}");
        Shot(w, "100-picked"); Pump(300);
        Tap(w, On(2)); Pump(700); Tap(w, On(2)); Pump(100);
        Check("間を空けた2回のクリックでは開かない", g.Current == 2 && !w.ViewerOpen);
        Pump(700); Tap(w, On(1)); Tap(w, On(4)); Pump(100);
        Check("別の写真を続けて押しても開かず、あとの写真を選ぶ", g.Current == 4 && !w.ViewerOpen, $"{g.Current}");
        Pump(700); var at = On(3); Tap(w, at); Tap(w, at); Pump(50);
        bool opened = w.ViewerOpen && g.Current == 3; Tap(w, at); Until(() => w.View.ScreenReady); Pump(300);
        Check("ダブルクリックで開き、続けて押しても拡大しない", opened && w.ViewerOpen && w.View.IsFit, $"{opened} {w.View.IsFit}");
        w.CloseViewer(); Pump(100);
        Check("戻ると、見ていた写真に枠", g.Ringed == 3);
        Pump(700); Tap(w, On(5)); Key(w, System.Windows.Input.Key.Enter); Pump(100);
        Check("クリックで選んでEnterで開く", w.ViewerOpen && g.Current == 5);
        w.CloseViewer(); Pump(100);
        Key(w, System.Windows.Input.Key.Right);
        Check("枠があるときは、そこから動く", g.Current == 6, $"{g.Current}");

        void First(string name)
        {
            foreach (var k in new[] { System.Windows.Input.Key.Right, System.Windows.Input.Key.Down, System.Windows.Input.Key.Left, System.Windows.Input.Key.Up })
            {
                g.Current = -1; g.ScrollTo(g.MaxOffset * 0.37 + 23, false); w.UpdateLayout();
                double off = g.Offset; var (seen, cut) = Look(); int want = seen.Except(cut).Min();
                Key(w, k); int got = g.Ringed; bool still = g.Offset == off;
                if (k == System.Windows.Input.Key.Right) { Shot(w, "101-first-" + name); Key(w, k); }
                Check($"{name}: {k}で、全体が映っている左上の写真から", got == want && cut.Length > 0 && seen.Min() < want && still && (k != System.Windows.Input.Key.Right || g.Current == want + 1), $"{got} / {want}、映っている先頭 {seen.Min()}");
            }
        }
        First("通常");
        g.Current = -1; g.ScrollTo(0, false); Key(w, System.Windows.Input.Key.Down);
        Check("先頭では、最初の写真から", g.Ringed == 0 && g.Offset == 0);
        w.ToggleTile(); Pump(200); w.UpdateLayout(); First("タイル");

        // 全画面では、前に選んだ写真の枠を隠している
        w.ToggleFull(); Pump(400); g.Current = 1; g.ScrollTo(g.MaxOffset * 0.5 + 11, false); w.UpdateLayout();
        bool hidden = g.Ringed < 0; var (all, edge) = Look(); int from = all.Except(edge).Min();
        Key(w, System.Windows.Input.Key.Left);
        Check("全画面でも、枠が見えていなければ左上から", hidden && g.Ringed == from, $"{hidden} {g.Ringed} / {from}");
        Key(w, System.Windows.Input.Key.Escape); Pump(700);
        int other = all.Except(edge).ElementAt(2); Tap(w, On(other)); Pump(100);
        Check("全画面でも、クリックで枠が付く", g.Ringed == other && !w.ViewerOpen && w.CoverOn);
        w.ToggleFull(); Pump(300); w.ToggleTile(); Pump(200);

        // 1枚も全体が映っていないとき
        w.Height = 480; Pump(300); g.RowHeight = 5000; w.UpdateLayout(); g.Current = -1;
        double to = 0; (int[] Seen, int[] Cut) half = ([], []);
        for (double y = g.MaxOffset * 0.3; y < g.MaxOffset * 0.8; y += 40) { g.ScrollTo(y, false); half = Look(); if (half.Seen.Length > 0 && !half.Seen.Except(half.Cut).Any()) { to = y; break; } }
        Key(w, System.Windows.Input.Key.Right); w.UpdateLayout(); int big = g.Ringed; var after = Look();
        Check("どれも切れているときは、映っている先頭を全体が見える位置へ", to > 0 && half.Seen.Contains(big) && after.Seen.Contains(big) && !after.Cut.Contains(big), $"{to:0} {big} [{string.Join(",", half.Seen)}]");
        w.Close();
    }

    /// <summary>フォルダ一覧の右端をドラッグして、幅を変える。</summary>
    static void Edge(string root)
    {
        Console.WriteLine("-- フォルダ一覧の幅");
        var w = Open();
        w.AddRoots([root]);
        Until(() => w.LibraryCount > 0 && !w.Busy, 60000); w.UpdateLayout();
        const System.Reflection.BindingFlags inner = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        void Hold(bool on) { var k = new byte[256]; if (on) k[1] = 0x80; SetKeyboardState(k); }
        // つかんだまま順に動かし、そのたびの幅を返す。裏のデスクトップでの捕捉は、並び替えの確認と同じやり方
        double[] Drag(params double[] by) => DragOn(w.SideEdge, w.Side, by);
        double[] DragOn(FrameworkElement edge, FrameworkElement pane, params double[] by)
        {
            Pump(550); w.UpdateLayout();
            var source = PresentationSource.FromVisual(w)!;
            var mouse = source.GetType().GetMethod("GetInputProvider", inner)!.Invoke(source, [typeof(MouseDevice)])!;
            var p = edge.TranslatePoint(new(4, pane == w.Side ? 120 : 300), w);
            mouse.GetType().GetField("_active", inner)!.SetValue(mouse, true);
            SendMouse(w, p.X, p.Y); Hold(true); SendMouse(w, p.X, p.Y, 0x40);
            var widths = by.Select(d => { SendMouse(w, p.X + d, p.Y); Pump(60); w.UpdateLayout(); if (pane != w.Side) Shot(w, pane == w.Info ? "111-info-view" : "110-info-list"); return pane.ActualWidth; }).ToArray();
            Hold(false); SendMouse(w, p.X + by[^1], p.Y, 0x80); Pump(60);
            return widths;
        }
        bool Near(double a, double b) => Math.Abs(a - b) < 1.5;
        string Say(double[] x) => string.Join(" → ", x.Select(v => $"{v:0}"));

        double photos = w.Photos.ActualWidth;
        Check("はじめの幅は今までと同じ", w.Side.ActualWidth == 280);
        var a = Drag(20, 40);
        Check("右へ引くと広がり、写真はその分狭くなる", Near(a[0], 300) && Near(a[1], 320) && Near(w.Photos.ActualWidth, photos - 40), Say(a));
        a = Drag(400, 10);
        Check("窓の1/4で止まり、戻すとカーソルに付いてくる", Near(a[0], w.ActualWidth / 4) && Near(a[1], 330), $"{Say(a)} / 窓 {w.ActualWidth:0}");
        a = Drag(-400);
        Check("狭めすぎない", Near(a[0], 200), Say(a));
        Shot(w, "102-side-narrow");
        Drag(400); Shot(w, "103-side-wide");

        w.Width = 900; Pump(300); w.UpdateLayout(); double small = w.Side.ActualWidth;
        w.Width = 1360; Pump(300); w.UpdateLayout();
        Check("窓を狭めるとはじめの幅まで縮み、広げると戻る", Near(small, 280) && Near(w.Side.ActualWidth, 340), $"{small:0} → {w.Side.ActualWidth:0}");

        w.OpenViewer(2); Until(() => w.View.ScreenReady); w.Sidebar_Click(null, null); Pump(200); w.UpdateLayout();
        a = Drag(-60); Pump(300);
        Check("1枚表示で固定したときも変えられ、写真が重ならない", Near(a[0], 280) && w.Viewer.Margin.Left == w.Side.Width && Near(w.View.TranslatePoint(new(0, 0), w).X, 280) && w.View.IsFit, $"{Say(a)} / 余白 {w.Viewer.Margin.Left:0} / 写真 {w.View.ActualWidth:0}");
        w.Sidebar_Click(null, null); w.CloseViewer(); Pump(200); w.UpdateLayout();
        Check("一覧に戻っても同じ幅", Near(w.Side.ActualWidth, 280) && Near(w.Photos.ActualWidth, photos), $"{w.Side.ActualWidth:0} {w.Photos.ActualWidth:0} / {photos:0}");

        w.Sidebar_Click(null, null); Pump(100); w.UpdateLayout(); double whole = w.Photos.ActualWidth;
        MoveMouse(w, 0, 400); Pump(400);
        a = Drag(20, 30); bool kept = w.SideShown;
        Check("重ねて出しているときも変えられ、写真の並びは変わらない", Near(a[1], 310) && kept && w.Photos.ActualWidth == whole, $"{Say(a)} {kept}");
        MoveMouse(w, 700, 400); Pump(900);
        Check("離れると隠れる", !w.SideShown && !w.Side.IsVisible);
        w.Sidebar_Click(null, null); Pump(100); w.UpdateLayout();

        // スクロールバーは上下、その外側の境目は幅。見た目もつかむ場所も分ける
        T? Part<T>(DependencyObject o) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if ((c as T ?? Part<T>(c)) is { } hit) return hit; }
            return null;
        }
        var scroll = Part<ScrollViewer>(w.FolderList)!;
        var bar = (System.Windows.Controls.Primitives.ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar", scroll);
        var track = (System.Windows.Controls.Primitives.Track)bar.Template.FindName("PART_Track", bar);
        Check("収まっているときは、つまみを出さない", bar.IsVisible && !track.Thumb.IsVisible && scroll.ScrollableHeight == 0);
        Shot(w, "104-edge");
        w.SetTheme(ThemeChoice.Light); Shot(w, "105-edge-light"); w.SetTheme(ThemeChoice.Dark);
        w.ToggleTile(); Shot(w, "106-edge-tile"); w.ToggleTile();
        double before = Row0().ActualWidth;
        FrameworkElement Row0() => (FrameworkElement)w.FolderList.ItemContainerGenerator.ContainerFromIndex(0);
        while (w.FolderList.Items.Cast<FolderRow>().FirstOrDefault(r => r.Children.Count > 0 && !r.Expanded && r.Path != null) is { } shut) w.Toggle(shut);
        w.Height = 480; Pump(300); w.UpdateLayout();
        Check("収まらなくなってもつまみが出るだけで、行の幅は変わらない", track.Thumb.IsVisible && scroll.ScrollableHeight > 50 && Row0().ActualWidth == before, $"{before} {scroll.ScrollableHeight:0}");
        var photoTrack = (System.Windows.Controls.Primitives.Track)w.Bar.Template.FindName("PART_Track", w.Bar);
        double few = track.Thumb.ActualHeight, many = photoTrack.Thumb.ActualHeight;
        w.Height = 700; Pump(300); w.UpdateLayout(); // 少しだけはみ出す高さ。前は、ここでつまみがとても長くなった
        Check("つまみの長さは、量や窓の高さで変わらず、左右で同じ", track.Thumb.IsVisible && few == 76 && many == 76 && track.Thumb.ActualHeight == 76, $"{few} {many} {track.Thumb.ActualHeight} / はみ出し {scroll.ScrollableHeight:0}");
        Shot(w, "109-edge-long");
        scroll.ScrollToBottom(); Pump(80); w.UpdateLayout();
        Check("いちばん下まで送ると、つまみも下の端に着く", Near(track.Thumb.TranslatePoint(new(0, track.Thumb.ActualHeight), track).Y, track.ActualHeight), $"{track.Thumb.TranslatePoint(new(0, track.Thumb.ActualHeight), track).Y:0.0} / {track.ActualHeight:0.0}");
        scroll.ScrollToTop(); w.Height = 480; Pump(300); w.UpdateLayout();
        // 使ったあとは消え、動かしている間と、カーソルを合わせている間は出たまま
        void Away() { SendMouse(w, w.ActualWidth / 2, w.ActualHeight / 2); Pump(30); }
        Away(); bool gone = Until(() => bar.Opacity == 0 && w.Bar.Opacity == 0, 4000);
        double rowBefore = Row0().ActualWidth;
        scroll.ScrollToVerticalOffset(30); Pump(60); bool shown = bar.Opacity == 1, apart = w.Bar.Opacity == 0;
        var waited = Stopwatch.StartNew(); bool faded = Until(() => bar.Opacity == 0, 6000);
        Check("スクロールバーは、動かすと出て、少しすると消える", gone && shown && apart && faded && waited.ElapsedMilliseconds > 700 && Row0().ActualWidth == rowBefore, $"{gone} {shown} {apart} {waited.ElapsedMilliseconds}ms");
        w.Photos.ScrollTo(200, false); Pump(60); bool photosShown = w.Bar.Opacity == 1;
        Check("写真のスクロールバーも同じ", photosShown && Until(() => w.Bar.Opacity == 0, 6000)); w.Photos.ScrollTo(0, false);
        var overBar = bar.TranslatePoint(new(bar.ActualWidth / 2, bar.ActualHeight - 10), w);
        SendMouse(w, overBar.X, overBar.Y); Pump(1800); bool stays = bar.Opacity == 1;
        Away(); Check("カーソルを合わせている間は消えず、離れると消える", stays && Until(() => bar.Opacity == 0, 6000), $"{stays}");
        scroll.ScrollToTop(); Pump(50);
        double barEnd = bar.TranslatePoint(new(bar.ActualWidth, 0), w).X, edgeStart = w.SideEdge.TranslatePoint(new(0, 0), w).X;
        // つかむ位置から上下左右へ動かす
        void Pull(FrameworkElement what, Point at, double dx, double dy)
        {
            Pump(550); w.UpdateLayout();
            var source = PresentationSource.FromVisual(w)!;
            var mouse = source.GetType().GetMethod("GetInputProvider", inner)!.Invoke(source, [typeof(MouseDevice)])!;
            var p = what.TranslatePoint(at, w);
            mouse.GetType().GetField("_active", inner)!.SetValue(mouse, true);
            SendMouse(w, p.X, p.Y); Hold(true); SendMouse(w, p.X, p.Y, 0x40);
            SendMouse(w, p.X + dx, p.Y + dy); Pump(60); w.UpdateLayout();
            if (what == w.SideEdge) Shot(w, "108-edge-drag"); else Shot(w, "107-edge-scroll");
            Hold(false); SendMouse(w, p.X + dx, p.Y + dy, 0x80); Pump(60); w.UpdateLayout();
        }
        double wide0 = w.Side.ActualWidth;
        // マウスは画面の点ごとに動くので、つまみの左右の端まで1点ずつ当たりを見る
        double dpi = VisualTreeHelper.GetDpi(w).DpiScaleX; var thumbAt = track.Thumb.TranslatePoint(new(0, track.Thumb.ActualHeight / 2), w);
        int firstDot = (int)Math.Ceiling(thumbAt.X * dpi - 0.01), lastDot = (int)Math.Floor((thumbAt.X + track.Thumb.ActualWidth) * dpi - 0.01);
        var missed = Enumerable.Range(firstDot, lastDot - firstDot + 1).Where(d => w.InputHitTest(new(d / dpi, thumbAt.Y)) is not DependencyObject hit || !track.Thumb.IsAncestorOf(hit)).ToArray();
        Check("つまみは端の1点を除いて、どこでもつかめる", missed.All(d => d == firstDot || d == lastDot) && missed.Length <= 1, $"{firstDot}〜{lastDot} 外れ [{string.Join(' ', missed)}]");
        foreach (double x in new[] { 2 / dpi, track.Thumb.ActualWidth / 2, track.Thumb.ActualWidth - 1 / dpi })
        {
            scroll.ScrollToTop(); Pump(50);
            Pull(track.Thumb, new(x, track.Thumb.ActualHeight / 2), 4, 40);
            Check($"つまみの左から{x:0.#}の所をつかむと上下に動き、幅は変わらない", scroll.VerticalOffset > 20 && w.Side.ActualWidth == wide0, $"{scroll.VerticalOffset:0} {w.Side.ActualWidth:0}");
        }
        double off = scroll.VerticalOffset;
        Pull(w.SideEdge, new(0.5, track.Thumb.TranslatePoint(new(0, track.Thumb.ActualHeight / 2), w.SideEdge).Y), -20, 30);
        Check("つまみのすぐ外側の境目をつかむと幅が変わり、上下には動かない", barEnd <= edgeStart + 0.01 && Near(w.Side.ActualWidth, wide0 - 20) && scroll.VerticalOffset == off, $"{barEnd:0.0} / {edgeStart:0.0} {w.Side.ActualWidth:0} {scroll.VerticalOffset:0}");
        Drag(20);
        w.Height = 860; w.Close();
        var saved = Settings.Load().SideWidth;
        w = Open(); w.UpdateLayout();
        Check("次に開いたときも同じ幅", Near(saved, 310) && Near(w.Side.ActualWidth, 310), $"{saved:0} {w.Side.ActualWidth:0}");

        Until(() => w.LibraryCount > 0 && !w.Busy, 60000); w.ToggleInfo(); Pump(300); w.UpdateLayout(); photos = w.Photos.ActualWidth;
        double first = w.ListInfo.IsVisible ? w.ListInfo.ActualWidth : 0;
        a = DragOn(w.ListInfoEdge, w.ListInfo, -20, -40);
        Check("情報パネルも、左へ引くと広がり、写真はその分狭くなる", Near(first, 290) && Near(a[0], 310) && Near(a[1], 330) && Near(w.Photos.ActualWidth, photos - 40), $"{first:0.00} → {Say(a)} / 写真 {photos:0.00} → {w.Photos.ActualWidth:0.00}");
        a = DragOn(w.ListInfoEdge, w.ListInfo, -400, -5);
        Check("情報パネルも窓の1/4で止まり、戻すとカーソルに付いてくる", Near(a[0], w.ActualWidth / 4) && Near(a[1], 335), Say(a));
        var barSide = w.Bar.TranslatePoint(new(w.Bar.ActualWidth - 1, w.Bar.ActualHeight / 2), w);
        Check("情報パネルの境目は、写真のスクロールバーに重ならない", w.InputHitTest(barSide) is DependencyObject onBar && w.Bar.IsAncestorOf(onBar));
        a = DragOn(w.ListInfoEdge, w.ListInfo, 400);
        Check("情報パネルも狭めすぎない", Near(a[0], 220), Say(a));
        w.OpenViewer(2); Until(() => w.View.ScreenReady); Pump(200); w.UpdateLayout(); bool alike = w.Info.ActualWidth == w.ListInfo.Width;
        a = DragOn(w.InfoEdge, w.Info, -60); Pump(300); w.UpdateLayout();
        double next = w.NextBtn.TranslatePoint(new(w.NextBtn.ActualWidth, 0), w).X, photoEnd = w.View.TranslatePoint(new(w.View.ActualWidth, 0), w).X;
        Check("1枚表示でも同じ幅で出て、変えられる。写真と矢印も合わせて動く", alike && Near(a[0], 280) && w.View.IsFit && w.ViewerOpen && Near(next, photoEnd - 12), $"{alike} {Say(a)} {next:0} / {photoEnd:0}");
        w.CloseViewer(); Pump(200); w.UpdateLayout(); bool listToo = Near(w.ListInfo.ActualWidth, 280);
        w.Close(); saved = Settings.Load().InfoWidth;
        w = Open(); Pump(300); w.UpdateLayout();
        Check("情報パネルの幅も、次に開いたときに残る", listToo && Near(saved, 280) && Near(w.ListInfo.ActualWidth, 280), $"{listToo} {saved:0} {w.ListInfo.ActualWidth:0}");

        // 消えるときだけ短く薄れる。写真の並びは待たせない
        Until(() => w.LibraryCount > 0 && !w.Busy, 60000); MoveMouse(w, 700, 400); Pump(200); w.UpdateLayout();
        void Snap(string name) // Shotは落ち着くのを待つので、途中の姿は待たずに写す
        {
            var r = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32); r.Render((Visual)w.Content);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(r)); using var to = File.Create(Path.Combine(_work, name + ".png")); png.Save(to);
        }
        void Fades(string name, Action flip, FrameworkElement pane, Func<double> width)
        {
            double with = width(), paneWide = pane.ActualWidth, x = pane.TranslatePoint(new(0, 0), w).X;
            double at = 0, took = 0; bool moved = true, thin = false, gone = true; int tries = 0;
            while (!thin && moved && gone && tries++ < 3) // 混んでいると途中のこまが飛ぶので、薄れる姿を見るまで3回まで
            {
                if (tries > 1) { flip(); Pump(300); w.UpdateLayout(); }
                flip(); w.UpdateLayout(); at = width(); moved = Near(at, with + paneWide) && pane.IsVisible && Near(pane.TranslatePoint(new(0, 0), w).X, x);
                var sw = Stopwatch.StartNew(); Until(() => (thin = pane.IsVisible && pane.Opacity is < 0.9 and > 0) || !pane.IsVisible, 3000);
                if (thin) Snap("112-fade-" + (pane == w.Side ? "side" : "info") + (w.ViewerOpen ? "-view" : ""));
                gone = Until(() => !pane.IsVisible, 3000); took = sw.ElapsedMilliseconds;
            }
            Check(name + "は、写真をすぐ広げてから薄れて消える", moved && thin && gone, $"写真 {with:0} → {at:0} 重なり {moved} 薄れ {thin} 消えた {gone} {took:0}ms {tries}回目");
            flip(); w.UpdateLayout(); bool back = pane.IsVisible && pane.Opacity == 1 && Near(width(), with);
            flip(); Pump(40); flip(); Pump(500); w.UpdateLayout();
            Check(name + "は、すぐ出る。消える途中で戻しても、元どおり", back && pane.IsVisible && pane.Opacity == 1 && pane.IsHitTestVisible && Near(width(), with), $"{back} {pane.IsVisible} {pane.Opacity} {width():0}");
        }
        Fades("一覧の情報パネル", w.ToggleInfo, w.ListInfo, () => w.Photos.ActualWidth);
        if (!w.Side.IsVisible) { w.Sidebar_Click(null, null); w.UpdateLayout(); }
        Fades("一覧のフォルダ一覧", () => w.Sidebar_Click(null, null), w.Side, () => w.Photos.ActualWidth);
        w.OpenViewer(2); Until(() => w.View.ScreenReady); Pump(200); w.UpdateLayout();
        Fades("1枚表示の情報パネル", w.ToggleInfo, w.Info, () => w.View.ActualWidth);
        w.Sidebar_Click(null, null); Pump(100); w.UpdateLayout();
        Fades("1枚表示のフォルダ一覧", () => w.Sidebar_Click(null, null), w.Side, () => w.View.ActualWidth);
        w.Sidebar_Click(null, null); w.CloseViewer(); Pump(300); w.UpdateLayout();
        // 境目の線。画面の点で見て、パネルの端から何点目がその色かを返す
        double dots = VisualTreeHelper.GetDpi(w).DpiScaleX;
        int[] Marks(FrameworkElement pane, bool right, string key)
        {
            var all = (FrameworkElement)w.Content; w.UpdateLayout();
            var r = new RenderTargetBitmap((int)Math.Round(all.ActualWidth * dots), (int)Math.Round(all.ActualHeight * dots), 96 * dots, 96 * dots, PixelFormats.Pbgra32); r.Render(all);
            int from = (int)Math.Round(pane.TranslatePoint(new(right ? pane.ActualWidth : 0, 0), all).X * dots) - (right ? 8 : 0);
            var row = new int[8]; r.CopyPixels(new Int32Rect(from, (int)(pane.ActualHeight * dots * 0.8), 8, 1), row, 8 * 4, 0);
            var c = ((SolidColorBrush)Theme.Get(key)).Color; int want = c.R << 16 | c.G << 8 | c.B;
            return [.. Enumerable.Range(0, 8).Where(k => (row[k] & 0xFFFFFF) == want).Select(k => right ? 7 - k : k)];
        }
        string Put(int[] x) => "[" + string.Join(" ", x) + "]";
        var lines = (Marks(w.Side, true, "Seam"), Marks(w.ListInfo, false, "Seam"));
        Check("左右のパネルと写真の境目に、細い線がいつも出ている", lines.Item1 is [0] && lines.Item2 is [0], $"左 {Put(lines.Item1)} 右 {Put(lines.Item2)} 倍率 {dots}");
        Shot(w, "113-lines"); w.SetTheme(ThemeChoice.Light); Shot(w, "114-lines-light"); w.SetTheme(ThemeChoice.Dark);
        w.Search.Text = "ない写真"; Pump(600); Shot(w, "115-lines-empty"); w.Search.Text = ""; Pump(500); w.UpdateLayout();
        var edgeAt = w.SideEdge.TranslatePoint(new(4, 300), w);
        SendMouse(w, 700, 400); Pump(300); bool lineOff = w.SideEdge.Opacity == 0;
        SendMouse(w, edgeAt.X, edgeAt.Y); Pump(30); bool lineOn = w.SideEdge.Opacity == 1; Pump(500); lineOn &= w.SideEdge.Opacity == 1; bool same = Marks(w.Side, true, "Grip") is [0];
        bool lineThin = false, lineGone = true;
        for (int i = 0; i < 3 && !lineThin && lineGone; i++)
        {
            if (i > 0) { SendMouse(w, edgeAt.X, edgeAt.Y); Pump(100); }
            SendMouse(w, 700, 400); Until(() => (lineThin = w.SideEdge.Opacity is < 0.9 and > 0) || w.SideEdge.Opacity == 0, 2000);
            lineGone = Until(() => w.SideEdge.Opacity == 0, 2000);
        }
        Check("境目に合わせると同じ場所の線がすぐ明るくなり、離れると薄れて戻る", lineOff && lineOn && same && lineThin && lineGone, $"{lineOff} {lineOn} {same} {lineThin} {lineGone}");
        w.Close();
    }
    /// <summary>フォルダの名前が変わっても、並び順などを引き継ぐ。</summary>
    static void Rename(string photos)
    {
        Console.WriteLine("-- フォルダ名の変更");
        var root = Path.Combine(_work, "rename");
        if (Directory.Exists(root)) Directory.Delete(root, true); // この確認で作ったコピーだけが入っている
        var src = Directory.GetFiles(Path.Combine(photos, "テスト", "回転"), "*.jpg");
        string At(string p) => Path.Combine(root, p);
        void Put(string dir, params int[] n) { Directory.CreateDirectory(At(dir)); foreach (int i in n) { var to = Path.Combine(At(dir), $"{i}.jpg"); File.Copy(src[i % 8], to); File.SetLastWriteTimeUtc(to, new DateTime(2024, 1, 1).AddHours(i)); } }
        Put(@"A\x", 1); Put(@"A\y", 2); Put(@"A\z", 3); Put("B", 4, 5); Put("C", 6); Put("D", 7); Put("E", 8); Put("F", 8);
        // 起動直後に追加しても、探し終わるまで「読み込み中」のまま
        int early = 0;
        for (int i = 0; i < 12; i++)
        {
            var x = Open();
            if (i % 3 > 0) Pump(i); else Thread.Sleep(80); // 混んでいて、起動直後の知らせが遅れて届く状況
            x.AddRoots([root]);
            Until(() => !x.Busy, 20000);
            if (x.LibraryCount != 9) early++;
            Until(() => x.LibraryCount == 9, 20000); Until(() => !x.Busy, 20000);
            x.Close(); Pump(50);
            File.Delete(Path.Combine(Settings.DataDir, "settings.json"));
            File.Delete(Path.Combine(Settings.DataDir, "index.bin"));
        }
        Check("探している途中で、終わったことにならない", early == 0, $"{early} / 12");
        var w = Open();
        FolderRow Row(string p) => w.FolderList.Items.Cast<FolderRow>().First(r => r.Path == At(p));
        string Now() => string.Join(" ", w.FolderList.Items.Cast<FolderRow>().First(r => r.IsRoot).Children.Select(r => r.Name + (r.Check == true ? "" : r.Check == null ? "△" : "×")));
        string Kids(string p) => string.Join(" ", Row(p).Children.Select(r => r.Name + (r.Check == true ? "" : "×")));
        void Scanned() { Pump(300); Until(() => !w.Busy, 20000); }
        // 名前の変更は、調べ直しを待たずに出る。そのあと調べ直しても変わらないこと
        bool Becomes(string want, string? inner = null, string? kids = null)
        {
            bool ok = Until(() => Now() == want, 15000);
            Pump(2200); Scanned();
            return ok && Now() == want && (inner == null || Kids(inner) == kids);
        }
        w.AddRoots([root]); Until(() => w.LibraryCount == 9, 20000); Scanned();
        w.ShowOnly(At(@"A\x")); w.RestoreChecks(); // A を開いておく
        w.MoveFolder(At("D"), 0); w.MoveFolder(At("A"), 2);
        w.MoveFolder(At(@"A\z"), 0);
        w.SetFolderVisible(Row("B"), false); w.SetFolderVisible(Row(@"A\y"), false);
        Check("用意", Now() == "D B× A△ C E F" && Kids("A") == "z x y×", $"{Now()} / {Kids("A")}");

        // 開いている間
        Directory.Move(At("A"), At("旅行"));
        Check("開いている間: 位置、中の順番、非表示を引き継ぐ", Becomes("D B× 旅行△ C E F", "旅行", "z x y×"), $"{Now()} / {Kids("旅行")}");
        Check("開いている間: 開閉も引き継ぐ", Row("旅行").Expanded && (w.FolderList.SelectedItem as FolderRow)?.Path == At(@"旅行\x"), (w.FolderList.SelectedItem as FolderRow)?.Path);
        w.ShowOnly(At(@"旅行\x"));
        Directory.Move(At("旅行"), At("trip"));
        bool only = Until(() => Now().Contains("trip"), 15000) && w.Photos.Items.Count == 1; Pump(2200); Scanned();
        w.RestoreChecks();
        Check("1つだけ表示中に名前が変わっても、元のチェックに戻せる", only && Now() == "D B× trip△ C E F" && Kids("trip") == "z x y×", $"{only} {Now()} / {Kids("trip")}");
        Directory.Move(At("trip"), At("旅行")); Becomes("D B× 旅行△ C E F");
        int shown = w.LibraryCount, most = 0;
        int all = w.Photos.Items.Count;
        Directory.Move(At("B"), At("Z"));
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 4000) { most = Math.Max(most, w.Photos.Items.Count); Pump(15); }
        Check("非表示のフォルダが、途中で一瞬も出ない", most == all && Now() == "D Z× 旅行△ C E F" && w.LibraryCount == shown, $"{all} → {most} / {Now()}");
        w.OpenViewer(w.Photos.IndexOf(At(@"C\6.jpg"))); Until(() => w.View.ScreenReady);
        Directory.Move(At("C"), At("C2"));
        Check("1枚表示中の写真も、そのまま見られる", Becomes("D Z× 旅行△ C2 E F") && w.ViewerOpen && w.ViewName.Text.Contains("6.jpg") && Until(() => w.View.ScreenReady, 5000) && w.Photos.IndexOf(At(@"C2\6.jpg")) >= 0, w.ViewName.Text);
        w.CloseViewer();
        Directory.Move(At("D"), At("tmp")); Pump(100); Directory.Move(At("C2"), At("D")); Pump(100); Directory.Move(At("tmp"), At("C2"));
        Check("2つの名前を入れ替えても、取り違えない", Becomes("C2 Z× 旅行△ D E F") && Row("D").Count == 1 && w.LibraryCount == shown, Now());
        // 混んでいると知らせが遅れて届き、そのころには途中の名前はもうない
        const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var library = typeof(MainWindow).GetField("_lib", hidden)!.GetValue(w)!;
        void Late(Action moves)
        {
            lock (library.GetType().GetField("_publish", hidden)!.GetValue(library)!) { Directory.Move(At("E"), At("E2")); Thread.Sleep(200); moves(); }
            Until(() => Now().Contains("E2"), 5000);
            Directory.Move(At("E2"), At("E"));
        }
        void Swap() { Directory.Move(At("D"), At("tmp")); Directory.Move(At("C2"), At("D")); Directory.Move(At("tmp"), At("C2")); }
        Late(Swap);
        Check("知らせが遅れても、入れ替えを取り違えない", Becomes("D Z× 旅行△ C2 E F") && w.LibraryCount == shown, Now());
        Late(() => { Swap(); Swap(); Swap(); });
        Check("続けて入れ替えて、知らせが遅れても同じ", Becomes("C2 Z× 旅行△ D E F") && w.LibraryCount == shown, Now());
        Directory.Move(At("E"), At("e"));
        Check("大文字と小文字だけの変更", Becomes("C2 Z× 旅行△ D e F"), Now());
        var keys = new byte[256]; keys[0x11] = keys[0xA2] = 0x80;
        SetKeyboardState(keys); Key(w, System.Windows.Input.Key.Z); SetKeyboardState(new byte[256]); Pump(100);
        Check("名前が変わった後でも、Ctrl+Zで戻せる", Kids("旅行") == "x y× z" && Now() == "C2 Z× 旅行△ D e F", $"{Now()} / {Kids("旅行")}");
        w.MoveFolder(At(@"旅行\z"), 0);
        w.Close(); Pump(300);
        Check("保存される", Settings.Load() is { } s && s.FolderOrder.ContainsKey(At("旅行")) && !s.FolderOrder.ContainsKey(At("A")) && s.FolderRules.ContainsKey(At("Z")) && !s.FolderRules.ContainsKey(At("B")));

        // 閉じている間
        Directory.Move(At("旅行"), At("travel")); Directory.Move(At("Z"), At("B"));
        w = Open(); Scanned();
        Check("閉じている間: 2つ変わっていても引き継ぐ", Becomes("C2 B× travel△ D e F") && w.LibraryCount == shown, Now());
        Check("閉じている間: 中の順番と非表示も引き継ぐ", Kids("travel") == "z x y×", Kids("travel"));
        w.FolderList.SelectedIndex = 0; w.Close(); Pump(300);
        Directory.Move(At("e"), At("G")); Directory.Move(At("F"), At("H")); // 中身が同じ2つなので、どちらがどちらか決まらない
        Directory.Move(At("B"), At("B9")); Put("B9", 11);                  // 写真も増えている
        w = Open(); Scanned();
        Check("はっきりしないときは、新しいフォルダとして一番下へ", Becomes("C2 travel△ D B9 G H"), Now());
        w.Close(); Pump(300);
        Directory.Move(At("C2"), At(@"D\C2"));
        w = Open(); Scanned();
        Check("別の親へ移したものは引き継がない", Becomes("travel△ D B9 G H") && w.LibraryCount == shown + 1, Now());
        w.Close();
    }

    /// <summary>登録したフォルダの並び替え。マウスは、WPFの入力処理から実際に流す。</summary>
    static void Order(string root)
    {
        Console.WriteLine("-- フォルダの並び替え");
        string a = Path.Combine(root, "2024"), b = Path.Combine(root, "2025"), c = Path.Combine(root, "テスト");
        var w = Open();
        w.AddRoots([a, b, c]);
        Until(() => !w.Busy, 60000);
        w.UpdateLayout();
        // 裏のデスクトップでは実際のカーソル位置を読めず、WPFがマウスの捕捉を断るので、すでにこの窓の上にあることにする
        const System.Reflection.BindingFlags inner = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var source = PresentationSource.FromVisual(w)!;
        var mouse = source.GetType().GetMethod("GetInputProvider", inner)!.Invoke(source, [typeof(MouseDevice)])!;
        void Over() => mouse.GetType().GetField("_active", inner)!.SetValue(mouse, true); // 捕捉を放すたびに戻るので、押す前に毎回。間を空けるのは、ダブルクリックと数えさせないため
        FolderRow Row(string p) => w.FolderList.Items.Cast<FolderRow>().First(r => r.Path == p);
        string Now() => string.Join(" ", w.FolderList.Items.Cast<FolderRow>().Where(r => r.IsRoot).Select(r => r.Name));
        Point In(string p, double fy = .5)
        {
            w.UpdateLayout();
            var e = (FrameworkElement)w.FolderList.ItemContainerGenerator.ContainerFromItem(Row(p));
            return e.TranslatePoint(new(150, e.ActualHeight * fy), w);
        }
        const int press = 0x40, release = 0x80;
        void Hold(bool on) { var k = new byte[256]; if (on) k[1] = 0x80; SetKeyboardState(k); }
        void Down(Point p) { Pump(550); Over(); SendMouse(w, p.X, p.Y); Hold(true); SendMouse(w, p.X, p.Y, press); }
        void To(Point p) { SendMouse(w, p.X, p.Y); Pump(30); }
        void Up(Point p) { Hold(false); SendMouse(w, p.X, p.Y, release); Pump(30); }
        void Alt(Key k)
        {
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, k) { RoutedEvent = UIElement.PreviewKeyDownEvent };
            typeof(KeyEventArgs).GetMethod("MarkSystem", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(e, null);
            w.FolderList.RaiseEvent(e);
            Pump(50);
        }
        Check("追加した順に並ぶ", Now() == "2024 2025 テスト", Now());

        // ドラッグ
        var p = In(c);
        Down(p); Pump(30);
        Check("つかんだだけでは何も起きない", w.FolderList.SelectedIndex == 0 && !w.FolderMoving && Row(c).Expanded);
        To(new(p.X, p.Y - 10));
        Check("動かすとつかめる", w.FolderMoving && w.DropLine.IsVisible && w.DragLabel.IsVisible && Row(c).Moving && !Row(b).Moving);
        p = In(a, .2);
        To(p);
        Shot(w, "80-drag");
        Check("離すまで順番は変わらない", Now() == "2024 2025 テスト", Now());
        Up(p);
        Check("いちばん上へ動かせる", Now() == "テスト 2024 2025" && !w.FolderMoving && !w.DropLine.IsVisible && !Row(c).Moving, Now());
        Check("動かしても、選んでいるフォルダと写真は変わらない", w.FolderList.SelectedIndex == 0 && w.Photos.Items.Count == w.LibraryCount);
        Check("すぐ保存され、追加した順も残る", Settings.Load() is { } saved && saved.FolderOrder[""].SequenceEqual([c, a, b]) && saved.Roots.SequenceEqual([a, b, c]));
        p = In(c); Down(p); var low = In(b); To(new(low.X, low.Y + 200)); Up(new(low.X, low.Y + 200));
        Check("いちばん下へ動かせて、元の順なら記録も消える", Now() == "2024 2025 テスト" && Settings.Load().FolderOrder.Count == 0, Now());
        p = In(a); Down(p); To(In(b)); bool held = w.FolderMoving; Key(w, System.Windows.Input.Key.Escape);
        Check("Escでやめられる", held && !w.FolderMoving && !w.DropLine.IsVisible);
        Up(In(b));
        Check("やめたら順番も選択も変わらない", Now() == "2024 2025 テスト" && w.FolderList.SelectedIndex == 0, Now());
        p = In(a); Down(p); To(In(c)); To(new(700, 400));
        bool hidden = !w.DropLine.IsVisible;
        Up(new(700, 400));
        Check("一覧の外で離すと取り消し", hidden && Now() == "2024 2025 テスト", Now());
        p = In(a); Down(p); To(In(c)); w.AddRoots([c]); Mouse.Capture(null); Pump(30);
        Check("途中でほかの窓に移ったら取り消し", !w.FolderMoving && Now() == "2024 2025 テスト", Now());
        Up(p);

        // クリックは、中のフォルダの開閉だけ
        p = In(b); Down(p); Up(p); bool shut = !Row(b).Expanded && w.Photos.Items.Count == w.LibraryCount;
        Down(p); Up(p);
        Check("動かさなければ、クリックで開閉する。写真は変わらない", Row(b).Children.Count > 0 && shut && Row(b).Expanded && w.Photos.Items.Count == w.LibraryCount, w.CountText.Text);
        p = In(Path.Combine(c, "回転")); Down(p); To(new(p.X, p.Y - 60)); bool stays = !w.FolderMoving; Up(new(p.X, p.Y - 60));
        Check("並び替えられないフォルダは、引いても動かない", stays && Now() == "2024 2025 テスト" && w.Photos.Items.Count == w.LibraryCount);
        p = In(b); Down(p); Up(p); Down(p); Up(p);

        // 中のフォルダ
        string kyoto = Path.Combine(a, "05_京都"), hokkaido = Path.Combine(a, "08_北海道");
        string Kids() => string.Join(" ", Row(a).Children.Select(r => r.Name));
        FrameworkElement Grip(string at)
        {
            var item = (FrameworkElement)w.FolderList.ItemContainerGenerator.ContainerFromItem(Row(at));
            FrameworkElement? Find(DependencyObject o) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(o)).Select(i => VisualTreeHelper.GetChild(o, i)).Select(x => x is FrameworkElement { Name: "Grip" } g ? g : Find(x)).FirstOrDefault(x => x != null);
            return Find(item)!;
        }
        Over(); To(In(kyoto)); Pump(100);
        Check("カーソルを合わせた行だけに、6つの点が出る", Grip(kyoto).IsVisible && !Grip(hokkaido).IsVisible && !Grip(b).IsVisible);
        Shot(w, "81-grip");
        To(In(Path.Combine(c, "回転"))); Pump(100);
        Check("ほかにフォルダのない階層では、点を出さない", !Grip(Path.Combine(c, "回転")).IsVisible);
        var grip = Grip(hokkaido);
        p = grip.TranslatePoint(new(9, grip.ActualHeight / 2), w); Down(p); To(In(b));
        Check("別の親の上では、線を出さない", w.FolderMoving && !w.DropLine.IsVisible);
        To(In(kyoto, .2));
        Check("同じ親の中では、字下げした線が出る", w.DropLine.IsVisible && w.DropLine.Margin.Left == 28, w.DropLine.Margin.Left);
        Shot(w, "82-child");
        Up(In(kyoto, .2));
        Check("点をつかんで、中のフォルダを動かせる", Kids() == "08_北海道 05_京都" && Now() == "2024 2025 テスト" && (w.FolderList.SelectedItem as FolderRow)?.Path == b, Kids());
        p = In(hokkaido); Down(p); To(In(b)); Up(In(b));
        Check("別の親の上で離すと取り消し", Kids() == "08_北海道 05_京都", Kids());

        // 元に戻す
        void CtrlZ() { var k = new byte[256]; k[0x11] = k[0xA2] = 0x80; SetKeyboardState(k); Key(w, System.Windows.Input.Key.Z); SetKeyboardState(new byte[256]); Pump(50); }
        MenuItem Menu(string at, string text) => w.FolderMenu(Row(at)).Items.OfType<MenuItem>().First(x => (string)x.Header == text);
        void Click(MenuItem x) { x.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(50); }
        CtrlZ();
        Check("Ctrl+Zで直前の並び替えを戻す", Kids() == "05_京都 08_北海道" && !Menu(kyoto, "この階層の並び順をリセット").IsEnabled, Kids());
        w.MoveFolder(kyoto, 1); w.MoveFolder(c, 0);
        Click(Menu(kyoto, "この階層の並び順をリセット"));
        Check("その階層だけリセット", Kids() == "05_京都 08_北海道" && Now() == "テスト 2024 2025", $"{Kids()} / {Now()}");
        CtrlZ();
        Check("リセットもCtrl+Zで取り消せる", Kids() == "08_北海道 05_京都" && Now() == "テスト 2024 2025", $"{Kids()} / {Now()}");
        MenuItem All() => w.FolderMenu((FolderRow)w.FolderList.Items[0]!).Items.OfType<MenuItem>().Last();
        Click(All());
        Check("すべてリセットすると、追加した順と名前順に戻る", Kids() == "05_京都 08_北海道" && Now() == "2024 2025 テスト" && !All().IsEnabled && Settings.Load().FolderOrder.Count == 0, $"{Kids()} / {Now()}");

        // キーと右クリック
        p = In(c); Down(p); Up(p);
        Alt(System.Windows.Input.Key.Up);
        Check("Alt+↑で上へ", Now() == "2024 テスト 2025" && (w.FolderList.SelectedItem as FolderRow)?.Path == c, Now());
        Alt(System.Windows.Input.Key.Down); Alt(System.Windows.Input.Key.Down);
        Check("Alt+↓で下へ。端では止まる", Now() == "2024 2025 テスト", Now());
        bool top = !Menu(a, "上へ移動").IsEnabled;
        Click(Menu(a, "下へ移動"));
        Check("右クリックで下へ。いちばん上では「上へ」を選べない", top && Now() == "2025 2024 テスト", Now());
        p = In(kyoto); Down(p); Up(p); Alt(System.Windows.Input.Key.Down);
        Check("中のフォルダも、Alt+↓で下へ", Kids() == "08_北海道 05_京都" && (w.FolderList.SelectedItem as FolderRow)?.Path == kyoto, Kids());

        // 写真の並び
        w.FolderList.SelectedIndex = 0;
        w.SetView(SortMode.Name, GroupMode.Folder);
        string[] Dirs() => w.Photos.Items.Select(x => x.Dir).Distinct().ToArray();
        string[] Tree() { var l = new List<string>(); void Add(FolderRow r) { l.Add(r.Path!); r.Children.ForEach(Add); } foreach (var r in w.FolderList.Items.Cast<FolderRow>().Where(r => r.IsRoot)) Add(r); return l.Where(Dirs().Contains).ToArray(); }
        Check("「フォルダごと」の写真も、左の一覧と同じ順", Dirs().SequenceEqual(Tree()) && Dirs()[0].StartsWith(b), string.Join(" ", Dirs().Select(Path.GetFileName)));
        w.MoveFolder(c, 0);
        Check("並び替えると、写真の順もすぐ変わる", Dirs().SequenceEqual(Tree()) && Dirs()[0].StartsWith(c), string.Join(" ", Dirs().Select(Path.GetFileName)));

        // 左端から引き出しているとき、1枚表示のとき
        w.Sidebar_Click(null, null);
        w.OpenViewer(3); Until(() => w.View.ScreenReady);
        var shown = w.Photos.Items[3].Path;
        MoveMouse(w, 600, 400); MoveMouse(w, 2, 400); Pump(500);
        p = In(b); Down(p); To(In(c, .2)); To(new(450, p.Y)); Pump(900);
        Check("つかんでいる間は、引き出した一覧が引っ込まない", w.SideShown && w.FolderMoving);
        To(In(c, .2)); Up(In(c, .2));
        Check("1枚表示でも並び替えられて、写真はそのまま", w.ViewerOpen && Now() == "2025 テスト 2024" && w.Photos.Items[w.Photos.IndexOf(shown)].Path == shown, Now());
        p = In(b); Down(p); Up(p); Pump(100);
        Check("1枚表示でフォルダ名を押しても、見ている写真は変わらない", w.ViewerOpen && w.Photos.Items.Count == w.LibraryCount && w.View.Shown != null && w.ViewName.Text.Contains(Path.GetFileName(shown)), w.ViewName.Text);
        w.CloseViewer();

        // 登録し直しても、付けた順番は残る
        w.Sidebar_Click(null, null);
        w.AddRoots([root]); Until(() => !w.Busy, 60000);
        w.ShowOnly(kyoto); w.RestoreChecks(); w.UpdateLayout(); // 京都まで開く
        Check("上の階層を登録し直しても、中の順番は残る", Kids() == "08_北海道 05_京都" && Now() == "写真", $"{Now()}: {Kids()}");

        // 一覧に収まらない数
        var lots = Path.Combine(_work, "lots");
        if (!Directory.Exists(lots))
            for (int i = 0; i < 40; i++) { var d = Path.Combine(lots, $"{i:00}"); Directory.CreateDirectory(d); File.Copy(Path.Combine(c, "回転", "orient1.jpg"), Path.Combine(d, "a.jpg")); }
        w.AddRoots([lots]); Until(() => !w.Busy, 60000);
        string first = Path.Combine(lots, "00");
        w.FolderList.ScrollIntoView(Row(first)); w.UpdateLayout();
        w.FolderList.ScrollIntoView(Row(Path.Combine(lots, "05"))); w.UpdateLayout();
        p = In(first); Down(p); To(new(p.X, p.Y + 20));
        var bottom = w.FolderArea.TranslatePoint(new(150, w.FolderArea.ActualHeight - 6), w);
        To(bottom);
        bool sent = Until(() => w.FolderList.ItemContainerGenerator.ContainerFromItem(Row(Path.Combine(lots, "39"))) is FrameworkElement { IsVisible: true } e && e.TranslatePoint(new(0, e.ActualHeight), w.FolderArea).Y <= w.FolderArea.ActualHeight + 1, 15000);
        Up(bottom);
        var last = Row(lots).Children;
        Check("端に寄せると一覧が送られ、画面外の位置へも動かせる", sent && last.Count == 40 && last[^1].Name == "00" && last[0].Name == "01", $"{sent} {last[0].Name}…{last[^1].Name}");
        w.Close();
    }

    /// <summary>表示する写真は、チェックだけで決まる。</summary>
    static void Checks(string root)
    {
        Console.WriteLine("-- チェックだけで表示を決める");
        string y2024 = Path.Combine(root, "2024"), y2025 = Path.Combine(root, "2025"), kyoto = Path.Combine(y2024, "05_京都");
        var w = Open();
        w.AddRoots([root]); Until(() => !w.Busy, 60000);
        FolderRow Row(string p) => w.FolderList.Items.Cast<FolderRow>().First(r => r.Path == p);
        MenuItem Menu(FolderRow r, string text) => w.FolderMenu(r).Items.OfType<MenuItem>().First(x => (string)x.Header == text);
        MenuItem Back() => Menu((FolderRow)w.FolderList.Items[0]!, "元のチェックに戻す");
        void Click(MenuItem x) { x.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(100); }
        int all = w.LibraryCount;
        Check("はじめは「すべての写真」", w.TitleText.Text == "すべての写真" && w.Photos.Items.Count == all && !Back().IsEnabled, w.TitleText.Text);

        w.SetFolderVisible(Row(y2025), false);
        int some = w.Photos.Items.Count;
        Check("一部だけなら「選んだフォルダ」", w.TitleText.Text == "選んだフォルダ" && some < all, w.TitleText.Text);
        bool same = true;
        for (int i = 0; i < w.FolderList.Items.Count; i++) { w.FolderList.SelectedIndex = i; Pump(20); same &= w.Photos.Items.Count == some; }
        Check("どの行へ動かしても、写真は変わらない", same && !Settings.Load().FolderRules.ContainsKey(y2024));
        w.OpenViewer(3); Until(() => w.View.ScreenReady); string name = w.ViewName.Text;
        w.FolderList.SelectedIndex = 2; Pump(100);
        Check("1枚表示のままで、写真も変わらない", w.ViewerOpen && w.ViewName.Text == name, w.ViewName.Text);
        w.CloseViewer();

        // 1つだけ
        Click(Menu(Row(y2025), "このフォルダだけ表示"));
        Check("1つのフォルダだけを表示", w.TitleText.Text == "2025" && w.Photos.Items.Count == all - some && w.Photos.Items.All(p => Library.IsUnder(p.Path, y2025)) && Row(y2025).Check == true && Row(y2024).Check == false, w.CountText.Text);
        w.ShowOnly(kyoto);
        Check("続けて、中のフォルダだけを表示", w.TitleText.Text == "05_京都" && w.Photos.Items.Count == 18 && Row(y2024).Check == null && Row(y2025).Check == false, $"{w.TitleText.Text} {w.CountText.Text}");
        w.UpdateLayout(); Shot(w, "98-only");
        w.Search.Text = "2024"; Pump(500); int found = w.Photos.Items.Count;
        w.Search.Text = "北海道"; Pump(500);
        Check("検索は、表示しているフォルダの中から", found == 18 && w.Photos.Items.Count == 0 && w.EmptyText.Text == "一致する写真がありません", $"{found} / {w.Photos.Items.Count}");
        w.Search.Text = ""; Pump(500);
        w.Close(); Pump(300);
        w = Open(); Until(() => w.LibraryCount == all && !w.Busy, 60000);
        Check("開き直しても、そのまま", w.Photos.Items.Count == 18 && Back().IsEnabled, w.CountText.Text);
        Click(Back());
        Check("最初のチェックに戻せる", w.Photos.Items.Count == some && Row(y2025).Check == false && Row(y2024).Check == true && !Back().IsEnabled && Settings.Load() is { RulesBefore: null, FolderRules.Count: 1 }, w.CountText.Text);
        w.Close(); Pump(300);

        // 1.14までの設定で、フォルダを1つ選んであったとき
        var file = Path.Combine(Settings.DataDir, "settings.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"RulesBefore\": null", "\"TileGap\": 9, \"Folder\": " + System.Text.Json.JsonSerializer.Serialize(kyoto)));
        bool old = File.ReadAllText(file).Contains("\"Folder\"");
        w = Open(); Until(() => w.LibraryCount == all && !w.Busy, 60000);
        Check("前の版で選んでいたフォルダに絞られたままにならず、チェックは引き継ぐ", old && w.Photos.Items.Count == some && Row(y2025).Check == false, w.CountText.Text);

        // キーボードのときだけ、枠で位置を示す
        // 裏のデスクトップでは本物のキー入力がないので、キーボードで動かしていることにする
        var cues = typeof(KeyboardNavigation).GetProperty("AlwaysShowFocusVisual", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var row = (UIElement)w.FolderList.ItemContainerGenerator.ContainerFromIndex(2);
        bool Framed() => System.Windows.Documents.AdornerLayer.GetAdornerLayer(row)?.GetAdorners(row) is { Length: > 0 };
        row.Focus(); Pump(100); bool plain = !Framed();
        w.Photos.Focus(); cues.SetValue(null, true); row.Focus(); Pump(100); bool framed = Framed(); cues.SetValue(null, false);
        Check("キーボードで動かしているときだけ、枠が出る", plain && framed, $"{plain} {framed} {row.IsKeyboardFocused}");
        w.UpdateLayout(); Shot(w, "99-focus");

        // スクロールの途中で写真が増減して、並べ直したとき
        w.SetFolderVisible((FolderRow)w.FolderList.Items[0]!, true);
        w.Photos.RowHeight = 400; w.UpdateLayout();
        var groups = typeof(PhotoGrid).GetField("_groups", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        w.Photos.ScrollTo(0, false); w.Photos.ScrollTo(1500, true); Pump(50);
        double mid = w.Photos.Offset;
        w.Photos.SetItems([.. w.Photos.Items], (IReadOnlyList<PhotoGroup>)groups.GetValue(w.Photos)!, false);
        double kept = w.Photos.Offset;
        bool flows = Until(() => Math.Abs(w.Photos.Offset - 1500) < 1, 10000);
        Check("スクロールの途中で写真が増減しても、止まらずに続く", mid is > 0 and < 1500 && Math.Abs(kept - mid) < 1 && flows, $"{mid:0} → {kept:0} → {w.Photos.Offset:0}");
        w.Photos.ScrollTo(0, false); w.Photos.ScrollTo(1e6, true); Pump(50);
        w.Photos.SetItems([.. w.Photos.Items.Take(40)], [new("", 0, 40)], false);
        bool end = Until(() => w.Photos.Offset == w.Photos.MaxOffset, 10000); Pump(300);
        Check("途中で写真が減っても、下端を越えない", end && w.Photos.Offset == w.Photos.MaxOffset, $"{w.Photos.Offset:0} / {w.Photos.MaxOffset:0}");
        w.Close();
    }

    /// <summary>上のバーとフォルダ一覧のピンは、いつも出ていて、押せばその場で効く。窓、最大化、全画面で共通。</summary>
    static void Pins(string root)
    {
        Console.WriteLine("-- ピン");
        var w = Open();
        w.AddRoots([root]);
        Until(() => w.LibraryCount > 0 && !w.Busy, 60000);
        void Press(Button b) { b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(100); w.UpdateLayout(); }
        void CtrlB() { var k = new byte[256]; k[0x11] = k[0xA2] = 0x80; SetKeyboardState(k); Key(w, System.Windows.Input.Key.B); SetKeyboardState(new byte[256]); Pump(100); w.UpdateLayout(); }
        double X(FrameworkElement e) => e.TranslatePoint(new(0, 0), w).X;
        void Away() { MoveMouse(w, w.ActualWidth / 2, 420); Pump(900); w.UpdateLayout(); }
        void Top() { MoveMouse(w, w.ActualWidth / 2, 420); MoveMouse(w, w.ActualWidth / 2, 0); Pump(350); w.UpdateLayout(); }
        void Edge() { MoveMouse(w, w.ActualWidth / 2, 420); MoveMouse(w, 2, 420); Pump(500); w.UpdateLayout(); }
        bool ListBar() => w.TopBar.IsVisible && Grid.GetRow(w.TopBar) == 0;
        bool ViewBar() => w.ViewBar.IsVisible && w.View.Margin.Top == w.ViewBar.ActualHeight;
        bool ListSide() => w.Side.IsVisible && w.Side.Parent == w.Browser && Grid.GetColumn(w.Side) == 0;
        bool ViewSide() => w.Side.IsVisible && w.Viewer.Margin.Left == w.Side.Width && Math.Abs(X(w.View) - w.Side.Width) < 1 && X(w.Side) == 0;
        void Go(int at) { if (at == 0) w.RestoreWindow(); else if (at == 1) { w.RestoreWindow(); Pump(200); w.Maximize(); } else if (!w.CoverOn) w.ToggleFull(); Pump(400); w.UpdateLayout(); }
        string[] names = ["窓", "最大化", "全画面"];

        for (int at = 0; at < 3; at++)
        {
            string n = names[at] + ": ";
            Go(at); Away();
            Check(n + "はじめは、フォルダ一覧だけ固定", !w.TopBar.IsVisible && ListSide());
            Top();
            bool seen = w.BarPinBtn.IsVisible; Press(w.BarPinBtn); Away();
            Check(n + "一覧で、上のバーのピンが出ていて、固定できる", seen && ListBar());
            if (at > 0)
            {
                Shot(w, "95-pin-bar-" + at);
                double corner = w.WinBtns.TranslatePoint(new(w.WinBtns.ActualWidth, 0), w).X;
                Check(n + "窓のボタンは、右上の角のまま", Math.Abs(corner - w.ActualWidth) < 1 && X(w.BarPinBtn) < X(w.WinBtns), $"{corner:0}/{w.ActualWidth:0}");
            }
            Press(w.PinBtn); Away();
            bool gone = !w.Side.IsVisible; Edge();
            seen = w.PinBtn.IsVisible; Press(w.PinBtn); Away();
            Check(n + "一覧で、フォルダ一覧の固定を外して、また固定できる", gone && seen && ListSide());
            w.Photos.EnsureVisible(5, false); // 戻るときは見ていた写真まで動くので、先に見える位置へ
            double grid = w.Photos.ActualWidth, offset = w.Photos.Offset;
            w.OpenViewer(5); Until(() => w.View.ScreenReady); Away();
            Check(n + "1枚表示: 上のバーは一覧と同じく固定、フォルダ一覧は固定なし", ViewBar() && w.ViewPinBtn.IsVisible && !w.Side.IsVisible && w.Viewer.Margin.Left == 0);
            string photo = w.ViewName.Text; double wide = w.View.ActualWidth;
            Edge();
            seen = w.PinBtn.IsVisible; Press(w.PinBtn); Away();
            Check(n + "1枚表示: フォルダ一覧のピンが出ていて、写真に重ねず固定できる", seen && ViewSide() && Math.Abs(w.View.ActualWidth - (wide - w.Side.Width)) < 1 && w.View.IsFit && w.ViewName.Text == photo, $"{wide:0} → {w.View.ActualWidth:0}");
            MoveMouse(w, w.Side.Width + 60, 420); Pump(300);
            bool prev = w.PrevBtn.IsHitTestVisible && !w.NextBtn.IsHitTestVisible; MoveMouse(w, 100, 420); Pump(300);
            Check(n + "1枚表示: 左の矢印は、写真の左端に寄せたときだけ", prev && !w.PrevBtn.IsHitTestVisible);
            Shot(w, "96-pin-view-" + at);
            CtrlB(); Away();
            bool off = !w.Side.IsVisible && w.View.ActualWidth == wide; CtrlB();
            Check(n + "1枚表示: Ctrl+Bでも切り替わる", off && ViewSide());
            Key(w, System.Windows.Input.Key.Right); Until(() => w.View.ScreenReady); Key(w, System.Windows.Input.Key.Left); Pump(100);
            Check(n + "1枚表示: 固定したまま前後へ進める", ViewSide() && w.ViewName.Text == photo);
            w.CloseViewer(); Away();
            Check(n + "一覧に戻っても、並びと固定はそのまま", ListSide() && ListBar() && w.Photos.ActualWidth == grid && w.Photos.Offset == offset, $"{grid:0}/{w.Photos.ActualWidth:0} {offset:0}/{w.Photos.Offset:0}");
            Press(w.BarPinBtn);
            bool held = w.BarShown; Away();
            Check(n + "外すと、離れるまで見せてから隠れる", held && !w.TopBar.IsVisible);
            w.OpenViewer(5); CtrlB(); w.CloseViewer(); Away(); // 次の画面を、はじめの状態から確かめる
        }

        // どの画面で変えても、ほかの画面でも同じになる
        Go(0); Top(); Press(w.BarPinBtn); Away();
        Go(1); bool max = ListSide() && ListBar(); Go(2);
        Check("固定して見えているものは、端に寄せる案内に出さない", w.ToastPanel.Children.OfType<TextBlock>().Select(t => t.Text).ToArray() is { Length: > 0 } hints && !hints.Contains("メニュー") && !hints.Contains("フォルダ"));
        Check("窓で固定すると、最大化と全画面でも固定", max && ListSide() && ListBar());
        Press(w.PinBtn); Away(); Go(1); max = !w.Side.IsVisible; Go(0);
        Check("全画面で外すと、窓と最大化でも外れる", max && !w.Side.IsVisible && ListBar());
        CtrlB();

        // 1枚表示から全画面にしても、固定は変わらない
        w.OpenViewer(5); Until(() => w.View.ScreenReady); CtrlB(); Away();
        bool window = ViewSide() && ViewBar();
        w.ToggleFull(); Pump(400); Away();
        Check("1枚表示のまま全画面にしても、固定は同じ", window && ViewSide() && ViewBar());
        CtrlB(); w.ToggleFull(); Pump(400); Away();
        Check("1枚表示でも、全画面で外すと窓でも外れる", !w.Side.IsVisible && w.Viewer.Margin.Left == 0 && ViewBar());
        CtrlB(); w.Width = 640; Pump(400); w.UpdateLayout();
        Check("いちばん狭い窓で両方固定しても、ボタンが切れない", w.ViewPinBtn.TranslatePoint(new(w.ViewPinBtn.ActualWidth, 0), w).X <= w.ActualWidth && w.ZoomBtn.TranslatePoint(new(0, 0), w.ViewBar).X > 44, $"{w.ZoomBtn.TranslatePoint(new(0, 0), w.ViewBar).X:0}");
        Shot(w, "97-pin-narrow");
        w.Width = 1360; Pump(300);
        w.ShowOnly(root); Pump(300); w.UpdateLayout();
        Check("固定した一覧から「このフォルダだけ表示」で、その一覧へ戻る", !w.ViewerOpen && ListSide());
        w.Close(); Pump(200);
        Check("設定を保存", Settings.Load() is { Sidebar: true, ViewSidebar: true, TopBarPinned: true });
        // 画面ごとに覚えていた版の設定が残っていても、窓の固定を引き継ぐ
        var file = Path.Combine(Settings.DataDir, "settings.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"Sidebar\"", "\"SidebarMax\": false, \"SidebarFull\": false, \"TopBarPinnedFull\": false, \"Sidebar\""));
        w = Open(); Until(() => !w.Busy, 60000); w.ToggleFull(); Pump(400); w.UpdateLayout();
        Check("次に開いたときも覚えている", ListSide() && ListBar());
        w.Close();
    }

    /// <summary>左端から引き出すフォルダ一覧。</summary>
    static void SideTab(string root)
    {
        Console.WriteLine("-- 左端のフォルダ一覧");
        var w = Open();
        w.AddRoots([root]);
        Until(() => !w.Busy, 60000);
        w.ToggleTile(); w.UpdateLayout();
        void Pin() => w.PinBtn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        double docked = w.Photos.ActualWidth;
        MoveMouse(w, 500, 300); MoveMouse(w, 0, 300); Pump(300);
        Check("固定中は端に触れても変わらない", !w.SideShown && w.Side.IsVisible && w.Photos.ActualWidth == docked);

        MoveMouse(w, 250, 24); Pin(); w.UpdateLayout();
        Check("ピンを外すと、離れるまで重ねて見せる", w.SideShown && w.Photos.ActualWidth == docked + 280);
        MoveMouse(w, 700, 300); Pump(900);
        Check("離れると隠れる", !w.SideShown && !w.Side.IsVisible);
        foreach (var full in new[] { false, true })
        {
            string at = full ? "全画面: " : "通常: ";
            if (full) { w.ToggleFull(); Pump(300); }
            double wide = w.Photos.ActualWidth;
            MoveMouse(w, 300, 300); MoveMouse(w, 2, 300); MoveMouse(w, 300, 300); Pump(250);
            Check(at + "通り過ぎただけでは出ない", !w.SideShown);
            MoveMouse(w, 2, 300); bool slid = Until(() => w.SideShown && w.SideShift.X == 0, 3000); // 混んでいると、滑り出しもゆっくりになる
            Check(at + "左端に当てると出る", slid && w.Photos.ActualWidth == wide, $"写真の幅 {w.Photos.ActualWidth:0}");
            Shot(w, full ? "41-side-full" : "40-side");
            MoveMouse(w, 200, 200); Pump(900);
            Check(at + "一覧の上にいる間は残る", w.SideShown);
            w.ShowOnly(((FolderRow)w.FolderList.Items[2]!).Path!); Pump(100);
            Check(at + "重ねたまま絞り込める", w.SideShown && w.Photos.Items.Count is > 0 and < 60, w.CountText.Text);
            w.RestoreChecks();
            MoveMouse(w, 700, 300); Pump(900);
            Check(at + "離れると隠れる", !w.SideShown && !w.Side.IsVisible);
        }
        w.LeftAt(new(-300, 400)); w.TestPointer = new(5000, 400); Pump(250);
        Check("左の画面へ通り抜けても出る", w.SideShown);
        Pump(1100);
        Check("戻ってこなければ隠れる", !w.SideShown);
        w.LeftAt(new(300, -5));
        Check("左以外から出ても反応しない", !w.SideShown);
        MoveMouse(w, 700, 300); MoveMouse(w, 2, 300); Pump(300); MoveMouse(w, 250, 24); Pin(); w.UpdateLayout();
        Check("全画面でも固定できる", !w.SideShown && w.Side.IsVisible && Grid.GetColumn(w.Side) == 0);
        Key(w, System.Windows.Input.Key.Escape); Pump(200);
        Check("F11の全画面は、一覧のEscで終わる", !w.FullOn);
        Check("全画面で固定すると、通常の窓でも固定", w.Side.IsVisible && Grid.GetColumn(w.Side) == 0);
        Pin();
        w.Close();
        Check("設定を保存", !Settings.Load().Sidebar);
    }

    /// <summary>全画面の1枚表示は写真だけ。必要なものは端から出す。外した写真は勝手に切り替えない。</summary>
    static void ViewFull(string root)
    {
        Console.WriteLine("-- 全画面の1枚表示");
        var w = Open();
        w.AddRoots([root]);
        Until(() => !w.Busy, 60000);
        w.ToggleTile(); w.UpdateLayout();
        bool Arrow(Button b) => b.IsVisible && b.IsHitTestVisible;
        FolderRow All() => (FolderRow)w.FolderList.Items[0]!;
        void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

        w.TestPointer = new(600, 400);
        w.OpenViewer(5); Until(() => w.View.ScreenReady); MoveMouse(w, 620, 420); Pump(300);
        Check("窓でも、動かしただけでは何も出ない", !w.ViewBar.IsVisible && !Arrow(w.PrevBtn) && !Arrow(w.NextBtn));
        MoveMouse(w, 620, 6); Pump(400);
        Check("窓でも上端でバーが出る", w.ViewBar.IsVisible && w.ViewShift.Y == 0 && w.View.ActualHeight == w.Viewer.ActualHeight);
        MoveMouse(w, 620, 420); Pump(900);
        Check("窓でも離れると隠れる", !w.ViewBar.IsVisible);
        MoveMouse(w, w.View.ActualWidth - 40, 420); Pump(200);
        Check("窓でも右へ寄せると右の矢印だけ", Arrow(w.NextBtn) && !Arrow(w.PrevBtn));
        MoveMouse(w, 2, 420); Pump(400);
        Check("窓でも左端でフォルダ一覧が出る", w.SideShown && !Arrow(w.PrevBtn));
        MoveMouse(w, 620, 420); Pump(900);
        Check("窓でも離れるとフォルダ一覧が隠れる", !w.SideShown && !w.Side.IsVisible);

        w.ToggleFull(); Pump(400);
        double wide = w.View.ActualWidth, high = w.View.ActualHeight;
        Check("全画面にすると写真だけ", !w.ViewBar.IsVisible && !Arrow(w.PrevBtn) && !Arrow(w.NextBtn) && !w.SideShown);
        MoveMouse(w, wide / 2, high / 2); MoveMouse(w, wide / 2 + 60, high / 2 + 60); Pump(300);
        Check("動かしただけでは何も出ない", !w.ViewBar.IsVisible && !Arrow(w.PrevBtn) && !Arrow(w.NextBtn));
        Shot(w, "70-immersed");
        MoveMouse(w, wide / 2, 0); Pump(400);
        Check("上端でバーが出る", w.ViewBar.IsVisible && w.ViewShift.Y == 0);
        Shot(w, "71-top");
        double Right(FrameworkElement b) => b.TranslatePoint(new(b.ActualWidth, 0), w).X;
        double[] ViewAt() => [Right(w.ExifBtn), Right(w.InfoBtn), Right(w.ZoomSlider), Right(w.ViewLookBtn), Right(w.ViewFullBtn)];
        double[] viewAt = ViewAt();
        bool Same(double[] a, double[] b) => a.Zip(b).All(x => Math.Abs(x.First - x.Second) < 1);
        double full = Right(w.ViewFullBtn), win = Right(w.ViewWinBtns), tall = w.ViewBar.ActualHeight;
        w.ToggleInfo(); Pump(300); w.UpdateLayout();
        Check("情報パネルを開いても、バーのボタンは動かない", Right(w.ViewFullBtn) == full && Right(w.ViewWinBtns) == win && Math.Abs(Right(w.NextBtn) - (w.View.ActualWidth - 12)) < 1);
        Shot(w, "75-top-info");
        w.ToggleInfo(); Pump(300);
        MoveMouse(w, wide / 2, 30);
        Until(() => w.View.ScreenReady);
        bool atFit = w.View.IsFit && w.ZoomSlider.Value == w.ZoomSlider.Minimum;
        w.ZoomSlider.Value = 0; Until(() => w.View.FullReady); Pump(500);
        bool actual = !w.View.IsFit && Math.Abs(w.View.ZoomPercent - 100) < .1 && (string)w.ZoomBtn.Content == "100%";
        w.View.ZoomTo(2); Pump(500);
        bool follows = Math.Abs(w.ZoomSlider.Value - Math.Log(2)) < .001;
        w.ZoomSlider.Value = w.ZoomSlider.Minimum; Pump(600);
        Check("スライダーで拡大でき、ほかの拡大とも連動する", atFit && actual && follows && w.View.IsFit, $"{atFit} {actual} {follows} {w.View.IsFit}");
        Press(w.ViewLookBtn); Pump(300); MoveMouse(w, wide / 2, high / 2); Pump(900);
        Check("パレットは一覧と同じ中身。開いている間はバーが残る", w.Look.IsOpen && w.GapSlider.IsVisible && w.DarkOpt.IsVisible && w.ViewBar.IsVisible && w.Look.PlacementTarget == w.ViewLookBtn);
        var panel = (FrameworkElement)w.Look.Child;
        var bmp = new RenderTargetBitmap((int)panel.ActualWidth, (int)panel.ActualHeight, 96, 96, PixelFormats.Pbgra32); bmp.Render(panel);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp)); using (var fs = File.Create(Path.Combine(_work, "79-view-panel.png"))) png.Save(fs);
        double gap = w.GapSlider.Value;
        w.GapSlider.Value = 20; Pump(100);
        Check("1枚表示から線の太さを変えても、写真はそのまま", w.ViewerOpen && w.GapLabel.Text == "20 px" && w.View.IsFit && w.View.Shown != null && w.View.ActualWidth == wide);
        w.GapSlider.Value = gap;
        w.Look.IsOpen = false;
        MoveMouse(w, wide / 2, 0); Pump(300);
        MoveMouse(w, wide / 2, 40); Pump(900);
        Check("バーの上にいる間は残る", w.ViewBar.IsVisible);
        MoveMouse(w, wide / 2, high / 2); Pump(900);
        Check("離れると隠れる", !w.ViewBar.IsVisible);
        MoveMouse(w, wide - 60, high / 2); Pump(300);
        Check("右へ寄せると右の矢印だけ", Arrow(w.NextBtn) && !Arrow(w.PrevBtn));
        MoveMouse(w, 80, high / 2); Pump(300);
        Check("左へ寄せると左の矢印だけ", Arrow(w.PrevBtn) && !Arrow(w.NextBtn) && !w.SideShown);
        Shot(w, "72-arrow");
        MoveMouse(w, 2, high / 2); Pump(500);
        Check("左端でフォルダ一覧が重なって出る", w.SideShown && w.SideShift.X == 0 && w.View.ActualWidth == wide && !Arrow(w.PrevBtn) && w.PinBtn.IsVisible && w.Side.TranslatePoint(new(0, 0), w).X == 0);
        Check("フォルダ一覧が写真より手前にある", w.InputHitTest(new Point(140, high / 2)) is Visual hit && w.Side.IsAncestorOf(hit));
        Shot(w, "73-side");

        // 見ている写真を外す
        string name = w.ViewName.Text;
        var photo = w.Photos.Items[5]; int total = w.Photos.Items.Count;
        string next = w.Photos.Items.Skip(6).First(p => !Library.IsUnder(p.Path, photo.Dir)).Name, prev = w.Photos.Items.Take(5).LastOrDefault(p => !Library.IsUnder(p.Path, photo.Dir))?.Name ?? "";
        w.SetFolderVisible(new FolderRow { Name = "x", Path = photo.Dir }, false); Pump(300);
        Check("外しても、そのまま黒い画面で知らせる", w.ViewerOpen && w.View.Shown == null && w.ViewError.Text == "写真がありません" && w.ViewName.Text == name && !w.ExifBox.IsVisible && w.SideShown, w.ViewError.Text);
        Shot(w, "74-gone");
        w.SetFolderVisible(new FolderRow { Name = "x", Path = photo.Dir }, true);
        Check("戻すと、同じ写真がまた出る", Until(() => w.View.ScreenReady) && w.ViewName.Text == name && w.ViewError.Text == "" && w.Photos.Items.Count == w.LibraryCount, $"{name} → {w.ViewName.Text} [{w.ViewError.Text}] {w.Photos.Items.Count}枚 (全 {w.LibraryCount}、はじめ {total})");
        w.SetFolderVisible(new FolderRow { Name = "x", Path = photo.Dir }, false);
        Key(w, System.Windows.Input.Key.Right); Until(() => w.View.ScreenReady);
        Check("右で、外した写真を飛ばして次へ", w.ViewName.Text == next && w.ViewError.Text == "", $"{name} → {w.ViewName.Text} / {next}");
        w.SetFolderVisible(new FolderRow { Name = "x", Path = photo.Dir }, true);
        w.OpenViewer(5);
        w.SetFolderVisible(new FolderRow { Name = "x", Path = photo.Dir }, false);
        Key(w, System.Windows.Input.Key.Left); Pump(200);
        Check("左で、外した写真を飛ばして前へ", prev == "" ? w.ViewName.Text == name : w.ViewName.Text == prev, $"{name} → {w.ViewName.Text} / {prev}");
        w.SetFolderVisible(All(), true); w.OpenViewer(5); Until(() => w.View.ScreenReady); string again = w.ViewName.Text;
        w.SetFolderVisible(All(), false); Pump(100);
        Key(w, System.Windows.Input.Key.Right); Key(w, System.Windows.Input.Key.Left); Key(w, System.Windows.Input.Key.Home); Key(w, System.Windows.Input.Key.End);
        w.View.ToggleActual(); w.ToggleExif(); w.ToggleExif(); w.ToggleInfo(); w.ToggleInfo(); Pump(100);
        Check("全部外しても、開いたまま止まらない", w.ViewerOpen && w.View.Shown == null && w.Photos.Items.Count == 0 && !w.PrevBtn.IsVisible && !w.NextBtn.IsVisible);
        w.SetFolderVisible(All(), true); Pump(300);
        Check("全部戻すと写真も戻る", Until(() => w.View.ScreenReady) && w.ViewName.Text == again && w.Photos.Items.Count == w.LibraryCount, $"{again} → {w.ViewName.Text} / {w.Photos.Items.Count}枚 (全 {w.LibraryCount}、はじめ {total})");
        MoveMouse(w, wide / 2, high / 2); Pump(900);
        Check("離れるとフォルダ一覧も隠れる", !w.SideShown && !w.Side.IsVisible);

        // 一覧へ戻る
        MoveMouse(w, 2, high / 2); Pump(500);
        w.ShowOnly(Path.Combine(root, "2024")); Pump(200);
        Check("「このフォルダだけ表示」で、その一覧へ戻る", !w.ViewerOpen && w.TitleText.Text == "2024" && w.Side.Parent == w.Browser && w.PinBtn.Visibility == Visibility.Visible);
        w.RestoreChecks();

        // 一覧で固定したまま写真を開く
        if (!w.FullOn) { w.ToggleFull(); Pump(400); }
        MoveMouse(w, 700, 0); Pump(400); w.UpdateLayout();
        Check("一覧と1枚表示で、バーの高さとボタンの位置が同じ", w.BarShown && Math.Abs(Right(w.FullBtn) - full) < 1 && Math.Abs(Right(w.WinBtns) - win) < 1 && Math.Abs(w.TopBar.ActualHeight - tall) < 1, $"{Right(w.FullBtn):0}/{full:0} {Right(w.WinBtns):0}/{win:0} {w.TopBar.ActualHeight}/{tall}");
        Shot(w, "76-list-bar");
        double[] listAt = [Right(w.GridExifBtn), Right(w.GridInfoBtn), Right(w.SizeSlider), Right(w.LookBtn), Right(w.FullBtn)];
        MoveMouse(w, 700, 300); Pump(900); w.UpdateLayout();
        double grid = w.Photos.ActualWidth, offset = w.Photos.Offset;
        MoveMouse(w, wide / 2, high / 2);
        w.OpenViewer(3); Pump(300);
        Check("一覧でフォルダ一覧を固定していても、1枚表示は写真だけ", !w.SideShown && !w.ViewBar.IsVisible && w.View.ActualWidth == wide);
        MoveMouse(w, 2, high / 2); Pump(500); w.UpdateLayout();
        Check("裏の一覧の並びは動かない", w.SideShown && w.Photos.ActualWidth == grid, $"{grid} / {w.Photos.ActualWidth}");
        Key(w, System.Windows.Input.Key.Escape); Pump(300); w.UpdateLayout();
        Check("戻ると固定で出る", !w.ViewerOpen && w.Side.IsVisible && Grid.GetColumn(w.Side) == 0 && w.Photos.ActualWidth == grid && w.Photos.Offset == offset, $"{offset} / {w.Photos.Offset}");
        w.OpenViewer(3); Pump(100); w.RestoreWindow(); Pump(400); MoveMouse(w, 500, 300); Pump(200);
        Check("窓に戻しても、写真だけのまま", w.ViewerOpen && !w.FullOn && !w.ViewBar.IsVisible);
        MoveMouse(w, 500, 6); Pump(400); w.UpdateLayout();
        Shot(w, "77-window-bar");
        var inWindow = ViewAt(); w.CloseViewer(); MoveMouse(w, 600, 0); Pump(400); w.UpdateLayout();
        double[] ListAt() => [Right(w.GridExifBtn), Right(w.GridInfoBtn), Right(w.SizeSlider), Right(w.LookBtn), Right(w.FullBtn)];
        Check("Exif・スライダー・パレット・全画面の位置が、一覧と同じ", Same(viewAt, listAt) && Same(inWindow, ListAt()), $"全画面 {string.Join(",", viewAt.Select(x => $"{x:0}"))} / {string.Join(",", listAt.Select(x => $"{x:0}"))}  窓 {string.Join(",", inWindow.Select(x => $"{x:0}"))} / {string.Join(",", ListAt().Select(x => $"{x:0}"))}");
        MoveMouse(w, 600, 400); w.OpenViewer(5); Pump(300);
        w.Width = 760; Pump(400); MoveMouse(w, 400, 6); Pump(400); w.UpdateLayout();
        Check("狭い窓でもボタンが切れない", Right(w.ViewFullBtn) <= w.ViewBar.ActualWidth && w.ZoomBtn.TranslatePoint(new(0, 0), w).X > 48);
        Shot(w, "78-narrow-bar");
        w.CloseViewer(); w.Close();
    }

    /// <summary>一覧と1枚表示で、同じ操作が同じ結果になる。</summary>
    static void Same(string root)
    {
        Console.WriteLine("-- 一覧と1枚表示の揃い");
        var w = Open();
        w.AddRoots([root]);
        Until(() => !w.Busy, 60000);
        w.TestPointer = new(700, 400);
        void Esc() { Key(w, System.Windows.Input.Key.Escape); Pump(250); w.UpdateLayout(); }
        string Info(StackPanel p) => p.Children.OfType<TextBlock>().ElementAtOrDefault(1)?.Text ?? "";
        bool Hint() => w.ListInfoPanel.Children.Count == 1;
        void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

        // 情報パネル
        double wide = w.Photos.ActualWidth;
        Key(w, System.Windows.Input.Key.I); Pump(400); w.UpdateLayout();
        Check("一覧でもIで情報パネルが出る", w.ListInfo.IsVisible && Math.Abs(w.Photos.ActualWidth - (wide - 290)) < 1 && Hint(), $"{wide} → {w.Photos.ActualWidth} {w.ListInfoPanel.Children.Count}");
        w.Photos.Hover(2); Pump(30); w.Photos.Hover(3); Pump(30);
        Check("通り過ぎただけでは変わらない", Hint());
        Until(() => !Hint(), 3000);
        Check("止まると、乗せた写真の情報が出る", Info(w.ListInfoPanel) == w.Photos.Items[3].Name && w.ListInfoPanel.Children.Count >= 8, Info(w.ListInfoPanel));
        Shot(w, "90-list-info");
        w.Photos.Hover(-1); Pump(400);
        Check("離れて、青い枠もなければ空になる", Hint());
        w.OpenViewer(5); Until(() => w.View.ScreenReady); Pump(200); w.UpdateLayout();
        Check("1枚表示にしても、出たまま", w.Info.IsVisible && Info(w.InfoPanel) == w.Photos.Items[5].Name);
        double left = w.Info.TranslatePoint(new(0, 0), w).X, line = w.InfoPanel.TranslatePoint(new(0, 0), w).Y;
        Key(w, System.Windows.Input.Key.Right); Esc(); Pump(300);
        Check("1枚表示の案内は、一覧に残らない", w.ToastBox.Opacity < .05);
        Check("一覧に戻っても出たままで、見ていた写真の情報", !w.ViewerOpen && w.ListInfo.IsVisible && Info(w.ListInfoPanel) == w.Photos.Items[6].Name, Info(w.ListInfoPanel));
        Check("パネルの位置も同じ", w.ListInfo.TranslatePoint(new(0, 0), w).X == left && Math.Abs(w.ListInfoPanel.TranslatePoint(new(0, 0), w).Y - line) < 1, $"{line} {w.ListInfoPanel.TranslatePoint(new(0, 0), w).Y}");
        w.Photos.Hover(1); Pump(400);
        Check("枠があっても、乗せた写真を優先する", Info(w.ListInfoPanel) == w.Photos.Items[1].Name);
        w.Photos.Hover(-1); Pump(400);
        Check("離れると、枠の写真に戻る", Info(w.ListInfoPanel) == w.Photos.Items[6].Name);
        Key(w, System.Windows.Input.Key.Right); Pump(400);
        Check("矢印キーで選んだ写真に変わる", Info(w.ListInfoPanel) == w.Photos.Items[7].Name);
        w.Width = 800; Pump(400); w.UpdateLayout();
        Check("狭い窓では、一覧のパネルを隠す", !w.ListInfo.IsVisible);
        Shot(w, "91-list-narrow");
        w.Width = 1360; Pump(500); w.UpdateLayout();
        Check("広げると、また出る", w.ListInfo.IsVisible && Info(w.ListInfoPanel) == w.Photos.Items[7].Name);

        // Esc: 検索 → 枠 → 何もしない
        w.Photos.Current = w.Photos.IndexOf(w.Photos.Items.First(p => p.Name == "DSC_0003.jpg").Path);
        w.Search.Text = "DSC_0003"; Pump(400);
        int hit = w.Photos.Items.Count; Esc();
        bool first = hit < 20 && w.Search.Text == "" && w.Photos.Items.Count > 50 && w.Photos.Current >= 0; Esc();
        bool second = w.Photos.Current == -1; Pump(200);
        Check("Escで検索、次に枠を外す", first && second && Hint(), $"{hit} {first} {second}");
        double size = w.ActualWidth; Esc();
        Check("外すものがなければ、何もしない", !w.FullOn && w.ActualWidth == size);
        w.Maximize(); Pump(400); Esc(); Esc();
        Check("広げた窓は、Escでは縮まない", w.FullOn && !w.CoverOn);
        w.RestoreWindow(); Pump(300);
        Key(w, System.Windows.Input.Key.F); Pump(400);
        Check("一覧でもFで全画面", w.CoverOn);
        Key(w, System.Windows.Input.Key.Right); Pump(200);
        bool ring = w.Photos.Ringed >= 0; Esc();
        bool stays = w.CoverOn && w.Photos.Ringed < 0; Esc();
        Check("全画面では、枠を外してから、全画面を終える", ring && stays && !w.FullOn, $"{ring} {stays} {w.FullOn}");

        // 固定
        MoveMouse(w, 600, 6); Pump(300); Press(w.BarPinBtn); MoveMouse(w, 600, 400); Pump(700); w.UpdateLayout();
        double at = w.BarPinBtn.TranslatePoint(new(0, 0), w).X, y = w.ListInfoPanel.TranslatePoint(new(0, 0), w).Y;
        w.OpenViewer(5); Until(() => w.View.ScreenReady); Pump(900); w.UpdateLayout();
        Check("固定したバーは、1枚表示でも出たまま", w.ViewBar.IsVisible && w.ViewBar.ActualHeight == w.TopBar.ActualHeight && Math.Abs(w.ViewPinBtn.TranslatePoint(new(0, 0), w).X - at) < 1, $"{w.ViewBar.ActualHeight}/{w.TopBar.ActualHeight}");
        Check("写真は、固定したバーの下に収まる", w.View.TranslatePoint(new(0, 0), w.Viewer).Y == w.ViewBar.ActualHeight && w.View.IsFit && w.View.VisibleRect.Top >= -1);
        Check("固定中も、情報の位置が同じ", Math.Abs(w.InfoPanel.TranslatePoint(new(0, 0), w).Y - y) < 1, $"{y} {w.InfoPanel.TranslatePoint(new(0, 0), w).Y}");
        Shot(w, "92-view-pinned");
        w.ToggleFull(); Pump(400); w.UpdateLayout();
        Check("窓で固定すると、全画面でも出たまま", w.ViewBar.IsVisible && Math.Abs(w.View.ActualHeight - (w.Viewer.ActualHeight - w.ViewBar.ActualHeight)) < 1, $"{w.View.ActualHeight}/{w.Viewer.ActualHeight}");
        w.ToggleFull(); Pump(400);
        MoveMouse(w, 600, 20); Press(w.ViewPinBtn); w.UpdateLayout();
        Check("1枚表示でも固定を外せて、離れるまで見せる", w.ViewBar.IsVisible && w.View.ActualHeight == w.Viewer.ActualHeight);
        MoveMouse(w, 600, 400); Pump(900);
        Check("その後は隠れる", !w.ViewBar.IsVisible);
        w.CloseViewer(); w.UpdateLayout();
        Check("一覧でも外れている", !w.TopBar.IsVisible);

        // 右クリック
        string[] Menu(ContextMenu m) => m.Items.OfType<MenuItem>().Select(i => (string)i.Header).ToArray();
        Check("右クリックの項目が同じ", Menu(w.Photos.ContextMenu).SequenceEqual(Menu(w.View.ContextMenu)), string.Join(" / ", Menu(w.View.ContextMenu)));
        w.Close();
        Check("設定を保存", Settings.Load() is { ShowInfo: true, TopBarPinned: false });
        w = Open(); Until(() => !w.Busy, 60000); w.UpdateLayout();
        Check("次に開いたときも、一覧にパネルが出ている", w.ListInfo.IsVisible);
        w.Close();
    }

    /// <summary>全画面の上端メニューと、一覧に重ねるExif。</summary>
    static void WallMenu(string root)
    {
        Console.WriteLine("-- 全画面の上端メニューとExif");
        var w = Open();
        w.AddRoots([root]);
        Until(() => !w.Busy, 60000);
        w.ToggleTile();
        w.Photos.ScrollTo(w.Photos.MaxOffset * 0.4, false);
        Key(w, System.Windows.Input.Key.E);
        Check("Eで一覧にExif", w.Photos.ShowExif && !w.ViewerOpen);
        Shot(w, "30-tile-exif");
        w.ToggleFull(); Pump(300);
        double wide = w.Photos.ActualWidth, high = w.Photos.ActualHeight;
        Check("最初はメニューなし", !w.BarShown && !w.TopBar.IsVisible);
        MoveMouse(w, wide / 2, 300); Pump(50);
        Check("途中を動かしても出ない", !w.BarShown);
        MoveMouse(w, wide / 2, 0); Pump(50);
        Check("上端に触れると出る", w.BarShown);
        Shot(w, "31-wall-menu");
        Check("写真の並びは動かない", w.Photos.ActualWidth == wide && w.Photos.ActualHeight == high);
        MoveMouse(w, wide / 2, 30); Pump(1000);
        Check("メニューの上にいる間は残る", w.BarShown);
        w.OpenLook(System.Windows.Controls.Primitives.PlacementMode.Bottom);
        MoveMouse(w, wide / 2, 400); Pump(900);
        Check("調整パネルを開いている間は残る", w.BarShown);
        w.Look.IsOpen = false;
        MoveMouse(w, wide / 2, 401); Pump(1000);
        Check("離れると隠れる", !w.BarShown && !w.TopBar.IsVisible);
        w.StepSize(1, new(wide / 2, high / 2)); w.StepSize(1, new(wide / 2, high / 2)); w.StepSize(1, new(wide / 2, high / 2));
        Pump(2600);
        Shot(w, "32-wall-large");
        w.SizeSlider.Value = Math.Log(w.Photos.ActualWidth / 2);
        Pump(1500);
        Shot(w, "34-wall-two");
        MoveMouse(w, wide / 2, 0); Pump(100);
        w.OpenViewer(3); MoveMouse(w, wide / 2, 400); w.CloseViewer(); Pump(100);
        Check("1枚表示から戻るとメニューは隠れている", !w.TopBar.IsVisible && w.FullOn);
        Key(w, System.Windows.Input.Key.Escape); Pump(200);
        double Top() => w.Photos.TranslatePoint(new(0, 0), (UIElement)w.Content).Y;
        w.UpdateLayout();
        Check("通常の窓でもメニューは隠れていて、写真が上端から並ぶ", !w.TopBar.IsVisible && Top() < 1);
        MoveMouse(w, 600, 300); MoveMouse(w, 600, 6); Pump(300); Until(() => w.BarShift.Y == 0, 3000);
        Check("通常: 上端に寄せると出る", w.BarShown && Top() < 1 && w.BarShift.Y == 0);
        Shot(w, "35-bar");
        MoveMouse(w, 600, 300); Pump(900);
        Check("通常: 離れると隠れる", !w.BarShown && !w.TopBar.IsVisible);
        w.TestPointer = new(600, -20); w.TopAt(new(600, -20)); Pump(900);
        Check("タイトルバーへ抜けても出て、そこにいる間は残る", w.BarShown);
        MoveMouse(w, 600, 300); Pump(900);
        void BarPin() => w.BarPinBtn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        MoveMouse(w, 600, 0); BarPin(); MoveMouse(w, 600, 300); Pump(900); w.UpdateLayout();
        Check("ピンで固定できる", w.TopBar.IsVisible && Grid.GetRow(w.TopBar) == 0 && w.BarShift.Y == 0 && Top() >= 55);
        MoveMouse(w, 600, 20); BarPin(); w.UpdateLayout();
        Check("外すと、離れるまで重ねて見せる", w.BarShown && Top() < 1);
        MoveMouse(w, 600, 300); Pump(900);
        Check("その後は隠れる", !w.TopBar.IsVisible);
        w.SizeSlider.Value = Math.Log(130); w.ToggleTile(); w.Photos.ScrollTo(300, false);
        Shot(w, "33-rows-exif");
        foreach (var on in new[] { true, false, true })
        {
            if (w.Photos.ShowExif != on) w.ToggleGridExif();
            var ms = new List<double>();
            for (int i = 0; i < 40; i++) { var t = Stopwatch.StartNew(); w.Photos.ScrollTo(i * 60, false); w.UpdateLayout(); ms.Add(t.Elapsed.TotalMilliseconds); Pump(1); }
            Console.WriteLine($"     スクロール1回の描画処理 Exif{(on ? "あり" : "なし")} 平均 {ms.Average():0.0}ms / 最大 {ms.Max():0.0}ms");
        }
        w.Close();
        Check("設定を保存", Settings.Load().GridExif);
    }

    /// <summary>全画面との行き来。途中の大きさが1度も現れないことを、窓に届く通知で確かめる。</summary>
    static void Full(string root)
    {
        Console.WriteLine("-- 全画面の切り替え");
        var w = Open();
        FullScreen.TestOffscreen = false;
        w.AddRoots([root]);
        Until(() => !w.Busy, 60000);
        w.Left = 60; w.Top = 40;
        w.ToggleTile();
        w.Title = "HitomeProbe";
        var sizes = new List<string>();
        var src = (System.Windows.Interop.HwndSource)PresentationSource.FromVisual(w)!;
        src.AddHook((IntPtr h, int m, IntPtr a, IntPtr l, ref bool handled) => { if (m == 5) { sizes.Add($"{(int)l & 0xFFFF}x{(int)l >> 16}"); } return IntPtr.Zero; });
        w.Photos.ScrollTo(w.Photos.MaxOffset * 0.5, false);
        Pump(700);
        (double, double, double, double, WindowState) Now() => (w.ActualWidth, w.ActualHeight, w.Left, w.Top, w.WindowState);
        var bounds = Now();
        double off = w.Photos.Offset;
        void Back(string how) => Check(how + "元の窓と位置に戻る", !w.FullOn && Visible(w) && bounds == Now() && Math.Abs(off - w.Photos.Offset) < 1, $"{bounds} → {Now()} / 一覧 {off:0} → {w.Photos.Offset:0}");
        bool Covers() => w.CoverOn && Math.Abs(w.ActualHeight - SystemParameters.PrimaryScreenHeight) < 0.1;
        double px = 1 / VisualTreeHelper.GetDpi(w).DpiScaleX;
        bool FitsWork() => !w.CoverOn && SystemParameters.WorkArea is var a && a.Height - w.ActualHeight is var gap && gap > -0.1 && gap < px + 0.1 && Math.Abs(a.Width - w.ActualWidth) < px + 0.1;
        for (int i = 0; i < 4; i++)
        {
            bool button = i % 2 == 1;
            sizes.Clear();
            if (button) SendMessage(src.Handle, 0x112, 0xF030, 0); else w.ToggleFull();
            Pump(700);
            string into = string.Join(" ", sizes);
            bool one = w.FullOn && sizes.Count == 1 && (button ? FitsWork() : Covers());
            sizes.Clear();
            if (button) w.RestoreWindow(); else w.ToggleFull();
            Pump(700);
            Check(button ? "最大化ボタン: 1回で広がり、1回で戻る" : "F11: 1回で広がり、1回で戻る", one && sizes.Count == 1, $"入る {into} / 戻る {string.Join(" ", sizes)}");
        }
        Back("");
        w.WindowState = WindowState.Maximized; Pump(700); // Win+↑ や上端へのドラッグに相当
        Check("ほかの方法で最大化しても、タイトルバーなしになる", w.FullOn && w.WindowState == WindowState.Normal && FitsWork(), $"高さ {w.ActualHeight / px:0}px / 画面 {SystemParameters.PrimaryScreenHeight / px:0}px");
        w.ToggleFull(); Pump(400);
        Check("最大化からF11で画面全部", Covers());
        Key(w, System.Windows.Input.Key.Escape); Pump(400);
        Check("Escで最大化に戻る", w.FullOn && FitsWork());
        MoveMouse(w, 600, 0); Pump(300);
        Check("上のバーに窓の操作が出る", w.BarShown && w.WinBtns.IsVisible && w.WinBtns.TranslatePoint(new(w.WinBtns.ActualWidth, 0), w) is var corner && Math.Abs(corner.X - w.ActualWidth) < 1 && corner.Y < 1);
        Shot(w, "50-full-buttons");
        MoveMouse(w, 600, 400); Pump(700);
        w.WindowState = WindowState.Minimized; Pump(500);
        w.WindowState = WindowState.Normal; Pump(500);
        Check("最小化して戻しても広いまま", w.FullOn && FitsWork(), $"{Now()}");
        w.RestoreWindow(); Pump(700);
        FullScreen.TestTaskbar = 96;
        w.Maximize(); Pump(400);
        Check("タスクバーを常に表示していれば、その分を空ける", Math.Abs(w.ActualHeight / px - (SystemParameters.PrimaryScreenHeight / px - 96)) < 1, $"高さ {w.ActualHeight / px:0}px");
        w.ToggleFull(); Pump(400);
        Check("F11ではタスクバーも覆う", Covers());
        w.ToggleFull(); Pump(400);
        Check("もう一度F11でタスクバーが戻る", w.FullOn && !Covers());
        FullScreen.TestTaskbar = 0;
        SendMessage(src.Handle, 0x1A, 0x2F, 0); Pump(400);
        Check("タスクバーの設定が変わったら合わせ直す", FitsWork());
        w.RestoreWindow(); Pump(700);
        Back("最大化から");
        w.OpenViewer(3); Pump(300);
        SendMessage(src.Handle, 0x112, 0xF030, 0); Pump(500);
        Shot(w, "51-viewer-buttons");
        Key(w, System.Windows.Input.Key.Escape); Pump(300);
        Check("1枚表示で広げたら、一覧に戻っても広いまま", !w.ViewerOpen && w.FullOn);
        w.OpenViewer(3); w.ToggleFull(); Pump(300);
        Key(w, System.Windows.Input.Key.Escape); Pump(300);
        Check("1枚表示のF11は、Escで最大化の1枚表示に戻る", w.ViewerOpen && w.FullOn && FitsWork());
        Key(w, System.Windows.Input.Key.Escape); Pump(300);
        w.Close();
        Check("広げたまま閉じると、元の大きさも一緒に覚える", Settings.Load() is { Maximized: true, Width: > 1300 and < 1400, Left: 60, Top: 40 }, $"{Settings.Load().Left},{Settings.Load().Top} {Settings.Load().Width}x{Settings.Load().Height}");
        w = new MainWindow { ShowInTaskbar = false, ShowActivated = false };
        w.Show(); Pump(700);
        Check("次は最初から広がっている", w.FullOn && FitsWork(), $"{Now()}");
        w.RestoreWindow(); Pump(700);
        Check("そこから元の窓に戻れて、窓が見えている", bounds == Now() && Visible(w), $"{bounds} → {Now()}");
        w.Close();
        Check("窓に戻して閉じたら、次は窓で開く", !Settings.Load().Maximized);

        // 小さい画面や、外されたモニターに置いていた場合
        bool Inside(MainWindow x) => SystemParameters.WorkArea is var a && x.Left > -10 && x.Top >= -0.1 && x.Left + x.ActualWidth < a.Right + 10 && x.Top + x.ActualHeight < a.Bottom + 10;
        foreach (var (name, left, top, width, height) in new[] { ("画面より大きい窓", double.NaN, double.NaN, 5000.0, 4000.0), ("右下にはみ出した窓", SystemParameters.PrimaryScreenWidth - 150, SystemParameters.PrimaryScreenHeight - 80, 1200.0, 800.0) })
        {
            var s = Settings.Load();
            (s.Left, s.Top, s.Width, s.Height) = (left, top, width, height);
            s.Save();
            w = new MainWindow { ShowInTaskbar = false, ShowActivated = false };
            w.Show(); Pump(300);
            Check(name + "は、画面に収めて開く", Inside(w), $"{w.Left:0},{w.Top:0} {w.ActualWidth:0}x{w.ActualHeight:0}");
            if (width > 4000) { w.Close(); continue; }
            w.Left = -20000; Pump(200);
            w.Maximize(); Pump(400);
            w.RestoreWindow(); Pump(400);
            Check("広げている間にモニターが外れても、窓は画面内に戻る", Inside(w) && Visible(w), $"{w.Left:0},{w.Top:0} {w.ActualWidth:0}x{w.ActualHeight:0}");
            w.Close();
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    /// <summary>WPFではなくWindowsから見て、表示されているか。</summary>
    static bool Visible(Window w) => IsWindowVisible(new System.Windows.Interop.WindowInteropHelper(w).Handle);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern bool CreateHardLink(string to, string from, IntPtr none);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr wp, IntPtr lp);

    static void Zoom(string root)
    {
        Console.WriteLine("-- 拡大の滑らかさ");
        var file = Path.Combine(root, "テスト", "noise.jpg");
        if (!File.Exists(file)) Samples.MakeNoise(file, 2272, 1704);
        var w = Open();
        w.AddRoots([root]);
        Until(() => !w.Busy, 60000);
        w.Width = SystemParameters.WorkArea.Width; w.Height = SystemParameters.WorkArea.Height; w.Left = 0; w.Top = 0;
        w.ToggleTile();
        w.Photos.RowHeight = 420;
        w.Title = "HitomeProbe";
        Pump(1500);
        w.OpenViewer(w.Photos.IndexOf(file));
        Until(() => w.View.ScreenReady);
        Pump(500);
        var times = new List<double>();
        var clock = Stopwatch.StartNew();
        TimeSpan last = default;
        var path = new List<double>();
        w.View.Moved += () => path.Add(w.View.ImageWidth);
        EventHandler h = (_, e) => { var t = ((RenderingEventArgs)e).RenderingTime; if (t != last) { last = t; times.Add(clock.Elapsed.TotalMilliseconds); } };
        for (int i = 0; i < 6; i++)
        {
            Pump(1200);
            times.Clear();
            int gc = GC.CollectionCount(2);
            CompositionTarget.Rendering += h;
            clock.Restart();
            w.View.ToggleActual();
            double call = clock.Elapsed.TotalMilliseconds;
            Pump(700);
            CompositionTarget.Rendering -= h;
            Check("行き過ぎず滑らか", path.Zip(path.Skip(1), (a, b) => (b - a) * (i % 2 == 0 ? 1 : -1)).All(d => d > -0.5), $"{path.Count}段階 / 最大の1歩 {path.Zip(path.Skip(1), (a, b) => Math.Abs(b - a)).Max() / Math.Abs(path[^1] - path[0]):P0}");
            path.Clear();
            var gaps = times.Prepend(0).Zip(times, (a, b) => b - a).ToArray();
            Console.WriteLine($"     {(i % 2 == 0 ? "拡大" : "戻す")} 呼び出し {call:0}ms / コマ間隔 最大 {gaps.Max():0}ms / GC {GC.CollectionCount(2) - gc} / {string.Join(" ", gaps.Take(16).Select(g => g.ToString("0")))}");
        }
        w.Close();
    }

    /// <summary>ホイールで素早く通り過ぎても、途中が黒くならず、止まった写真と一覧がすぐに出る。</summary>
    static void Fast(string work)
    {
        Console.WriteLine("-- 素早い移動");
        Process.GetCurrentProcess().ProcessorAffinity = 0xF; // 速いPCでも差が出るように
        var root = Path.Combine(work, "fast");
        Directory.CreateDirectory(root);
        var one = Path.Combine(root, "000.jpg");
        if (!File.Exists(one)) Samples.MakeNoise(one, 6000, 4000);
        const int all = 300;
        for (int i = 1; i < all; i++) if (Path.Combine(root, $"{i:000}.jpg") is var to && !File.Exists(to)) CreateHardLink(to, one, 0); // 中身は1枚分しか場所を取らない
        var w = Open();
        w.AddRoots([root]);
        Until(() => w.LibraryCount == all && !w.Busy, 90000); // 小さな画像も作り終えるまで待つ
        w.ToggleTile(); w.SizeSlider.Value = Math.Log(400); Pump(500);
        int black = 0, n = 0;
        void Run(int d) { black = n = 0; for (int i = 0; i < 150; i++) { w.Step(d); Pump(25); n++; if (w.View.Shown == null) black++; } }
        double Wait(Func<bool> f) { var sw = Stopwatch.StartNew(); return Until(f, 20000) ? sw.Elapsed.TotalMilliseconds : 99999; }
        w.OpenViewer(20); Until(() => w.View.ScreenReady); Pump(600);
        Run(1);
        double wait = Wait(() => w.View.ScreenReady);
        Check("素早く送っている間も、黒くならない", black <= n / 20, $"黒 {black} / {n}回");
        Check("止まった写真は、すぐにはっきり出る", wait < 1000, $"{wait:0}ms");
        Pump(500); Run(-1);
        wait = Wait(() => w.View.ScreenReady);
        Check("戻るときも同じ", black <= n / 20 && wait < 1000, $"黒 {black} / {n}回 {wait:0}ms");
        Pump(500); Run(1);
        w.SizeSlider.Value = w.SizeSlider.Minimum;
        w.CloseViewer(); w.UpdateLayout();
        int Holes() { int k = 0; for (double y = 5; y < w.Photos.ActualHeight; y += 40) for (double x = 5; x < w.Photos.ActualWidth; x += 40) if (w.Photos.HitTest(new(x, y)) is >= 0 and var i && w.Photos.Loader!.Get(w.Photos.Items[i], ThumbSize.Small) == null) k++; return k; }
        int first = Holes();
        wait = Wait(() => Holes() == 0);
        Check("素早く送ってすぐ一覧に戻っても、穴あきのままにならない", wait < 1000, $"はじめ {first}か所 → {wait:0}ms");
        Shot(w, "99-fast-list");
        w.Close();
    }

    /// <summary>拡大したまま写真を切り替える。</summary>
    static void KeepZoom(string work)
    {
        Console.WriteLine("-- 拡大の引き継ぎ");
        var root = Path.Combine(work, "keep");
        Directory.CreateDirectory(root);
        // 大きい写真2枚、縦長1枚、また大きい写真
        (string Name, int W, int H)[] files = [("a.jpg", 3000, 2000), ("b.jpg", 3000, 2000), ("c.jpg", 1000, 3000), ("d.jpg", 3000, 2000)];
        foreach (var f in files)
            if (!File.Exists(Path.Combine(root, f.Name))) Samples.MakeNoise(Path.Combine(root, f.Name), f.W, f.H);
        var w = Open();
        w.AddRoots([root]);
        Until(() => !w.Busy && w.Photos.Items.Count == 4, 60000);
        var names = w.Photos.Items.Select(p => p.Name).ToList();
        void Go(string name) { w.Step(names.IndexOf(name) - w.Photos.Current); Until(() => w.View.ScreenReady); Pump(100); }
        bool Near(Point a, Point b) => (a - b).Length < 0.002;
        w.OpenViewer(names.IndexOf("a.jpg"));
        Until(() => w.View.ScreenReady); Pump(200);
        w.View.ZoomTo(1, new Point(w.View.ActualWidth * 0.8, w.View.ActualHeight * 0.3));
        Until(() => w.View.FullReady); Pump(700);
        var at = w.View.Center;
        double zoom = w.View.ZoomPercent;
        Check("拡大できている", !w.View.IsFit && at.X > 0.5 && at.Y < 0.5, $"{zoom:0}% {at}");
        Go("b.jpg");
        Check("次の写真でも倍率と位置が同じ", !w.View.IsFit && w.View.ZoomPercent == zoom && Near(w.View.Center, at), $"{w.View.ZoomPercent:0}% {w.View.Center}");
        Until(() => w.View.FullReady, 10000);
        Check("原寸まで読み込む", w.View.FullReady && w.View.Shown!.PixelWidth == 3000);
        Go("c.jpg");
        Check("縦長の写真は収まる範囲に寄せる", w.View.ZoomPercent == zoom && Math.Abs(w.View.Center.X - 0.5) < 0.001, $"{w.View.Center}");
        Go("d.jpg");
        Check("その次は元の位置に戻る", w.View.ZoomPercent == zoom && Near(w.View.Center, at), $"{w.View.Center}");
        Go("a.jpg");
        Check("前へ戻っても同じ", Near(w.View.Center, at));
        foreach (var n in new[] { "b.jpg", "c.jpg", "d.jpg", "b.jpg" }) w.Step(names.IndexOf(n) - w.Photos.Current);
        Until(() => w.View.FullReady, 15000);
        Check("続けて送っても最後の写真が原寸になる", w.View.FullReady && w.View.Shown!.PixelWidth == 3000 && Near(w.View.Center, at));
        w.View.Fit(); Pump(700);
        Go("a.jpg");
        Check("全体表示に戻すと引き継がない", w.View.IsFit);
        w.View.ZoomTo(1); Pump(500);
        w.CloseViewer(); w.OpenViewer(names.IndexOf("b.jpg"));
        Until(() => w.View.ScreenReady); Pump(200);
        Check("閉じて開き直すと全体表示", w.View.IsFit);
        w.Close();
    }

    /// <summary>壊れた設定、つながっていないフォルダ、読めない写真など、ほかの人の環境で起きそうなこと。</summary>
    /// <summary>読めない・外れている・書き出し中・書き出し直しなど、写真の側の都合で起きること。</summary>
    static void Unread(string photos)
    {
        Console.WriteLine("-- 読めない写真、変わる写真");
        string top = Path.Combine(_work, "unread"), root = Path.Combine(top, "photos"), sub = Path.Combine(root, "locked"), off = root + "_off";
        void Acl(string args) { using var p = Process.Start(new ProcessStartInfo("icacls", $"\"{sub}\" {args}") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!; p.StandardOutput.ReadToEnd(); p.WaitForExit(); }
        string me = Environment.UserName;
        if (Directory.Exists(top)) { if (Directory.Exists(sub)) Acl($"/remove:d \"{me}\""); Directory.Delete(top, true); } // この確認で作ったものだけが入っている
        Directory.CreateDirectory(sub);
        var src = Directory.GetFiles(Path.Combine(photos, "2024"), "*.jpg", SearchOption.AllDirectories);
        string a = Path.Combine(root, "a.jpg"), b = Path.Combine(root, "b.jpg");
        File.Copy(src[0], a); File.Copy(src[1], b);
        for (int i = 0; i < 3; i++) File.Copy(src[2 + i], Path.Combine(sub, $"l{i}.jpg"));
        int Thumbs() => Directory.GetFiles(Settings.DataDir, "*.jpg", SearchOption.AllDirectories).Length;
        var w = Open(); w.AddRoots([root]);
        void F5() { Key(w, System.Windows.Input.Key.F5); Pump(300); Until(() => !w.Busy); Pump(300); }
        Until(() => w.LibraryCount == 5 && !w.Busy);

        // 権限
        bool blocked; int kept, thumbs;
        Acl($"/deny \"{me}\":(OI)(CI)(RX)");
        try
        {
            try { Directory.GetFiles(sub); blocked = false; } catch (UnauthorizedAccessException) { blocked = true; }
            F5(); (kept, thumbs) = (w.LibraryCount, Thumbs());
        }
        finally { Acl($"/remove:d \"{me}\""); }
        Check("権限がなくて読めないフォルダの写真を、消えたと取り違えない", blocked && kept == 5 && thumbs == 5, $"{blocked} {kept}枚 縮小画像{thumbs}");
        File.Delete(Path.Combine(sub, "l2.jpg")); F5();
        Check("本当に消えた写真は、一覧からも消える", w.LibraryCount == 4 && Thumbs() == 4, $"{w.LibraryCount} {Thumbs()}");

        // 大文字・小文字だけの改名
        Directory.Move(sub, sub + "x"); Directory.Move(sub + "x", Path.Combine(root, "Locked"));
        Check("大文字・小文字だけの改名も反映する", Until(() => w.Photos.Items.Count(p => p.Dir.EndsWith("\\Locked")) == 2, 8000));
        Until(() => !w.Busy);

        // 外れていたドライブが戻る
        w.Close(); Pump(300);
        Directory.Move(root, off);
        w = Open(); Until(() => w.LibraryCount == 4 && !w.Busy); Pump(300);
        int at = w.Photos.IndexOf(a); var ph = w.Photos.Items[at];
        w.Photos.Exifs.Want([ph]); Pump(500);
        bool unread = w.Photos.Exifs.Get(ph) == null;
        w.OpenViewer(at); bool error = Until(() => w.View.Error != null, 8000);
        Directory.Move(off, root); F5(); // 1枚表示のままF5
        Check("つなぎ直すと、1枚表示のエラーが消えて写真が出る", error && Until(() => w.View.ScreenReady && w.View.Error == null, 5000), $"{error} {w.View.Error}");
        w.Photos.Exifs.Want([ph]);
        Check("つなぎ直すと、Exifも出る", unread && Until(() => w.Photos.Exifs.Get(ph) is { IsEmpty: false }, 5000), unread);

        // 古い読み込みが、新しい写真の表示より後に終わる
        var old = new Photo(a, ph.Size, ph.MtimeUtc - 10000000, false).With(ph.W, ph.H, 1, null);
        var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var cache = (System.Collections.IDictionary)typeof(PhotoView).GetField("_cache", bf)!.GetValue(w.View)!;
        var slow = new TaskCompletionSource<(BitmapSource?, string?, bool)>();
        cache[(string)typeof(PhotoView).GetMethod("CacheKey", bf)!.Invoke(w.View, [old])!] = slow.Task;
        w.View.Show(old, null, null); Pump(100);
        w.View.Show(ph, null, null); Until(() => w.View.ScreenReady); Pump(200);
        var fresh = w.View.Shown;
        var stale = BitmapSource.Create(30, 20, 96, 96, PixelFormats.Bgr24, null, new byte[1800], 90); stale.Freeze();
        slow.SetResult((stale, null, false)); typeof(PhotoView).GetMethod("LoadAll", bf)!.Invoke(w.View, null); Pump(300); // 読み終えると呼ばれる処理
        Check("書き出し直した写真を、古い画像で上書きしない", fresh != null && ReferenceEquals(w.View.Shown, fresh));

        // このスレッドの中だけで、Ctrlを押したことにする
        var keys = new byte[256]; keys[0x11] = keys[0xA2] = 0x80; SetKeyboardState(keys);
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        Key(w, System.Windows.Input.Key.F); SetKeyboardState(new byte[256]); Pump(200);
        Check("1枚表示のCtrl+Fは、一覧に戻って検索欄に入る", ctrl && !w.ViewerOpen && !w.FullOn && FocusManager.GetFocusedElement(w) == w.Search, $"{ctrl} {w.ViewerOpen} {w.FullOn} {FocusManager.GetFocusedElement(w)}");
        w.OpenViewer(0); Key(w, System.Windows.Input.Key.F); Pump(200);
        Check("Fだけなら、これまでどおり全画面", w.ViewerOpen && w.FullOn);
        Key(w, System.Windows.Input.Key.F); Pump(200);

        w.CloseViewer();

        // 書き出しが続く
        int before = w.LibraryCount, first = 0;
        for (int i = 0; i < 10; i++) { File.Copy(src[5 + i % 5], Path.Combine(root, $"n{i}.jpg")); Pump(1000); if (first == 0 && w.LibraryCount > before) first = i + 1; }
        Check("書き出しが続く間も、途中まで出る", first is > 0 and <= 7, $"{first}枚目");
        Check("書き出しが終われば、全部出る", Until(() => w.LibraryCount == before + 10 && !w.Busy, 10000), w.LibraryCount);

        // 透明な部分
        var dv = new DrawingVisual(); using (var dc = dv.RenderOpen()) dc.DrawRectangle(Brushes.Black, null, new(180, 0, 40, 300));
        void Png(string name, bool clear)
        {
            var rb = new RenderTargetBitmap(400, 300, 96, 96, PixelFormats.Pbgra32);
            if (!clear) { var bg = new DrawingVisual(); using (var dc = bg.RenderOpen()) dc.DrawRectangle(Brushes.White, null, new(0, 0, 400, 300)); rb.Render(bg); }
            rb.Render(dv);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rb)); using var fs = File.Create(Path.Combine(top, name)); enc.Save(fs);
        }
        Png("clear.png", true); Png("solid.png", false);
        var store = new ThumbStore();
        (byte Alpha, bool Png) Thumb(string name)
        {
            var fi = new FileInfo(Path.Combine(top, name)); var p = new Photo(fi.FullName, fi.Length, fi.LastWriteTimeUtc.Ticks, false).With(400, 300, 1, null);
            store.Ensure(p);
            var t = new FormatConvertedBitmap(store.Load(p, ThumbSize.Normal), PixelFormats.Bgra32, null, 0); // 保存したものを読み直す
            var px = new byte[4]; t.CopyPixels(new Int32Rect(20, 150, 1, 1), px, 4, 0);
            var saved = Directory.GetFiles(Settings.DataDir, p.Key + ".jpg", SearchOption.AllDirectories).Single();
            return (px[3], File.ReadAllBytes(saved)[0] == 0x89);
        }
        var (clear, solid) = (Thumb("clear.png"), Thumb("solid.png"));
        Check("透明な部分が、一覧で黒くならない", clear == (0, true) && solid == (255, false), $"{clear} {solid}");
        w.Close();
    }

    static void Safe(string photos)
    {
        Console.WriteLine("-- 壊れにくさ");
        var file = Path.Combine(Settings.DataDir, "settings.json");
        Directory.CreateDirectory(Settings.DataDir);
        File.WriteAllText(file, """{ "Roots": null, "FolderRules": null, "FolderOrder": { "x": null }, "Sort": 99, "Group": -1, "Theme": 7, "Gap": "NaN", "RowHeight": "Infinity", "Width": -5 }""");
        Open().Close();
        Check("扱えない値の設定でも起動する", Settings.Load() is { Sort: SortMode.Newest, Gap: 4 });
        File.WriteAllText(file, "{ \"Roots\": [\"C:");
        Check("壊れた設定は退避する", Settings.Load().Roots.Count == 0 && File.Exists(file + ".bad"));
        File.WriteAllText(file, """{ "Roots": ["C:\\\\keepme"] }""");
        Settings locked;
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None)) locked = Settings.Load();
        locked.Save();
        Check("設定を読めなかったときは、上書きしない", File.ReadAllText(file).Contains("keepme"));
        File.Delete(file);

        var root = Path.Combine(_work, "safe");
        if (Directory.Exists(root)) Directory.Delete(root, true); // この確認で作ったコピーだけが入っている
        string a = Path.Combine(root, "A"), b = Path.Combine(root, "B"), none = Path.Combine(root, "C");
        foreach (var d in new[] { a, b, none, Path.Combine(a, "sub") }) Directory.CreateDirectory(d);
        var src = Directory.GetFiles(Path.Combine(photos, "2024"), "*.jpg", SearchOption.AllDirectories);
        for (int i = 0; i < 3; i++) File.Copy(src[i], Path.Combine(a, $"a{i}.jpg"));
        File.Copy(src[3], Path.Combine(a, "sub", "s.jpg"));
        File.Copy(src[4], Path.Combine(b, "b.jpg"));

        // 写真のないフォルダ
        var w = Open();
        w.AddRoots([none]);
        Until(() => !w.Busy);
        Check("写真のないフォルダでも、探し終わったと分かる", w.EmptyText.Text.Contains("見つかりませんでした") && w.EmptyBtn.IsVisible, w.EmptyText.Text.Replace('\n', ' '));

        // 自分の上位を指すリンク
        Process.Start(new ProcessStartInfo("cmd", $"/c mklink /J \"{Path.Combine(a, "sub", "loop")}\" \"{a}\"") { CreateNoWindow = true, UseShellExecute = false })!.WaitForExit();
        w.AddRoots([a, b]);
        Until(() => !w.Busy);
        Check("上位を指すリンクで写真が増えない", w.LibraryCount == 5, w.LibraryCount);
        Directory.Delete(Path.Combine(a, "sub", "loop"));

        // フォルダが一時的に見えなくなり、また戻る
        Directory.Move(b, b + "_off");
        Key(w, System.Windows.Input.Key.F5); Pump(200); Until(() => !w.Busy);
        Check("つながっていないフォルダの写真は、索引に残る", w.LibraryCount == 5, w.LibraryCount);
        Directory.Move(b + "_off", b);
        Key(w, System.Windows.Input.Key.F5); Pump(200); Until(() => !w.Busy);
        File.Copy(src[5], Path.Combine(b, "b2.jpg"));
        Check("戻った後に増えた写真も、自動で出る", Until(() => w.LibraryCount == 6, 8000), w.LibraryCount);
        Until(() => !w.Busy);

        // 1つだけ表示していたフォルダがなくなる(別の場所へ移る)
        w.ShowOnly(Path.Combine(a, "sub")); Pump(100);
        int one = w.Photos.Items.Count;
        Directory.Move(Path.Combine(a, "sub"), Path.Combine(b, "sub2"));
        bool empty = Until(() => w.Photos.Items.Count == 0 && w.EmptyText.Text == "すべてのフォルダが非表示", 8000); Until(() => w.LibraryCount == 6 && !w.Busy, 8000); w.RestoreChecks();
        Check("1つだけ表示していたフォルダがなくなっても、元のチェックに戻せる", one == 1 && empty && w.Photos.Items.Count == 6, $"{one} {empty} → {w.Photos.Items.Count}");

        // 絞り込みの解除
        w.Search.Text = "b2.jpg"; Pump(400);
        int hit = w.Photos.Items.Count;
        Key(w, System.Windows.Input.Key.Escape); Pump(300);
        Check("一覧のEscで絞り込みを解除", hit == 1 && w.Photos.Items.Count == 6, $"{hit} → {w.Photos.Items.Count}");

        // 読めない写真は、読めるようになったら出る
        var bad = Path.Combine(b, "bad.jpg");
        var bytes = File.ReadAllBytes(src[6]);
        var time = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.WriteAllBytes(bad + ".part", new byte[bytes.Length]); File.SetLastWriteTimeUtc(bad + ".part", time); File.Move(bad + ".part", bad);
        Until(() => w.LibraryCount == 7, 8000); Until(() => !w.Busy);
        Photo Bad() => w.Photos.Items[w.Photos.IndexOf(bad)];
        bool broken = Bad() is { HasMeta: true, W: 0 };
        File.WriteAllBytes(bad, bytes); File.SetLastWriteTimeUtc(bad, time); // 大きさも日時も同じまま、中身だけ読めるようになった
        Pump(300); Key(w, System.Windows.Input.Key.F5); Pump(200); Until(() => !w.Busy);
        Check("読めなかった写真を、F5で読み直す", broken && Until(() => Bad().W > 0, 5000), $"{Bad().W}x{Bad().H}");

        // 一覧でのダブルクリック
        w.OpenViewer(0); Until(() => w.View.ScreenReady);
        void Press(int n)
        {
            var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent };
            typeof(MouseButtonEventArgs).GetField("_count", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(e, n);
            w.View.RaiseEvent(e);
        }
        Press(2); Pump(100);
        Check("一覧のダブルクリックでは拡大しない", w.View.IsFit);
        Press(1); Press(2); Pump(100);
        Check("1枚表示のダブルクリックでは拡大する", !w.View.IsFit);
        w.View.Fit(); Pump(700);

        // 寸法をまだ読んでいない写真を拡大して、戻す
        var raw = w.Photos.Items[0];
        w.View.Show(new Photo(raw.Path, raw.Size, raw.MtimeUtc, false), null, null);
        Until(() => w.View.ScreenReady); Pump(100);
        var fit = w.View.VisibleRect;
        w.View.ZoomBy(3); Pump(700);
        double wide = w.View.ImageWidth;
        Until(() => w.View.FullReady); Pump(100);
        Check("寸法が分からなくても、原寸に替わるときに跳ばない", w.View.FullReady && Math.Abs(w.View.ImageWidth / wide - 1) < 0.01, $"{wide:0} → {w.View.ImageWidth:0}");
        // 画面の更新が遅いと動きもゆっくり進むので、時間で区切らず、終わるまで待つ
        var moving = typeof(PhotoView).GetField("_animating", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        w.View.Fit(); bool settled = Until(() => !(bool)moving.GetValue(w.View)!, 10000);
        Check("全体表示に戻すと元の大きさ", settled && Math.Abs(w.View.VisibleRect.Width / fit.Width - 1) < 0.01, $"{fit.Width:0} → {w.View.VisibleRect.Width:0}");
        w.CloseViewer();

        w.Search.Text = "b2.jpg"; Pump(400);
        w.ShowBar(true, false);
        w.OpenViewer(0); Pump(1000);
        Check("絞り込みの案内は、1枚表示には出さない", w.ToastBox.Opacity == 0, w.ToastBox.Opacity);
        w.CloseViewer();
        w.Close();

        // 自分で作っていないファイルは消さない
        var mine = Path.Combine(Settings.DataDir, "thumbs", "photo.jpg");
        var old = Path.Combine(Settings.DataDir, "thumbs", new string('A', 40) + ".jpg");
        File.Copy(src[0], mine); File.Copy(src[0], old);
        new ThumbStore().Prune([], default);
        Check("サムネイル以外のファイルは消さない", File.Exists(mine) && !File.Exists(old));

        // 索引の日時が壊れている
        var index = Path.Combine(Settings.DataDir, "index.bin");
        using (var x = new BinaryWriter(File.Create(index))) { x.Write(0x48544D31); x.Write(1); x.Write(Path.Combine(a, "a0.jpg")); x.Write(1L); x.Write(long.MaxValue); x.Write(false); x.Write(true); x.Write(1); x.Write(1); x.Write((byte)1); x.Write(1L); }
        w = Open();
        Check("壊れた索引でも、読み直して一覧が出る", Until(() => !w.Busy && w.LibraryCount == 7, 15000), w.LibraryCount);
        w.Close();

        // 寸法の分からない写真を、原寸のまま抱えない
        var big = Imaging.Load(new Photo(src[0], 1, 1, false) { HasMeta = true }, 200, 200);
        Check("寸法が未確認でも縮小される", Math.Max(big.PixelWidth, big.PixelHeight) <= 200, $"{big.PixelWidth}x{big.PixelHeight}");
    }

    /// <summary>更新の判定と入れ替え。GitHubにはつながない。</summary>
    /// <summary>ゴミ箱への移動。確認用に写した写真だけを動かし、最後に全部元へ戻す。</summary>
    static void Trash(string photos)
    {
        Console.WriteLine("-- ゴミ箱への移動");
        var root = Path.Combine(_work, "trash");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        string a = Path.Combine(root, "A"), b = Path.Combine(root, "B");
        Directory.CreateDirectory(a); Directory.CreateDirectory(b);
        var from = Directory.EnumerateFiles(photos, "*.jpg", SearchOption.AllDirectories).Where(f => !f.Contains("broken")).Order().Take(5).ToArray();
        for (int i = 0; i < 5; i++) File.Copy(from[i], Path.Combine(i < 4 ? a : b, $"p{i}.jpg"));
        File.WriteAllText(Path.Combine(a, "p1.ARW"), "raw");
        var w = Open();
        w.AddRoots([root]); Until(() => !w.Busy, 60000);
        w.SetView(SortMode.Name, GroupMode.None); w.UpdateLayout();
        string Names() => string.Join(" ", w.Photos.Items.Select(p => p.Name[..2]));
        int Files() => Directory.GetFiles(root, "*.jpg", SearchOption.AllDirectories).Length;
        void CtrlZ() { var k = new byte[256]; k[0x11] = k[0xA2] = 0x80; SetKeyboardState(k); Key(w, System.Windows.Input.Key.Z); SetKeyboardState(new byte[256]); }
        void Del() => Key(w, System.Windows.Input.Key.Delete);
        string Said() => string.Join(" ", w.ToastPanel.Children.Cast<FrameworkElement>().Select(c => c is Border x ? ((TextBlock)x.Child).Text : ((TextBlock)c).Text));
        void Click(Button x) { x.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(300); }
        void Flip() { w.TrashOpt.IsChecked = !w.TrashOpt.IsChecked; w.TrashOpt.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(300); }
        bool Offered(ContextMenu m) { m.IsOpen = true; Pump(150); bool on = m.Items.OfType<MenuItem>().Single(x => (string)x.Header == "ゴミ箱に移動").Visibility == Visibility.Visible; m.IsOpen = false; Pump(100); return on; }

        // 許可するまで
        w.Photos.Current = 0;
        Del(); Pump(400);
        Check("最初はオフで、Deleteもメニューも出ない", Files() == 5 && !Offered(w.Photos.ContextMenu) && !Offered(w.View.ContextMenu));
        w.OpenLook(System.Windows.Controls.Primitives.PlacementMode.Bottom); Pump(300);
        PanelShot(w, "91-trash-off");
        Flip();
        Check("オンにすると、先に確認を出す", w.AskTrash.IsVisible && !w.Look.IsOpen && !Settings.Load().AllowTrash);
        Shot(w, "92-trash-ask");
        Del(); Key(w, System.Windows.Input.Key.Right); Pump(200);
        Check("確認の裏では、キーが効かない", w.AskTrash.IsVisible && Files() == 5 && w.Photos.Current == 0);
        w.Width = 640; w.Height = 420; Pump(200); Shot(w, "92-trash-ask-small");
        var at = w.AskYesBtn.TranslatePoint(new(w.AskYesBtn.ActualWidth, w.AskYesBtn.ActualHeight), (FrameworkElement)w.Content);
        Check("小さい窓でも、ボタンが収まる", at.X < w.ActualWidth && at.Y < ((FrameworkElement)w.Content).ActualHeight, at);
        w.Width = 1360; w.Height = 860; Pump(200);
        Key(w, System.Windows.Input.Key.Escape); Pump(300);
        Check("Escならオフのまま設定に戻る", !w.AskTrash.IsVisible && w.Look.IsOpen && w.TrashOpt.IsChecked == false && !Settings.Load().AllowTrash);
        Flip(); Click(w.AskNoBtn);
        Check("キャンセルでもオフのまま", w.TrashOpt.IsChecked == false && !Settings.Load().AllowTrash);
        Flip(); Click(w.AskYesBtn);
        Check("許可するとオンになり、保存される", w.Look.IsOpen && w.TrashOpt.IsChecked == true && Settings.Load().AllowTrash);
        PanelShot(w, "93-trash-on");
        w.Look.IsOpen = false; Pump(300);
        Check("メニューに出る", Offered(w.Photos.ContextMenu) && Offered(w.View.ContextMenu));
        w.Photos.ContextMenu.IsOpen = true; Pump(300); MenuShot(w.Photos.ContextMenu, "94-trash-menu"); w.Photos.ContextMenu.IsOpen = false; Pump(200);

        // 一覧
        w.Photos.Focus(); w.Photos.Current = -1;
        Del(); Pump(400);
        Check("写真を選んでいなければ、何も起きない", Files() == 5);
        w.Photos.Current = 1;
        long size = new FileInfo(Path.Combine(a, "p1.jpg")).Length; var time = File.GetLastWriteTimeUtc(Path.Combine(a, "p1.jpg"));
        Del(); Del(); Until(() => w.Photos.Items.Count == 4, 10000); Pump(300);
        Check("続けて押しても、移すのは1枚だけ", Files() == 4 && Names() == "p0 p2 p3 p4" && !File.Exists(Path.Combine(a, "p1.jpg")), Names());
        Check("次の写真を選び、戻し方を案内する", w.Photos.Current == 1 && Said() == "ゴミ箱に移動しました Ctrl+Z 元に戻す", Said());
        Check("同じ名前のRAWは残る", File.Exists(Path.Combine(a, "p1.ARW")));
        Shot(w, "95-trash-toast");
        Pump(2500); Until(() => !w.Busy, 20000);
        Check("調べ直しても、写真は戻ってこない", Names() == "p0 p2 p3 p4", Names());
        CtrlZ(); Until(() => w.Photos.Items.Count == 5, 10000); Pump(100);
        var back = new FileInfo(Path.Combine(a, "p1.jpg"));
        Check("Ctrl+Zで、同じ場所に同じ写真が戻る", Names() == "p0 p1 p2 p3 p4" && back.Exists && back.Length == size && back.LastWriteTimeUtc == time && w.Photos.Current == 1, Names());

        // 1枚表示
        w.OpenViewer(2); Until(() => w.View.ScreenReady);
        Del(); Until(() => w.Photos.Items.Count == 4, 10000); Pump(300);
        Check("1枚表示では次の写真へ進む", w.ViewerOpen && w.ViewName.Text == "p3.jpg" && Files() == 4, w.ViewName.Text);
        w.Step(1); Until(() => w.View.ScreenReady);
        Del(); Until(() => w.Photos.Items.Count == 3, 10000); Pump(300);
        Check("最後の写真なら前へ戻る", w.ViewerOpen && w.ViewName.Text == "p3.jpg" && Files() == 3, w.ViewName.Text);
        CtrlZ(); Until(() => w.Photos.Items.Count == 4, 10000); Pump(200);
        Check("戻すと、その写真を表示する", w.ViewName.Text == "p4.jpg", w.ViewName.Text);
        CtrlZ(); Until(() => w.Photos.Items.Count == 5, 10000); Pump(200);
        Check("続けて戻せる", w.ViewName.Text == "p2.jpg" && Files() == 5, w.ViewName.Text);
        w.CloseViewer();
        w.ShowOnly(b); w.OpenViewer(0); Until(() => w.View.ScreenReady);
        Del(); Until(() => !w.ViewerOpen, 10000); Pump(200);
        Check("最後の1枚を移したら、一覧に戻る", !w.ViewerOpen && Files() == 4);
        CtrlZ(); Until(() => Files() == 5, 10000); Pump(200);

        // 並べ替えと混ぜる
        w.RestoreChecks(); Pump(100);
        string Order() => string.Join(" ", w.FolderList.Items.Cast<FolderRow>().First(r => r.IsRoot).Children.Select(r => r.Name));
        w.Photos.Current = 0;
        Del(); Until(() => w.Photos.Items.Count == 4, 10000); Pump(200);
        w.FolderList.UpdateLayout(); w.MoveFolder(b, 0);
        bool moved = Order() == "B A";
        CtrlZ(); Pump(300);
        Check("最後にした並べ替えから戻す", moved && Order() == "A B" && Files() == 4, Order());
        CtrlZ(); Until(() => w.Photos.Items.Count == 5, 10000); Pump(200);
        Check("その次に、写真を戻す", Files() == 5);

        // うまくいかないとき
        w.Photos.Current = 0;
        var first = Path.Combine(a, "p0.jpg");
        using (File.Open(first, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Del(); Until(() => Said() == "ゴミ箱に移動できませんでした", 15000);
            Check("ほかのソフトが使っている写真は、残して知らせる", File.Exists(first) && w.Photos.Items.Count == 5 && Said() == "ゴミ箱に移動できませんでした", Said());
        }
        Del(); Until(() => w.Photos.Items.Count == 4, 10000); Pump(200);
        File.WriteAllText(first, "別のファイル");
        var bin = w.NextRestore!;
        CtrlZ(); Until(() => Said() == "元に戻せませんでした", 10000);
        Check("同じ名前のファイルができていたら、上書きしない", File.ReadAllText(first) == "別のファイル" && Said() == "元に戻せませんでした", Said());
        File.Delete(first); RecycleBin.Restore(bin, first); // 確認用の写真を、ゴミ箱に残さない
        Check("ゴミ箱に控えも残らない", File.Exists(first) && !File.Exists(bin) && !File.Exists(Path.Combine(Path.GetDirectoryName(bin)!, "$I" + Path.GetFileName(bin)[2..])));
        var unc = @"\\localhost\" + first[0] + "$" + Path.Combine(a, "p2.jpg")[2..];
        if (File.Exists(unc)) Check("ゴミ箱のない場所では、消さずに残す", !RecycleBin.Move(unc).GetAwaiter().GetResult().Ok && File.Exists(unc));
        else Console.WriteLine("SKIP ゴミ箱のない場所(ネットワーク)を用意できない");

        // オフに戻す
        w.OpenLook(System.Windows.Controls.Primitives.PlacementMode.Bottom); Pump(300); Flip();
        Check("オフは確認なしで、すぐ効く", !w.AskTrash.IsVisible && !Settings.Load().AllowTrash && !Offered(w.Photos.ContextMenu));
        w.Look.IsOpen = false; w.Close();
    }
    static void MenuShot(ContextMenu m, string name)
    {
        var r = new RenderTargetBitmap((int)(m.ActualWidth * 1.5), (int)(m.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        r.Render(m);
        var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(r));
        using var fs = File.Create(Path.Combine(_work, name + ".png")); e.Save(fs);
    }

    static void Update(string photos)
    {
        Console.WriteLine("-- 更新");
        const string at = "https://github.com/ShotaroTaguchi/hitome-photo-viewer/releases/download/v1.12.0/Hitome.exe";
        string Json(string tag, string name = "Hitome.exe", string url = at, string digest = "\"sha256:ab\"") =>
            $$"""{ "tag_name": "{{tag}}", "assets": [ { "name": "{{name}}", "browser_download_url": "{{url}}", "digest": {{digest}} } ] }""";
        var now = new Version(1, 11, 0);
        Check("新しい版を見つける", Updater.Parse(Json("v1.12.0"), now) is { Url: at, Sha256: "ab" });
        Check("1.9より1.12を新しいとみなす", Updater.Parse(Json("v1.12.0"), new(1, 9, 9)) != null);
        Check("同じ版や古い版では出さない", Updater.Parse(Json("v1.11.0"), now) == null && Updater.Parse(Json("v1.11"), now) == null && Updater.Parse(Json("v1.9.0"), now) == null && Updater.Parse(Json("beta"), now) == null);
        Check("別の場所のファイルや、照合できないものは自動で入れない", new[] { Json("v1.12.0", url: "https://example.com/Hitome.exe"), Json("v1.12.0", digest: "null"), Json("v1.12.0", name: "Hitome-net12.exe") }
            .All(j => Updater.Parse(j, now) is { Url: null }));
        Check("変わったことだけを読みやすく出す", Updater.Summary("## 変更\r\n\r\n- **回転**に対応 ([#9](https://x.y/9))\r\n* `E` を修正\r\n\r\n---\r\n1. 入れ方") == "変更\n・回転に対応 (#9)\n・E を修正", Updater.Summary("- a\n---\nb"));
        Check("ハッシュ値の照合", Updater.Matches([1, 2, 3], "039058c6f2c0cb492c533b0a4d14ef77cc0f78abccced5287d84a1a2011cfb81") && !Updater.Matches([1, 2, 4], "039058c6f2c0cb492c533b0a4d14ef77cc0f78abccced5287d84a1a2011cfb81"));

        var steps = new List<int>();
        var body = new byte[300_000]; Random.Shared.NextBytes(body);
        var read = Updater.ReadAll(new MemoryStream(body), body.Length, steps.Add).GetAwaiter().GetResult();
        Check("進み具合を伝えながら、全部を受け取る", read.SequenceEqual(body) && steps.Count > 2 && steps[^1] == 100 && steps.SequenceEqual(steps.Order()), string.Join(" ", steps));
        Check("新しくなったときだけ知らせる", Updater.Raised(null, now) && Updater.Raised("1.10.0", now) && !Updater.Raised("1.11.0", now) && !Updater.Raised("1.12.0", now));

        var dir = Path.Combine(_work, "update");
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "Hitome.exe");
        void Put() { File.WriteAllText(exe, "old"); File.Delete(exe + ".old"); File.Delete(exe + ".new"); }
        Put();
        Updater.Swap(exe, "new"u8.ToArray());
        Check("入れ替わり、前の版も残る", File.ReadAllText(exe) == "new" && File.ReadAllText(exe + ".old") == "old" && !File.Exists(exe + ".new"));
        Updater.Undo(exe);
        Check("前の版に戻せる", File.ReadAllText(exe) == "old" && !File.Exists(exe + ".old"));
        Put();
        bool threw = false;
        using (File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.Read)) try { Updater.Swap(exe, "new"u8.ToArray()); } catch (IOException) { threw = true; }
        Check("入れ替えに失敗したら、元のまま", threw && File.ReadAllText(exe) == "old" && !File.Exists(exe + ".new") && !File.Exists(exe + ".old"));

        var w = Open();
        w.AddRoots([photos]);
        Until(() => !w.Busy, 60000);
        w.TellUpdated();
        Check("初めて使う人には、更新のお知らせを出さない", !w.Updated.IsVisible);
        w.Close();
        var saved = Path.Combine(Settings.DataDir, "settings.json");
        var old = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(saved))!.AsObject();
        old.Remove("LastVersion"); // 1.13までの設定
        File.WriteAllText(saved, old.ToJsonString());
        w = Open();
        Until(() => !w.Busy, 60000);
        w.TellUpdated(); w.UpdateLayout();
        Check("前の版から上げたら、お知らせを出す", w.Updated.IsVisible && w.LibraryCount > 0 && w.UpdatedText.Text.EndsWith("に更新しました") && w.ChangeList.Children.Count > 0, $"{w.UpdatedText.Text} / {w.ChangeList.Children.Count}行");
        Shot(w, "59-updated");
        w.ShowBar(false, false); MoveMouse(w, 600, 0); Pump(200);
        Check("お知らせの裏では、バーを出さない", !w.BarShown);
        w.Width = 640; w.Height = 420; Pump(200); Shot(w, "59-updated-small"); Check("小さい窓でも、更新内容を最後まで送れてOKが見える", w.ChangeScroll.ScrollableHeight > 0 && w.ChangeScroll.ActualHeight > 80 && System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip((FrameworkElement)w.Updated.Children[0]) == null, $"{w.ChangeScroll.ActualHeight:0} / 残り {w.ChangeScroll.ScrollableHeight:0}");
        w.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, System.Windows.Input.Key.Escape) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
        Check("Escでも閉じる", !w.Updated.IsVisible);
        w.Close();
        w = Open();
        Until(() => !w.Busy, 60000);
        w.TellUpdated();
        Check("次に開いたときは出さない", !w.Updated.IsVisible);
        w.OpenLook(System.Windows.Controls.Primitives.PlacementMode.Bottom); Pump(300);
        PanelShot(w, "61-panel-check");
        w.UpdateOpt.IsChecked = false; Pump(100); PanelShot(w, "61-panel-off"); w.UpdateOpt.IsChecked = true;
        Check("パレットに確認のボタンがある", (string)w.CheckBtn.Content == "今すぐ確認", w.CheckBtn.Content);
        w.Look.IsOpen = false; Pump(300);
        w.ShowBar(true, false);
        Check("ふだんは点を付けない", !w.LookDot.IsVisible);
        MoveMouse(w, 600, 0); Pump(300); // バーを出したままにする
        w.OfferUpdate(new(new(99, 1, 0), at, "ab", "・写真の回転に対応"));
        Shot(w, "60-update");
        Check("パレットに点が付く", w.LookDot.IsVisible && ((string)w.LookBtn.ToolTip).StartsWith("99.1") && ((string)w.CheckBtn.ToolTip).StartsWith("・写真の回転に対応\n"), w.LookBtn.ToolTip);
        w.OpenLook(System.Windows.Controls.Primitives.PlacementMode.Bottom); Pump(400);
        PanelShot(w, "61-panel");
        Check("パレットのボタンも更新になる", (string)w.CheckBtn.Content == "99.1に更新", w.CheckBtn.Content);
        w.Look.IsOpen = false;
        w.Width = 640; w.UpdateLayout(); Pump(300);
        Shot(w, "62-update-narrow");
        Check("狭い窓でも、点と検索欄が収まる", w.BarShown && w.SearchBox.ActualWidth > 60 && System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(w.SearchBox) == null && w.SearchBox.TranslatePoint(new(0, 0), w.TopBar).X >= 40 && w.LookBtn.TranslatePoint(new(w.LookBtn.ActualWidth, 0), w.TopBar).X <= w.TopBar.ActualWidth, $"検索欄 {w.SearchBox.ActualWidth:0} / 位置 {w.SearchBox.TranslatePoint(new(0, 0), w.TopBar).X:0} / バー {w.TopBar.ActualWidth:0} / 欠け {System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(w.SearchBox)?.Bounds}");
        w.Width = 1360; w.UpdateLayout();
        w.ShowProgress("ダウンロード中 40%");
        w.OpenLook(System.Windows.Controls.Primitives.PlacementMode.Bottom); Pump(300);
        PanelShot(w, "63-panel-progress");
        Check("更新中は、パレットに進み具合が出る", (string)w.CheckBtn.Content == "ダウンロード中 40%" && !w.CheckBtn.IsEnabled);
        w.Look.IsOpen = false;
        w.OpenViewer(0); Pump(300); w.ShowBar(true, false);
        Shot(w, "64-view-dot");
        Check("1枚表示のパレットにも点が付く", w.ViewLookDot.IsVisible);
        w.Close();
    }
    static void PanelShot(MainWindow w, string name)
    {
        var c = (FrameworkElement)w.Look.Child;
        var r = new RenderTargetBitmap((int)(c.ActualWidth * 2), (int)(c.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        r.Render(c);
        var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(r));
        using var fs = File.Create(Path.Combine(_work, name + ".png"));
        e.Save(fs);
    }

    /// <summary>READMEに載せる画像。</summary>
    static void Shots(string photos, string to, string? pick)
    {
        var w = Open();
        w.Width = 1280; w.Height = 800;
        w.AddRoots([photos]);
        Until(() => !w.Busy, 60000);
        w.SetView(SortMode.Newest, GroupMode.None);
        // 階層が見えるように全部開き、archives は「外した」例にする
        var toggle = typeof(MainWindow).GetMethod("Toggle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        while (w.FolderList.Items.Cast<FolderRow>().FirstOrDefault(r => r.Children.Count > 0 && !r.Expanded) is { } closed) toggle.Invoke(w, [closed]);
        if (w.FolderList.Items.Cast<FolderRow>().FirstOrDefault(r => r.Name == "archives") is { } off) w.SetFolderVisible(off, false);
        // 最後の段まで埋まる大きさのうち、左の一覧と高さが揃うものを選ぶ
        w.MinHeight = 0; w.Height = 2000; w.UpdateLayout();
        double chrome = w.ActualHeight - w.Photos.ActualHeight, side = 64 + w.FolderList.Items.Count * 37 + 64;
        bool Filled() => w.Photos.HitTest(new(w.Photos.ActualWidth - 32, w.Photos.Extent - 40)) >= 0;
        (double Width, double Row, double Extent) best = (1280, 220, 0);
        for (double width = 1200; width <= 1480; width += 20)
        {
            w.Width = width;
            for (double row = 150; row < 300; row += 3)
            {
                w.Photos.RowHeight = row; w.UpdateLayout();
                double e = w.Photos.Extent;
                if (Filled() && Math.Abs(e - side) < Math.Abs(best.Extent - side)) best = (width, row, e);
            }
        }
        w.Width = best.Width; w.Photos.RowHeight = best.Row; w.UpdateLayout();
        w.Height = Math.Max(w.Photos.Extent, side) + chrome; w.UpdateLayout();
        Console.WriteLine($"     一覧の高さ {w.Photos.Extent:0} / 左 {side:0} / 窓の幅 {best.Width} / 大きさ {best.Row}");
        Pump(1500);
        Shot(w, "readme-list");
        // ここからは、バーとフォルダ一覧を隠し、写真とExifだけにする。タイルは横5枚で、最後の段まで埋まる
        if (w.Side.IsVisible) w.Sidebar_Click(null, null);
        if (!w.Photos.Tile) w.ToggleTile();
        if (!w.Photos.ShowExif) w.ToggleGridExif();
        w.Width = 1280; w.UpdateLayout();
        for (double size = 150; size < 400 && w.Photos.SizeText != "横に5枚"; size += 5) { w.Photos.RowHeight = size; w.UpdateLayout(); }
        w.Height = w.Photos.Extent + chrome; w.UpdateLayout();
        Console.WriteLine($"     タイル {w.Photos.SizeText} 高さ {w.Photos.Extent:0}");
        Pump(2000);
        Shot(w, "readme-tile");
        w.Width = 1280; w.Height = 720 + chrome; w.UpdateLayout();
        w.OpenViewer(Math.Max(0, w.Photos.Items.ToList().FindIndex(p => p.Name == pick)));
        Until(() => w.View.ScreenReady); Pump(7000); // 操作の案内が消えるまで
        Shot(w, "readme-photo");
        w.Close();
        Directory.CreateDirectory(to);
        foreach (var n in new[] { "list", "tile", "photo" })
        {
            var jpg = new JpegBitmapEncoder { QualityLevel = 88 };
            jpg.Frames.Add(BitmapFrame.Create(new Uri(Path.Combine(_work, $"readme-{n}.png")), BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
            using var fs = File.Create(Path.Combine(to, n + ".jpg"));
            jpg.Save(fs);
        }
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
