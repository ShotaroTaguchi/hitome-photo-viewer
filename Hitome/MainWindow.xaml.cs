using System.Collections.Specialized;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Hitome;

public partial class MainWindow : Window
{
    readonly Settings _s = Settings.Load();
    readonly ThumbStore _store = new();
    readonly ThumbLoader _loader;
    readonly Library _lib;
    readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(2.2) };
    readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(180) };
    readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);
    Photo[] _all = [];
    List<FolderRow> _tree = [];
    readonly FolderRules _rules;
    bool _syncing, _fullFromGrid, _syncSize;
    readonly FullScreen _screen;
    bool _full => _screen.On;
    int _index = -1;
    string? _viewPath;
    Point _lastMouse;

    internal int LibraryCount => _all.Length;
    internal bool Busy { get; private set; } = true;
    internal bool FullOn => _full;
    internal bool ViewerOpen => _index >= 0;

    public MainWindow()
    {
        Theme.Apply(_s.Theme);
        InitializeComponent();
        _screen = new(this);
        _barTimer.Tick += (_, _) =>
        {
            if (BarInUse) return;
            ShowBar(false);
            if (ViewerOpen) return;
            // 検索欄ごと隠れるので、絞り込んだままだと写真が消えたように見える
            if (Search.Text.Length > 0) Toast((null, $"「{Search.Text}」で絞り込み中"), ("Esc", "解除"));
        };
        _sideTimer.Tick += (_, _) => { if (!SideInUse) ShowSide(false); };
        _edge.Tick += (_, _) => { _edge.Stop(); if (PointerIn is { } p && p.X <= EdgeZone) ShowSide(true); };
        PreviewMouseMove += (_, e) => PointerMoved(TestPointer ?? e.GetPosition(this), e.LeftButton == MouseButtonState.Pressed);
        MouseLeave += (_, e) => { if (IsActive && e.LeftButton == MouseButtonState.Released) { var p = CursorAt(); LeftAt(p); TopAt(p); } };
        _loader = new(_store);
        _lib = new(_store);
        _rules = new(_s.FolderRules);
        _orders = new(_s.FolderOrder);
        Photos.Loader = View.Loader = _loader;
        Photos.RowHeight = _s.RowHeight;
        // 日本語入力がオンのままだと、E や T などの1文字のキーが入力に取られる。文字を打つのは検索欄だけ
        foreach (var x in new DependencyObject[] { this, Photos, View, FolderList }) InputMethod.SetIsInputMethodEnabled(x, false);
        LayoutFull();
        LayoutInfo();
        ListArea.SizeChanged += (_, _) => LayoutInfo();
        Photos.Pointed += () => { _pointed.Stop(); _pointed.Start(); };
        Photos.Scrolled += () => { if (Photos.IsMouseOver) Photos.Hover(Photos.HitTest(Mouse.GetPosition(Photos))); };
        _pointed.Tick += (_, _) => { _pointed.Stop(); _ = UpdateListInfo(); };
        foreach (var r in _s.Roots) _expanded.Add(r);

        Width = Math.Max(MinWidth, _s.Width);
        Height = Math.Max(MinHeight, _s.Height);
        FitSide(); FitInfo();
        SizeChanged += (_, _) => { FitSide(); FitInfo(); };
        SideEdge.DragDelta += (_, e) => { _s.SideWidth = SideWidthIn(Side.Width + e.HorizontalChange); FitSide(); };
        foreach (var edge in new[] { ListInfoEdge, InfoEdge })
            edge.DragDelta += (_, e) => { _s.InfoWidth = InfoWidthIn(Info.Width - e.HorizontalChange); FitInfo(); };
        if (_s.Left + 100 < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
            && _s.Left + Width > SystemParameters.VirtualScreenLeft + 100
            && _s.Top >= SystemParameters.VirtualScreenTop
            && _s.Top + 60 < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight)
        { Left = _s.Left; Top = _s.Top; }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        StateChanged += (_, _) =>
        {
            // Win+↑ や、画面の上端へのドラッグで最大化されたとき
            if (WindowState == WindowState.Maximized && !_full) Dispatcher.BeginInvoke(() => { if (WindowState == WindowState.Maximized && !_full) Maximize(); });
            else if (WindowState == WindowState.Normal) Dispatcher.BeginInvoke(_screen.Refit); // 最小化している間に変わった分
        };
        LocationChanged += (_, _) => { if (_full) Dispatcher.BeginInvoke(_screen.Follow); };
        ViewBar.MouseLeftButtonDown += (_, e) => { if (_full && e.ClickCount == 2) { RestoreWindow(); e.Handled = true; } };
        TopBar.MouseLeftButtonDown += (_, e) => { if (Wall && e.ClickCount == 2) { RestoreWindow(); e.Handled = true; } };

        _loader.Loaded += Photos.QueueRedraw;
        _loader.Loaded += View.QueueThumb;
        _lib.Renamed += (from, to) => Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => OnRenamed(from, to));
        _lib.Changed += all => Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => OnLibrary(all));
        _lib.Status += t => { int round = _lib.Round; Dispatcher.BeginInvoke(() => { if (t != null || round == _lib.Round) OnStatus(t); }); };

        Photos.Opened += OpenViewer;
        Photos.Scrolled += SyncBar;
        Photos.ContextMenu = PhotoMenu(ToggleGridExif, () => _s.GridExif);
        Photos.ContextMenuOpening += (_, e) => { if (Photos.HitTest(Mouse.GetPosition(Photos)) < 0) e.Handled = true; };
        View.ContextMenu = PhotoMenu(ToggleExif, () => _s.ShowExif);
        View.Changed += () => { UpdateViewerText(); PlaceExif(); };
        View.Moved += PlaceExif;
        Toolbar.SizeChanged += (_, _) => FitToolbar();
        ViewTools.SizeChanged += (_, _) =>
        {
            ZoomSlider.Width = ViewTools.ActualWidth < 700 ? 72 : 110;
            ZoomSlider.Visibility = ViewTools.ActualWidth >= 640 ? Visibility.Visible : Visibility.Collapsed;
            RevealBtn.Visibility = ViewTools.ActualWidth >= 480 ? Visibility.Visible : Visibility.Collapsed; // 右クリックからも開ける
        };
        ZoomSlider.ValueChanged += (_, e) => { if (!_syncZoom) View.ZoomTo(Math.Exp(e.NewValue)); };

        Bar.Scroll += (_, e) =>
        {
            Photos.ScrollTo(e.NewValue, e.ScrollEventType is ScrollEventType.LargeIncrement or ScrollEventType.LargeDecrement);
            if (e.ScrollEventType == ScrollEventType.ThumbTrack) ShowScrub(); else ScrubLabel.Visibility = Visibility.Collapsed;
        };
        Bar.LostMouseCapture += (_, _) => ScrubLabel.Visibility = Visibility.Collapsed;
        // 大きさは比率で感じるので、つまみの位置は対数で割り当てる
        SizeSlider.Minimum = Math.Log(PhotoGrid.MinSize);
        SizeSlider.ValueChanged += (_, e) => { if (!_syncSize) { Photos.RowHeight = Math.Exp(e.NewValue); SyncSize(); } };
        Photos.SizeChanged += (_, _) => SyncSize();
        GapSlider.ValueChanged += (_, _) => SetGap(GapSlider.Value);
        Search.TextChanged += (_, _) =>
        {
            SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _searchDelay.Stop(); _searchDelay.Start();
        };
        _searchDelay.Tick += (_, _) => { _searchDelay.Stop(); Refresh(true); };
        FolderList.SelectionChanged += (_, _) =>
        {
            if (!_syncing && FolderList.SelectedItem is FolderRow r) _at = r.Path;
        };
        FolderList.PreviewKeyDown += FolderList_KeyDown;
        FolderList.PreviewMouseRightButtonUp += FolderList_RightClick;
        InitFolderOrder();

        _idle.Tick += (_, _) => { if (Look.IsOpen || ZoomSlider.IsMouseCaptureWithin) return; if (!Chrome.IsMouseOver || !IsActive || Mouse.DirectlyOver == View) FadeChrome(false); };
        PreviewMouseWheel += (_, e) =>
        {
            if (CardOpen) { e.Handled = AskTrash.IsVisible; return; }
            bool size = Keyboard.Modifiers == ModifierKeys.Control, gap = Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift);
            if (!size && (ViewerOpen || !gap)) return;
            // 一覧と1枚表示をまたいだ直後は、回し続けている勢いで拡大や縮小まで進まないよう、いったん止まるのを待つ
            bool flowing = _crossed && Environment.TickCount64 - _wheelAt < 250;
            _wheelAt = Environment.TickCount64;
            _crossed = flowing;
            if (flowing) { e.Handled = true; return; }
            if (ViewerOpen && !(View.IsFit && e.Delta < 0)) return; // 写真の拡大に使う
            e.Handled = true;
            _notch = Math.Sign(e.Delta) == Math.Sign(_notch) ? _notch + e.Delta : e.Delta; // 細かく届くタッチパッドは、1段分たまるまで待つ
            if (Math.Abs(_notch) < 120) return;
            int dir = Math.Sign(_notch);
            _notch = 0;
            if (ViewerOpen) { _crossed = true; CloseViewer(); }
            else if (gap) StepGap(dir);
            else StepSize(dir, e.GetPosition(Photos));
            if (_crossed) _wheelAt = Environment.TickCount64; // 開くのに時間がかかっても、終わったところから数える
        };
        // 1枚表示でも一覧と同じく、ホイールだけなら移動、Ctrlを押しながらなら大きさ
        Viewer.MouseWheel += (_, e) =>
        {
            e.Handled = true;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { View.ZoomBy(Math.Pow(1.0018, e.Delta), e.GetPosition(View)); return; }
            if (_crossed && Environment.TickCount64 - _wheelAt < 250) { _wheelAt = Environment.TickCount64; return; } // 開いた勢いのまま、次の写真へ進まない
            _turn = Math.Sign(e.Delta) == Math.Sign(_turn) ? _turn + e.Delta : e.Delta;
            int n = _turn / 120;
            _turn %= 120;
            if (n != 0) Step(-n);
        };
        PreviewKeyDown += OnKey;
        PreviewMouseDown += (_, e) =>
        {
            if (!ViewerOpen) return;
            if (e.ChangedButton == MouseButton.XButton1) { CloseViewer(); e.Handled = true; }
        };
        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) =>
        {
            e.Effects = DragDropEffects.Link; // 指定しないと「移動した」とも受け取れる答えを返し、元のフォルダを消されかねない
            e.Handled = true;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] f)
                AddRoots(f.Select(x => Directory.Exists(x) ? x : Path.GetDirectoryName(x)!));
        };

        ApplyTile();
        Photos.ShowExif = _s.GridExif;
        Mark(GridExifBtn, _s.GridExif);
        UpdateToggles();
        UpdateEmpty();
        Loaded += (_, _) => { _lib.Start(_s.Roots); Photos.Focus(); };
        Closing += (_, _) => SaveState();
        Closed += (_, _) => { _lib.Dispose(); _updates.Stop(); };

        Theme.Changed += OnTheme;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnWindowsTheme;
        Closed += (_, _) => { Theme.Changed -= OnTheme; Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnWindowsTheme; };
    }
    int _notch;

    /// <summary>もう1つ起動されたとき、代わりにこの窓を前に出す。</summary>
    internal void BringUp()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    void OnStatus(string? t)
    {
        Busy = t != null && !_lib.Failed;
        StatusText.Text = t ?? "";
        UpdateEmpty();
        if (t == null) RetryUnread();
    }

    /// <summary>ドライブが外れていて読めなかったものを、フォルダを確かめ終えるたびに読み直せるようにする。</summary>
    void RetryUnread()
    {
        _loader.Retry();
        Photos.Exifs.Retry();
        Photos.QueueRedraw();
        if (!ViewerOpen || _gone || !View.Unreachable || _shown is not { } p) return;
        Task.Run(() => File.Exists(p.Path)).ContinueWith(t =>
        {
            if (!t.Result || !ViewerOpen || _gone || !View.Unreachable || _shown != p) return;
            _exifs.Clear();
            ShowAt(_index);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void ClearSearch() { Search.Text = ""; _searchDelay.Stop(); }

    /// <summary>狭いときは文字や、キーでも使えるものから省いて、検索欄を残す。</summary>
    void FitToolbar()
    {
        double w = Toolbar.ActualWidth;
        static Visibility If(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        ViewText.Visibility = If(w >= 920);
        SearchBox.Width = w < 480 ? 92 : w < 700 ? 140 : 248;
        SizeSlider.Width = w < 700 ? 72 : 110;
        // 大きさはCtrl+ホイールで変えられ、フォルダ名は左の一覧から分かるので、先に省く
        SizeSlider.Visibility = TitleBox.Visibility = If(w >= 640);
        GridExifBtn.Visibility = FullBtn.Visibility = If(w >= 480);
        GridInfoBtn.Visibility = If(w >= 640); // これより狭いと、パネルを出す場所もない
    }

    // ---- 更新 ----

    readonly DispatcherTimer _updates = new() { Interval = TimeSpan.FromHours(24) };
    Release? _release;

    internal void StartUpdates()
    {
        if (Environment.ProcessPath is { } exe) _ = Updater.Tidy(exe);
        _updates.Tick += (_, _) => CheckUpdate();
        _updates.Start(); // 開いたままの人にも届くように
        CheckUpdate();
        TellUpdated();
    }

    async void CheckUpdate()
    {
        if (!_s.CheckUpdates || _release != null) return;
        try { if (await Updater.Check() is { } r && _release == null) OfferUpdate(r); }
        catch { } // つながらないときは、次の機会に確かめる
    }

    /// <summary>新しい版になって初めて開いたことを知らせる。入れ替えも再起動も一瞬で、何が起きたのか分からないため。</summary>
    internal void TellUpdated()
    {
        if (Updater.Raised(_s.LastVersion, Updater.Current))
        {
            UpdatedText.Text = $"{Updater.Short(Updater.Current)}に更新しました";
            ShowChanges(Updater.Changes);
            Updated.Visibility = Visibility.Visible;
        }
        if (_s.LastVersion == Updater.Current.ToString()) return;
        _s.LastVersion = Updater.Current.ToString();
        _s.Save();
    }

    /// <summary>更新内容を並べる。GitHubの説明と同じ文を使うので、見出し・箇条書き・太字だけを読み取る。</summary>
    void ShowChanges(string text)
    {
        ChangeList.Children.Clear();
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var t = raw.Trim();
            if (t.Length == 0) continue;
            bool head = t.StartsWith("## ", StringComparison.Ordinal), item = t.StartsWith("- ", StringComparison.Ordinal);
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
            if (head) { line.Text = t[3..]; line.FontSize = 14; line.FontWeight = FontWeights.SemiBold; line.Margin = new(0, 18, 0, 4); line.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); }
            else
            {
                var parts = (item ? t[2..] : t).Split("**"); // 奇数番目が、** で囲まれた太字
                for (int i = 0; i < parts.Length; i++) line.Inlines.Add(new System.Windows.Documents.Run(parts[i]) { FontWeight = i % 2 == 1 ? FontWeights.SemiBold : FontWeights.Normal });
            }
            if (!item) { ChangeList.Children.Add(line); continue; }
            var row = new DockPanel { Margin = new(0, 4, 0, 4) }; // 折り返した行も、点の右にそろえる
            row.Children.Add(new TextBlock { Text = "•", Width = 16, LineHeight = 21 });
            row.Children.Add(line);
            ChangeList.Children.Add(row);
        }
    }

    /// <summary>画面の中央に、更新のお知らせか確認を出している。</summary>
    bool CardOpen => Updated.IsVisible || AskTrash.IsVisible;

    void Updated_Close(object sender, RoutedEventArgs e) => Updated.Visibility = Visibility.Collapsed;
    void Changes_Click(object sender, RoutedEventArgs e)
    {
        Updated.Visibility = Visibility.Collapsed;
        Launch(Updater.History);
    }

    /// <summary>設定の確認ボタン。新しい版が見つかったら、そのまま更新のボタンになる。</summary>
    async void Check_Click(object sender, RoutedEventArgs e)
    {
        if (_release != null) { Update_Click(sender, e); return; }
        CheckBtn.IsEnabled = false;
        CheckBtn.Content = "確認中…";
        string said = "最新です";
        try { if (await Updater.Check() is { } r) OfferUpdate(r, false); }
        catch { said = "確認できませんでした"; }
        CheckBtn.IsEnabled = !_updating;
        if (_release == null) CheckBtn.Content = said;
    }

    void ShowCheckBtn()
    {
        if (!CheckBtn.IsEnabled) return; // 確認や更新の途中
        CheckBtn.Content = _release is { } r ? $"{Updater.Short(r.Version)}に更新" : "今すぐ確認";
        if (_release == null) CheckBtn.Background = System.Windows.Media.Brushes.Transparent;
        else CheckBtn.SetResourceReference(BackgroundProperty, "Accent");
        CheckBtn.SetResourceReference(BorderBrushProperty, _release == null ? "Grip" : "Accent");
        CheckBtn.SetResourceReference(ForegroundProperty, _release == null ? "Fg" : "OnAccent");
    }

    bool _updating;
    internal void ShowProgress(string text)
    {
        _updating = true;
        CheckBtn.IsEnabled = false;
        CheckBtn.Content = text;
    }

    internal void OfferUpdate(Release r, bool tell = true)
    {
        _release = r;
        LookDot.Visibility = ViewLookDot.Visibility = Visibility.Visible;
        LookBtn.ToolTip = ViewLookBtn.ToolTip = $"{Updater.Short(r.Version)}に更新できます";
        if (!_updating) { CheckBtn.IsEnabled = true; ShowCheckBtn(); }
        CheckBtn.ToolTip = (r.Notes.Length > 0 ? r.Notes + "\n\n" : "") + (r.Url == null ? "ダウンロードページを開く" : "Hitomeを再起動して更新する");
        if (tell && !ViewerOpen) Toast((null, "新しいバージョンがあります"), ("右上", "設定から更新"));
    }

    async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_updating || _release is not { } r) return;
        if (r.Url == null || Environment.ProcessPath is not { } exe) { Launch(Updater.Page); return; }
        ShowProgress("ダウンロード中…");
        try
        {
            var bytes = await Updater.Download(r, p => ShowProgress($"ダウンロード中 {p}%"));
            ShowProgress("再起動します…");
            await Task.Run(() => Updater.Swap(exe, bytes));
        }
        catch (Exception x)
        {
            _updating = false;
            OfferUpdate(r with { Url = null }, false); // 書き込めない場所に置いてあるときなど。次に押したらページを開く
            MessageBox.Show(this, $"自動で更新できませんでした。\n{x.Message}\n\nダウンロードページを開きます。", "Hitome", MessageBoxButton.OK, MessageBoxImage.Warning);
            Launch(Updater.Page);
            return;
        }
        Close(); // 設定を保存し、二重起動の印を手放してから、新しい方を開く
        try { Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose(); }
        catch
        {
            // 新しい方を開けなければ、前の版に戻して開き直す
            Try(() => { Updater.Undo(exe); Process.Start(exe)?.Dispose(); });
        }
    }

    void Home_Click(object sender, RoutedEventArgs e) { Look.IsOpen = false; Launch(Updater.Home); }

    /// <summary>版とWindowsの番号だけを書き入れておく。送るかどうかは、開いたページで本人が決める。</summary>
    void Report_Click(object sender, RoutedEventArgs e)
    {
        Look.IsOpen = false;
        Launch($"{Updater.Home}/issues/new?body={Uri.EscapeDataString($"何をしたとき:\n\n何が起きた:\n\nHitome {Updater.Current} / Windows {Environment.OSVersion.Version}")}");
    }

    void UpdateOpt_Click(object sender, RoutedEventArgs e)
    {
        _s.CheckUpdates = UpdateOpt.IsChecked == true;
        CheckUpdate();
    }

    // ---- 見た目 ----

    void OnTheme() { PaintFrame(); Photos.InvalidateVisual(); }
    void OnWindowsTheme(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category == Microsoft.Win32.UserPreferenceCategory.General && _s.Theme == ThemeChoice.Auto) Dispatcher.BeginInvoke(() => Theme.Apply(_s.Theme));
    }

    internal void SetTheme(ThemeChoice c) { _s.Theme = c; Theme.Apply(c); }

    void Theme_Click(object sender, RoutedEventArgs e) =>
        SetTheme(sender == LightOpt ? ThemeChoice.Light : sender == AutoOpt ? ThemeChoice.Auto : ThemeChoice.Dark);

    void SyncSize()
    {
        _syncSize = true;
        SizeSlider.Maximum = Math.Log(Math.Max(PhotoGrid.MinSize * 1.5, Photos.MaxSize));
        SizeSlider.Value = Math.Log(Math.Min(Photos.RowHeight, Photos.MaxSize));
        _syncSize = false;
        _s.RowHeight = Photos.RowHeight;
        SizeSlider.ToolTip = $"写真の大きさ (Ctrl+ホイール)  {Photos.SizeText}";
    }

    bool _crossed;
    long _wheelAt;
    int _turn;

    /// <summary>大きさを1段階変える。一番大きいところからさらに上げると、指している写真の1枚表示になる。</summary>
    internal void StepSize(int dir, Point at)
    {
        if (!Photos.StepSize(dir, at))
        {
            if (Photos.HitTest(at) is >= 0 and var i) { _crossed = true; OpenViewer(i); }
            return;
        }
        SyncSize();
        if (_full) Toast((null, Photos.SizeText));
    }

    internal void SetGap(double v)
    {
        v = Math.Clamp(Math.Round(v), 0, GapSlider.Maximum);
        _s.Gap = Photos.LineWidth = v;
        GapSlider.Value = v;
        GapLabel.Text = v == 0 ? "なし" : $"{v:0} px";
    }

    void StepGap(int dir)
    {
        double v = Photos.LineWidth;
        SetGap(v + dir * (v + dir >= 8 ? 2 : 1));
        if (_full) Toast((null, "線の太さ  " + GapLabel.Text));
    }

    DateTime _lookClosed;
    void Look_Click(object sender, RoutedEventArgs e)
    {
        // 開いているときに押すと先に閉じるので、続けて開き直さないようにする
        if (DateTime.UtcNow - _lookClosed > TimeSpan.FromMilliseconds(250)) OpenLook(PlacementMode.Bottom);
    }
    internal void OpenLook(PlacementMode at)
    {
        (_s.Theme switch { ThemeChoice.Light => LightOpt, ThemeChoice.Auto => AutoOpt, _ => DarkOpt }).IsChecked = true;
        SyncSize();
        var button = ViewerOpen ? ViewLookBtn : LookBtn;
        TrashOpt.IsChecked = _s.AllowTrash;
        UpdateOpt.IsChecked = _s.CheckUpdates;
        AboutText.Text = $"Hitome {Updater.Current}";
        ShowCheckBtn();
        Look.Closed -= LookClosed;
        Look.Closed += LookClosed;
        Look.PlacementTarget = at == PlacementMode.Bottom ? button : ViewerOpen ? View : Photos;
        Look.Placement = at;
        Look.HorizontalOffset = at == PlacementMode.Bottom ? button.ActualWidth - 272 : 0;
        Look.VerticalOffset = at == PlacementMode.Bottom ? 6 : 0;
        Look.IsOpen = true;
    }
    void LookClosed(object? s, EventArgs e) => _lookClosed = DateTime.UtcNow;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.AddHook(OnMaximize);
        _screen.KeepInside();
        if (_s.Maximized) Maximize(false); // 前回広げたまま閉じたときは、最初から広げて出す
        PaintFrame();
        // 横2枚のタイルで足りる細かさ。長辺で指定するので、正方形に切り抜く分の余裕を持たせる
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
        ThumbLoader.HugePx = (int)Math.Clamp(Math.Max(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight) * dpi * 0.8, 2000, 4200);
    }

    /// <summary>タイトルバーの色を配色に合わせる。</summary>
    void PaintFrame()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == 0) return;
        var c = ((System.Windows.Media.SolidColorBrush)Theme.Get("Panel")).Color;
        int dark = Theme.IsLight ? 0 : 1, color = c.R | c.G << 8 | c.B << 16;
        DwmSetWindowAttribute(h, 20, ref dark, 4);
        DwmSetWindowAttribute(h, 35, ref color, 4);
    }

    /// <summary>
    /// 最大化(☐ボタンやタイトルバーのダブルクリック)を、タイトルバーのない最大化に置き換える。
    /// タスクバーは残すので、常に表示している人にも普通の最大化として使える。
    /// </summary>
    nint OnMaximize(nint h, int msg, nint wp, nint lp, ref bool handled)
    {
        if (msg == 0x0112 && ((int)wp & 0xFFF0) == 0xF030 && !_full && WindowState == WindowState.Normal) // WM_SYSCOMMAND, SC_MAXIMIZE
        {
            handled = true;
            Maximize();
        }
        else if (msg == 0x007E || (msg == 0x001A && wp == 0x2F)) Dispatcher.BeginInvoke(_screen.Refit); // 解像度、タスクバーを除いた広さの変更
        else if (msg == 0x02E0 && _full) Dispatcher.BeginInvoke(_screen.Refit); // 拡大率の違うモニターへ移った
        else if (msg == 0x0219 && wp == 0x8000) _lib.Reconnected(); // 外付けドライブがつながった
        return 0;
    }

    Rect _window; // 全画面にする前の窓
    Rect WindowRect => WindowState == WindowState.Normal ? new(Left, Top, Width, Height) : RestoreBounds;

    void SaveState()
    {
        var b = _full ? _window : WindowRect;
        if (!b.IsEmpty && double.IsFinite(b.Left + b.Top + b.Width + b.Height)) (_s.Left, _s.Top, _s.Width, _s.Height) = (b.Left, b.Top, b.Width, b.Height);
        _s.Maximized = _full;
        _s.Save();
    }

    // ---- 写真一覧 ----

    void OnLibrary(Photo[] all)
    {
        _all = all.Where(p => _s.Roots.Any(r => Library.IsUnder(p.Path, r))).ToArray();
        _tree = Folders.Build(_all, _s.Roots, _rules, _orders);
        BuildFolderList();
        Refresh(false);
    }

    void Refresh(bool toTop)
    {
        IEnumerable<Photo> q = _all.Where(p => _rules.IsVisible(p.Dir));
        foreach (var w in Search.Text.Split([' ', '　'], StringSplitOptions.RemoveEmptyEntries))
            q = q.Where(p => Folders.Relative(p.Path, _s.Roots).Contains(w, StringComparison.CurrentCultureIgnoreCase));
        var (items, groups) = Folders.Arrange(q, _s.Sort, _s.Tile ? GroupMode.None : _s.Group, _s.Roots, _orders);
        Photos.SetItems(items, groups, toTop);

        TitleText.Text = Folders.ShownName(_tree);
        CountText.Text = $"{items.Count:N0}枚";
        UpdateEmpty();

        // 閲覧中に一覧が変わっても、見ている写真を保つ
        if (ViewerOpen)
        {
            int i = _viewPath == null ? -1 : Photos.IndexOf(_viewPath);
            if (i >= 0)
            {
                bool changed = _shown is { } s && (!s.SameFile(items[i]) || s.Path != items[i].Path || (!s.HasMeta && items[i].HasMeta && View.IsFit));
                _index = i;
                if (changed || _gone) ShowAt(i); else UpdateViewerText();
            }
            else if (_shown is { } lost)
            {
                // 勝手に別の写真や一覧へ移らない。前後へ進めるよう、並びの中で本来あった場所を覚えておく
                var with = Folders.Arrange(items.Append(lost), _s.Sort, _s.Tile ? GroupMode.None : _s.Group, _s.Roots, _orders).Items;
                _index = with.FindIndex(p => p.Path == lost.Path);
                Photos.Current = Math.Min(_index, items.Count - 1);
                ShowGone();
            }
        }
    }

    void UpdateEmpty()
    {
        Empty.Visibility = Photos.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        bool none = _s.Roots.Count == 0;
        EmptyBtn.Visibility = none || (_all.Length == 0 && !Busy) ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = none ? "写真の入ったフォルダを追加\nサブフォルダもまとめて表示"
            : _all.Length > 0 && !_all.Any(p => _rules.IsVisible(p.Dir)) ? "すべてのフォルダが非表示"
            : Search.Text.Length > 0 ? "一致する写真がありません"
            : Busy ? "写真を探しています…"
            : _all.Length == 0 ? "表示できる写真が見つかりませんでした\nRAWファイルは対象外です" : "写真がありません";
    }

    void SyncBar()
    {
        Bar.Maximum = Photos.MaxOffset;
        Bar.ViewportSize = Photos.ActualHeight;
        Bar.LargeChange = Photos.ActualHeight * 0.9;
        Bar.Value = Photos.Offset;
        Bar.Visibility = Photos.MaxOffset > 0 ? Visibility.Visible : Visibility.Hidden;
    }

    void ShowScrub()
    {
        if (Photos.FirstVisible is not { } p) return;
        ScrubText.Text = _s.Group == GroupMode.Folder && !_s.Tile ? Folders.Relative(p.Dir, _s.Roots)
            : (_s.Tile || _s.Group == GroupMode.None) && _s.Sort == SortMode.Name ? p.Name : $"{p.Date:yyyy年M月}";
        ScrubLabel.Visibility = Visibility.Visible;
        double y = Bar.Maximum > 0 ? Bar.Value / Bar.Maximum * (Photos.ActualHeight - 50) : 0;
        ScrubLabel.Margin = new(0, Math.Max(0, y), 10, 0);
    }

    // ---- フォルダ ----

    /// <summary>キーボードで動かせる行。表示する写真には関わらない。null は「すべての写真」。</summary>
    string? _at;

    void BuildFolderList()
    {
        var rows = new List<FolderRow> { new() { Name = "すべての写真", Count = _all.Length, Shown = _tree.Sum(r => r.Shown) } };
        void Add(FolderRow r)
        {
            r.Expanded = _expanded.Contains(r.Path!);
            rows.Add(r);
            if (r.Expanded) r.Children.ForEach(Add);
        }
        _tree.ForEach(Add);
        _syncing = true;
        var sv = Find<ScrollViewer>(FolderList);
        double y = sv?.VerticalOffset ?? 0;
        FolderList.ItemsSource = rows;
        FadeMoving();
        if (y > 0) { FolderList.UpdateLayout(); sv!.ScrollToVerticalOffset(y); }
        // 閉じた階層の中やなくなったフォルダにいたら、見えている親へ移る
        FolderList.SelectedItem = rows.Where(r => r.Path != null && _at != null && Library.IsUnder(_at, r.Path)).MaxBy(r => r.Path!.Length) ?? rows[0];
        _at = ((FolderRow)FolderList.SelectedItem).Path;
        _syncing = false;
    }

    internal void Toggle(FolderRow r)
    {
        if (r.Children.Count == 0 || r.Path == null) return;
        if (!_expanded.Remove(r.Path)) _expanded.Add(r.Path);
        BuildFolderList();
    }

    static T? Find<T>(DependencyObject o) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(o, i);
            if ((c as T ?? Find<T>(c)) is { } hit) return hit;
        }
        return null;
    }

    void FolderCheck_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FolderRow r) SetFolderVisible(r, r.Check != true);
    }

    /// <summary>フォルダ(「すべての写真」なら全体)の表示可否を、配下ごと切り替える。</summary>
    internal void SetFolderVisible(FolderRow r, bool visible)
    {
        foreach (var p in r.Path == null ? _s.Roots.ToArray() : [r.Path]) _rules.Set(p, visible);
        OnChecked();
    }

    void OnChecked()
    {
        if (_s.RulesBefore is { } b && b.Count == _s.FolderRules.Count && !b.Except(_s.FolderRules).Any()) _s.RulesBefore = null; // もう元と同じ
        _s.Save();
        OnLibrary(_all);
    }

    /// <summary>このフォルダと、その中だけにチェックを付ける。続けて使っても、戻せるのは最初のチェック。</summary>
    internal void ShowOnly(string dir)
    {
        var path = Target?.Path;
        if (ViewerOpen) CloseViewer();
        _s.RulesBefore ??= _rules.Copy();
        foreach (var r in _s.Roots) _rules.Set(r, false);
        _rules.Set(dir, true);
        for (var d = Path.GetDirectoryName(dir); d != null && _s.Roots.Any(r => Library.IsUnder(d, r)); d = Path.GetDirectoryName(d)) _expanded.Add(d);
        _at = dir;
        ClearSearch(); // 後から絞り込み直しが走ると、先頭へ戻されてしまう
        OnChecked();
        FolderList.ScrollIntoView(FolderList.SelectedItem);
        Photos.Current = path == null ? -1 : Photos.IndexOf(path);
        if (Photos.Current >= 0) Photos.EnsureVisible(Photos.Current, false); else Photos.ScrollTo(0, false);
    }

    internal void RestoreChecks()
    {
        if (_s.RulesBefore is not { } before) return;
        _rules.Restore(before);
        _s.RulesBefore = null;
        OnChecked();
    }

    void Expander_Down(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FolderRow r) Toggle(r);
        e.Handled = true;
    }

    void FolderList_KeyDown(object sender, KeyEventArgs e)
    {
        if (FolderList.SelectedItem is not FolderRow r) return;
        if (MoveByKey(r, e)) { e.Handled = true; return; }
        if (e.Key == Key.Space) { SetFolderVisible(r, r.Check != true); RefocusFolder(); e.Handled = true; return; }
        if ((e.Key == Key.Right && !r.Expanded) || (e.Key == Key.Left && r.Expanded))
        {
            Toggle(r);
            e.Handled = true;
            RefocusFolder();
        }
    }

    void RefocusFolder() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        (FolderList.ItemContainerGenerator.ContainerFromItem(FolderList.SelectedItem) as UIElement)?.Focus());

    void FolderList_RightClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not FolderRow r) return;
        FolderMenu(r).IsOpen = true;
        e.Handled = true;
    }

    internal ContextMenu FolderMenu(FolderRow r)
    {
        var m = _folderMenu = new ContextMenu();
        var back = Item("元のチェックに戻す", RestoreChecks);
        back.IsEnabled = _s.RulesBefore != null;
        if (r.Path is not { } path)
        {
            m.Items.Add(back);
            m.Items.Add(new Separator());
            var reset = Item("すべての並び順をリセット", ResetAllOrders);
            reset.IsEnabled = _orders.Any;
            m.Items.Add(reset);
            return m;
        }
        m.Items.Add(Item("このフォルダだけ表示", () => ShowOnly(path)));
        m.Items.Add(back);
        m.Items.Add(new Separator());
        m.Items.Add(Item("エクスプローラーで開く", () => Launch(path)));
        AddMoveItems(m, r);
        if (r.IsRoot)
        {
            m.Items.Add(new Separator());
            m.Items.Add(Item("一覧から外す (ファイルは消えません)", () => RemoveRoot(path)));
        }
        return m;
    }

    void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "写真の入ったフォルダを選択", Multiselect = true };
        if (d.ShowDialog(this) == true) AddRoots(d.FolderNames);
    }

    internal void AddRoots(IEnumerable<string> dirs)
    {
        bool added = false;
        foreach (var d in dirs.Select(Path.GetFullPath))
        {
            if (_s.Roots.Any(r => Library.IsUnder(d, r))) continue; // すでに含まれている
            _s.Roots.RemoveAll(r => Library.IsUnder(r, d));
            _s.Roots.Add(d);
            _expanded.Add(d);
            added = true;
        }
        if (!added) return;
        Busy = true;
        _s.Save();
        OnLibrary(_all);
        _lib.SetRoots(_s.Roots);
    }

    void RemoveRoot(string path)
    {
        _s.Roots.Remove(path);
        _rules.Forget(path);
        if (_s.RulesBefore != null) new FolderRules(_s.RulesBefore).Forget(path);
        _s.Save();
        OnLibrary(_all);
        _lib.SetRoots(_s.Roots);
    }

    /// <summary>画面の端に触れたら、隠してあるメニューやフォルダ一覧を引き出す。</summary>
    internal void PointerMoved(Point p, bool pressed)
    {
        if (CardOpen) return; // お知らせの裏で、バーや一覧を動かさない
        if (ViewerOpen && (p - _lastMouse).Length >= 3) { _lastMouse = p; FadeChrome(true); }
        if (p.Y <= (_full ? 3 : 8) && !(ViewerOpen && pressed)) ShowBar(true);
        // 左端は、通り過ぎただけでは出さず、一瞬止まったら出す
        if (p.X > EdgeZone || pressed) _edge.Stop();
        else if (!_edge.IsEnabled) _edge.Start();
    }

    const double EdgeZone = 10;
    readonly DispatcherTimer _edge = new() { Interval = TimeSpan.FromMilliseconds(100) }, _sideTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    DateTime _sideUntil;
    ContextMenu? _folderMenu;
    bool _side;
    internal bool SideShown => _side && Side.IsVisible;

    /// <summary>フォルダ一覧を、1枚表示の上に重ねられる場所へ移す(戻す)。裏の一覧の幅は変えない。</summary>
    void LendSide(bool lend)
    {
        var to = lend ? (Grid)Content : Browser;
        if (Side.Parent == to) return;
        Browser.ColumnDefinitions[0].MinWidth = lend && _s.Sidebar ? Side.Width : 0;
        ((Grid)Side.Parent).Children.Remove(Side);
        to.Children.Add(Side);
        if (lend) Side.BorderThickness = new(0, 0, 1, 0);
    }

    /// <summary>左右のパネルの幅の範囲。写真が主役なので窓の1/4まで。狭い窓でも、はじめの幅までは広げられる。</summary>
    double PaneWidth(double want, double min, double first) => Math.Clamp(want, min, Math.Max(first, (ActualWidth > 0 ? ActualWidth : Width) / 4));
    double SideWidthIn(double want) => PaneWidth(want, 200, 280);
    double InfoWidthIn(double want) => PaneWidth(want, 220, 290);

    /// <summary>覚えている幅を、いまの窓に収まるようにして使う。覚えた値は変えないので、窓を広げると戻る。</summary>
    void FitSide()
    {
        double to = SideWidthIn(_s.SideWidth);
        if (to == Side.Width) return;
        Side.Width = to;
        if (ViewerOpen && SideDocked) Viewer.Margin = new(to, 0, 0, 0);
        if (Side.Parent != Browser && _s.Sidebar) Browser.ColumnDefinitions[0].MinWidth = to;
    }

    /// <summary>情報パネルの幅。一覧と1枚表示で同じにする。</summary>
    void FitInfo()
    {
        double to = InfoWidthIn(_s.InfoWidth);
        if (to == Info.Width) return;
        Info.Width = ListInfo.Width = to;
        LayoutInfo();
    }

    void LayoutSide()
    {
        bool docked = SideDocked, view = ViewerOpen;
        Fade.Show(Side);
        LendSide(view && docked);
        Viewer.Margin = new(view && docked ? Side.Width : 0, 0, 0, 0); // 1枚表示で固定したら、写真を右へ寄せて重ねない
        _side = false;
        _sideTimer.Stop();
        SideShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
        Grid.SetColumn(Side, docked ? 0 : 1); // 固定中は写真の横に、そうでなければ写真の上に置く
        Side.BorderThickness = new(0, 0, docked ? 0 : 1, 0);
        Side.Visibility = docked ? Visibility.Visible : Visibility.Collapsed;
        PinBtn.Content = docked ? "\uE77A" : "\uE718";
        PinBtn.ToolTip = docked ? "固定を解除 (Ctrl+B)。左端にマウスを当てると表示されます" : "開いたままにする (Ctrl+B)";
    }

    bool SideInUse
    {
        get
        {
            if (DateTime.UtcNow < _sideUntil || _folderMenu?.IsOpen == true || (Mouse.Captured is System.Windows.Media.Visual v && Side.IsAncestorOf(v))) return true;
            if (PointerIn is { } q) return q.X < Side.ActualWidth + 16;
            var p = CursorAt(); // 隣の画面へ少しはみ出しただけなら、まだ使っているとみなす
            return p.X is < 0 and > -80 && p.Y >= 0 && p.Y <= ActualHeight;
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct ScreenPoint { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out ScreenPoint p);
    /// <summary>動作確認のときだけ、実際のカーソルの代わりに使う位置。</summary>
    internal Point? TestPointer;
    /// <summary>この窓の上にあるマウスの位置。別の窓やモニターにいるときは null。</summary>
    Point? PointerIn => TestPointer ?? (IsMouseOver ? Mouse.GetPosition(this) : null);
    /// <summary>窓の外にいるときも含めた、窓から見たマウスの位置。</summary>
    Point CursorAt() => TestPointer is { } t ? t : GetCursorPos(out var p) && PresentationSource.FromVisual(this) != null ? PointFromScreen(new(p.X, p.Y)) : new(-1e6, -1e6);

    /// <summary>左隣にも画面があると、勢いよく端に当てたマウスはそのまま通り抜ける。その場合も引き出し、戻ってくるまで少し待つ。</summary>
    internal void LeftAt(Point p)
    {
        if (!(_full || WindowState == WindowState.Maximized) || p.X >= 0 || p.X < -1200 || p.Y < 0 || p.Y > ActualHeight) return;
        _sideUntil = DateTime.UtcNow.AddMilliseconds(700);
        ShowSide(true);
    }

    /// <summary>固定していないフォルダ一覧を、左端から引き出す(しまう)。</summary>
    internal void ShowSide(bool on, bool animate = true)
    {
        if (SideDocked || on == _side) return;
        _side = on;
        Fade.Show(Side);
        if (on && ViewerOpen) { LendSide(true); ShowArrow(PrevBtn, false); HideToast(null, EventArgs.Empty); }
        if (on) { Side.Visibility = Visibility.Visible; _sideTimer.Start(); }
        else
        {
            _sideTimer.Stop();
            if (Side.IsKeyboardFocusWithin) { if (ViewerOpen) View.Focus(); else Photos.Focus(); }
        }
        if (animate) Slide(SideShift, System.Windows.Media.TranslateTransform.XProperty, on, -Side.Width - 2, () => { if (!_side && !SideDocked) Side.Visibility = Visibility.Collapsed; });
    }

    /// <summary>画面の外との間を滑らせる。</summary>
    static void Slide(System.Windows.Media.TranslateTransform t, DependencyProperty axis, bool on, double away, Action hidden)
    {
        var move = new DoubleAnimation(on ? 0 : away, TimeSpan.FromMilliseconds(on ? 180 : 140)) { EasingFunction = new CubicEase { EasingMode = on ? EasingMode.EaseOut : EasingMode.EaseIn } };
        if (on && (double)t.GetValue(axis) == 0) move.From = away;
        if (!on) move.Completed += (_, _) => hidden();
        t.BeginAnimation(axis, move);
    }

    // ---- 表示メニュー ----

    static readonly (SortMode, string)[] Sorts = [(SortMode.Newest, "新しい順"), (SortMode.Oldest, "古い順"), (SortMode.Name, "ファイル名順")];
    static readonly (GroupMode, string)[] GroupNames = [(GroupMode.Month, "月ごと"), (GroupMode.Day, "日ごと"), (GroupMode.Folder, "フォルダごと"), (GroupMode.None, "まとめない")];

    void UpdateViewText() =>
        ViewText.Text = _s.Tile ? $"タイル · {Sorts.First(s => s.Item1 == _s.Sort).Item2}" : $"{GroupNames.First(g => g.Item1 == _s.Group).Item2} · {Sorts.First(s => s.Item1 == _s.Sort).Item2}";

    static MenuItem Item(string text, Action run, string? key = null, bool on = false)
    {
        var m = new MenuItem { Header = text, InputGestureText = key ?? "", IsChecked = on };
        m.Click += (_, _) => run();
        return m;
    }

    ContextMenu? _viewMenu;
    void ViewMenu_Click(object sender, RoutedEventArgs e)
    {
        var m = _viewMenu = new ContextMenu { PlacementTarget = ViewBtn, Placement = PlacementMode.Bottom };
        m.Items.Add(Item("タイル表示", ToggleTile, "T", _s.Tile));
        m.Items.Add(new Separator());
        foreach (var (g, t) in GroupNames) m.Items.Add(Item(t, () => { _s.Tile = false; ApplyTile(); SetView(_s.Sort, g); }, on: !_s.Tile && g == _s.Group));
        m.Items.Add(new Separator());
        foreach (var (s, t) in Sorts) m.Items.Add(Item(t, () => SetView(s, _s.Group), on: s == _s.Sort));
        m.IsOpen = true;
    }

    internal void SetView(SortMode s, GroupMode g)
    {
        (_s.Sort, _s.Group) = (s, g);
        UpdateViewText();
        Refresh(true);
    }

    internal void ToggleGridExif()
    {
        Photos.ShowExif = _s.GridExif = !_s.GridExif;
        Mark(GridExifBtn, _s.GridExif);
    }

    internal void ToggleTile()
    {
        _s.Tile = !_s.Tile;
        ApplyTile();
        Refresh(false); // 見ていた場所を保つ
    }

    void ApplyTile()
    {
        Photos.Tile = _s.Tile;
        SetGap(_s.Gap);
        SyncSize();
        Grid.SetColumnSpan(Photos, _s.Tile ? 2 : 1); // タイルではスクロールバーを写真の上に重ねる
        Mark(TileBtn, _s.Tile);
        UpdateViewText();
    }

    /// <summary>オンになっているボタンに色を付ける。</summary>
    static void Mark(Button b, bool on)
    {
        if (on) b.SetResourceReference(BackgroundProperty, "Press"); else b.Background = System.Windows.Media.Brushes.Transparent;
    }

    /// <summary>一覧と1枚表示で同じ項目を出す。Exifを重ねるかどうかだけは、別々に覚えている。</summary>
    ContextMenu PhotoMenu(Action toggleExif, Func<bool> exifOn)
    {
        var m = new ContextMenu();
        MenuItem exif = Item("Exifオーバーレイ", toggleExif, "E"), info = Item("情報パネル", ToggleInfo, "I");
        m.Items.Add(exif);
        m.Items.Add(info);
        m.Items.Add(new Separator());
        // 開いている間に一覧が変わっても、別の写真を移さないよう、開いたときの写真を覚えておく
        Photo? chosen = null;
        var trash = Item("ゴミ箱に移動", () => _ = MoveToTrash(chosen), "Delete");
        var line = new Separator();
        m.Opened += (_, _) =>
        {
            (exif.IsChecked, info.IsChecked) = (exifOn(), _s.ShowInfo);
            chosen = Target;
            trash.Visibility = line.Visibility = _s.AllowTrash ? Visibility.Visible : Visibility.Collapsed;
        };
        m.Items.Add(Item("エクスプローラーで表示", Reveal, "Ctrl+E"));
        m.Items.Add(Item("既定のアプリで開く", () => { if (Target is { } p) Launch(p.Path); }));
        m.Items.Add(new Separator());
        m.Items.Add(Item("ファイルをコピー", CopyFile, "Ctrl+C"));
        m.Items.Add(Item("パスをコピー", () => { if (Target is { } p) Try(() => Clipboard.SetText(p.Path)); }));
        m.Items.Add(new Separator());
        m.Items.Add(Item("このフォルダだけ表示", () => { if (Target is { } p) ShowOnly(p.Dir); }));
        m.Items.Add(new Separator());
        m.Items.Add(trash);
        m.Items.Add(line);
        m.Items.Add(Item("設定…", () => OpenLook(PlacementMode.MousePoint)));
        return m;
    }

    Photo? Target => ViewerOpen ? _gone ? null : _shown : Photos.Current >= 0 && Photos.Current < Photos.Items.Count ? Photos.Items[Photos.Current] : null;

    static void Try(Action a) { try { a(); } catch (Exception e) when (e is ExternalException or System.ComponentModel.Win32Exception or IOException) { } }
    static void Launch(string path) => Try(() => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }));
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr ctx, out IntPtr pidl, uint inAttr, out uint outAttr);
    [DllImport("shell32.dll")] static extern int SHOpenFolderAndSelectItems(IntPtr pidl, uint count, IntPtr items, uint flags);

    void Reveal() { if (Target is { } p) RevealFile(p.Path); }

    /// <summary>フォルダを開いて写真を選択する。explorer.exe /select と違い、確実に選択され、開いている窓も再利用される。</summary>
    internal static void RevealFile(string path)
    {
        var t = new Thread(() =>
        {
            bool ok = false;
            if (SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _) == 0)
            {
                ok = SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0) == 0;
                Marshal.FreeCoTaskMem(pidl);
            }
            if (!ok && Path.GetDirectoryName(path) is { } dir) Launch(dir);
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }
    void CopyFile() { if (Target is { } p) Try(() => Clipboard.SetFileDropList(new StringCollection { p.Path })); }

    // ---- 1枚表示 ----

    Photo? _shown;

    internal void OpenViewer(int i)
    {
        Viewer.Visibility = Visibility.Visible;
        Viewer.UpdateLayout();
        // 裏の一覧まで描き直すと拡大の動きが引っかかるので、隠しておく
        Browser.Visibility = Visibility.Hidden;
        View.Focus();
        ShowAt(i);
        LayoutSide();
        LayoutView();
        if (!_hinted) Toast([("Esc", "一覧へ"), ("ホイール", "前後へ"), ("Ctrl+ホイール", "拡大"), .. EdgeHints()]);
        _hinted = true;
    }
    bool _hinted;

    /// <summary>見ている写真が表示の対象から外れたとき。</summary>
    bool _gone;
    void ShowGone()
    {
        if (!_gone) { _gone = true; View.Clear(); SetExif(null); InfoPanel.Children.Clear(); }
        UpdateViewerText();
    }
    string GoneText => _shown is not { } p ? ""
        : !_s.Roots.Any(r => Library.IsUnder(p.Path, r)) ? "一覧から外したフォルダの写真です"
        : !_all.Any(x => x.Path == p.Path) ? "この写真は見つかりません\n移動または削除されたようです"
        : "写真がありません";

    void ShowAt(int i)
    {
        var items = Photos.Items;
        if (i < 0 || i >= items.Count) return;
        bool back = i < _index;
        _index = i;
        _gone = false;
        _shown = items[i];
        _viewPath = _shown.Path;
        Photos.Current = i;
        var next = i + 1 < items.Count ? items[i + 1] : null;
        var prev = i > 0 ? items[i - 1] : null;
        // 素早く送っても黒くならないよう、進む向きの小さな画像を先に読んでおく
        int dir = back ? -1 : 1;
        _loader.Want([_shown], Enumerable.Range(1, 30).Select(k => i + dir * k).Concat(Enumerable.Range(1, 6).Select(k => i - dir * k))
            .Where(k => k >= 0 && k < items.Count).Select(k => items[k]), ThumbSize.Normal);
        View.Show(_shown, back ? prev : next, back ? next : prev);
        _near = new[] { _shown, next, prev }.Where(p => p != null).Select(p => p!.Key).ToArray();
        foreach (var k in _exifs.Keys.Where(k => k != _shown.Key && k != next?.Key && k != prev?.Key).ToArray()) _exifs.Remove(k);
        foreach (var n in new[] { next, prev }) if (n is { Cloud: false }) ExifOf(n);
        _ = UpdateInfo();
    }

    /// <summary>前後の写真へ。対象から外れた写真は、ないものとして飛ばす。</summary>
    internal void Step(int d)
    {
        if (_gone) ShowAt(d > 0 ? _index : _index - 1);
        else if (Math.Clamp(_index + d, 0, Photos.Items.Count - 1) is var to && to != _index) ShowAt(to);
    }

    internal void CloseViewer()
    {
        if (!ViewerOpen) return;
        Look.IsOpen = false;
        HideToast(null, EventArgs.Empty); // 1枚表示の操作の案内を、一覧に残さない
        if (_coverInViewer) ToggleFull();
        _idle.Stop();
        Viewer.Cursor = null;
        Viewer.Visibility = Visibility.Collapsed;
        _index = -1;
        _gone = false;
        _viewPath = null;
        _shown = null;
        View.Clear();
        ExifBox.Visibility = Visibility.Collapsed;
        LayoutFull();
        Browser.Visibility = Visibility.Visible;
        Photos.InvalidateVisual();
        UpdateLayout();
        Photos.EnsureVisible(Photos.Current, false);
        Photos.Focus();
        _ = UpdateListInfo();
    }

    bool _syncZoom;
    void UpdateViewerText()
    {
        if (_shown is not { } p) return;
        _syncZoom = true;
        var (min, max, now) = View.ZoomRange;
        (ZoomSlider.Minimum, ZoomSlider.Maximum) = (min, max);
        ZoomSlider.Value = now;
        ZoomSlider.IsEnabled = !_gone;
        _syncZoom = false;
        ViewName.Text = p.Name;
        ViewSub.Text = (_gone ? "" : $"{_index + 1:N0} / {Photos.Items.Count:N0}   ·   ") + $"{p.Date:yyyy/MM/dd HH:mm}   ·   {Folders.Relative(p.Dir, _s.Roots)}";
        ZoomBtn.Content = View.IsFit ? "全体" : $"{View.ZoomPercent:0}%";
        ViewError.Text = _gone ? GoneText : View.Error ?? (View.Fetching ? "ダウンロード中…" : "");
        PrevBtn.Visibility = _index > 0 ? Visibility.Visible : Visibility.Hidden;
        NextBtn.Visibility = _index < Photos.Items.Count - (_gone ? 0 : 1) ? Visibility.Visible : Visibility.Hidden;
    }

    readonly Dictionary<string, Task<Exif>> _exifs = [];
    Exif? _exif;

    Task<Exif> ExifOf(Photo p) => _exifs.TryGetValue(p.Key, out var t) ? t : _exifs[p.Key] = Task.Run(async () =>
    {
        if (p.Cloud) await Task.Delay(250); // 通り過ぎただけでダウンロードしない
        return _near.Contains(p.Key) ? Imaging.ReadExif(p) : Exif.None; // 通り過ぎた写真は読まない。戻ってきたら読み直す
    });
    volatile string[] _near = [];

    async Task UpdateInfo()
    {
        if (_shown is not { } p || _gone) return;
        var task = ExifOf(p);
        if (!task.IsCompleted) { SetExif(null); await task; } // 先読み済みなら、待たずにそのまま切り替わる
        if (_shown?.Path != p.Path || _gone) return;
        var exif = task.Result;
        SetExif(exif);
        if (_s.ShowInfo) FillInfo(InfoPanel, p, exif);
    }

    readonly DispatcherTimer _pointed = new() { Interval = TimeSpan.FromMilliseconds(120) }; // 通り過ぎただけの写真では変えない
    Photo? _listed;

    /// <summary>一覧の情報パネル。マウスを乗せている写真、なければ青い枠の写真について出す。</summary>
    async Task UpdateListInfo()
    {
        if (ViewerOpen || !ListInfo.IsVisible || Fade.Leaving(ListInfo)) return;
        int i = Photos.Hovered >= 0 ? Photos.Hovered : Photos.Ringed;
        var p = _listed = i >= 0 && i < Photos.Items.Count ? Photos.Items[i] : null;
        if (p == null)
        {
            ListInfoPanel.Children.Clear();
            var hint = new TextBlock { Text = "カーソルで情報を表示", TextWrapping = TextWrapping.Wrap };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "Sub");
            ListInfoPanel.Children.Add(hint);
            return;
        }
        // オンラインのみの写真は、乗せただけでダウンロードしないよう、Exifを読まない
        var task = p.Cloud ? Task.FromResult(Exif.None) : Photos.Exifs.Get(p) is { } known ? Task.FromResult(known) : Task.Run(() => Imaging.ReadExif(p));
        if (!task.IsCompleted) await Task.WhenAny(task, Task.Delay(150));
        if (_listed != p) return;
        FillInfo(ListInfoPanel, p, task.IsCompleted ? task.Result : Exif.None);
        if (task.IsCompleted) return;
        var exif = await task; // 遅いドライブでは、分かる分だけ先に出しておく
        if (_listed == p) FillInfo(ListInfoPanel, p, exif);
    }

    static void FillInfo(StackPanel to, Photo p, Exif exif)
    {
        var rows = new List<(string, string)>
        {
            ("ファイル名", p.Name),
            (p.Taken == new Photo(p.Path, p.Size, p.MtimeUtc, false).Taken ? "日時" : "撮影日時", $"{p.Date:yyyy年M月d日 HH:mm:ss}"),
        };
        if (exif.Camera is { } cam) rows.Add(("カメラ", cam == exif.Model ? cam : $"{cam}  ({exif.Model})"));
        if (exif.Lens != null) rows.Add(("レンズ", exif.Lens));
        if (exif.Values.Count > 0) rows.Add(("撮影設定", string.Join("   ", exif.Values.Select(v => v.Pre + v.Value + v.Post))));
        if (p.W > 0) rows.Add(("サイズ", $"{p.W:N0} × {p.H:N0}  ({p.W * (double)p.H / 1e6:0.0}MP)"));
        rows.Add(("容量", p.Size > 1 << 20 ? $"{p.Size / 1048576.0:0.0} MB" : $"{p.Size / 1024.0:0} KB"));
        rows.Add(("フォルダ", p.Dir));
        to.Children.Clear();
        foreach (var (k, v) in rows)
        {
            var label = new TextBlock { Text = k, FontSize = 12 };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Sub");
            to.Children.Add(label);
            to.Children.Add(new TextBlock { Text = v, TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 16) });
        }
    }

    void SetExif(Exif? exif)
    {
        _exif = exif;
        ExifMain.Children.Clear();
        ExifGear.Children.Clear();
        void Put(WrapPanel to, TextBlock t, double right)
        {
            t.Margin = new(0, 0, right, 0);
            t.TextWrapping = TextWrapping.Wrap;
            to.Children.Add(t);
        }
        foreach (var v in exif?.Values ?? []) Put(ExifMain, ExifText.Value(v, 26), 24);
        foreach (var name in new[] { exif?.Camera, exif?.Lens }.OfType<string>()) Put(ExifGear, ExifText.Gear(name, 14), 20);
        UpdateToggles();
        PlaceExif();
    }

    /// <summary>撮影情報を、見えている写真の下端に合わせる。</summary>
    void PlaceExif()
    {
        var r = View.VisibleRect;
        bool on = _s.ShowExif && ViewerOpen && !r.IsEmpty && r.Width > 160 && r.Height > 120 && _exif is { IsEmpty: false };
        ExifBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;
        ExifBox.Width = r.Width;
        ExifBox.Margin = new(r.X, 0, 0, Math.Max(0, View.ActualHeight - r.Bottom));
    }

    internal void ToggleExif()
    {
        _s.ShowExif = !_s.ShowExif;
        UpdateToggles();
        PlaceExif();
        if (_s.ShowExif && _exif is { IsEmpty: true }) Toast((null, "Exifがありません"));
    }

    void UpdateToggles()
    {
        Mark(ExifBtn, _s.ShowExif);
        Mark(InfoBtn, _s.ShowInfo);
        Mark(GridInfoBtn, _s.ShowInfo);
        bool none = _exif is { IsEmpty: true };
        ExifBtn.Opacity = none ? 0.45 : 1;
        ExifBtn.ToolTip = none ? "Exifがありません" : "Exifオーバーレイを表示 (E)";
    }

    readonly System.Windows.Threading.DispatcherTimer _toast = new() { Interval = TimeSpan.FromSeconds(2.6) };

    /// <summary>キーと説明の組を、画面上部に短く表示する。</summary>
    void Toast(params (string? Key, string Text)[] items)
    {
        ToastPanel.Children.Clear();
        foreach (var (key, text) in items)
        {
            double gap = ToastPanel.Children.Count > 0 ? 18 : 0;
            if (key != null)
            {
                var cap = new Border
                {
                    CornerRadius = new(4), Padding = new(7, 1, 7, 2), Margin = new(gap, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = key, FontSize = 12, FontWeight = FontWeights.SemiBold },
                };
                cap.SetResourceReference(BackgroundProperty, "Press");
                ToastPanel.Children.Add(cap);
            }
            ToastPanel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        }
        _toast.Stop();
        _toast.Tick -= HideToast;
        _toast.Tick += HideToast;
        _toast.Start();
        ToastBox.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
    }
    void HideToast(object? s, EventArgs e)
    {
        _toast.Stop();
        ToastBox.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)));
    }

    /// <summary>一覧の全画面。写真以外を隠す。</summary>
    bool Wall => _full && _fullFromGrid;
    bool _bar;

    /// <summary>窓の上端はタイトルバーに接していて通り抜けやすいので、抜けた場合も出す。</summary>
    internal void TopAt(Point p) { if (InTitleBar(p)) ShowBar(true); }
    bool InTitleBar(Point p) => !_full && p.Y is < 0 and > -60 && p.X >= 0 && p.X <= ActualWidth;

    void LayoutBar()
    {
        bool docked = BarDocked;
        _bar = false;
        _barTimer.Stop();
        BarShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
        Grid.SetRow(TopBar, docked ? 0 : 1); // 固定中は写真の上に、そうでなければ写真に重ねて置く
        TopBar.SetResourceReference(BackgroundProperty, docked ? "Bg" : "Float");
        TopBar.BorderThickness = new(0, 0, 0, docked ? 0 : 1);
        TopBar.Visibility = docked ? Visibility.Visible : Visibility.Collapsed;
        foreach (var b in new[] { BarPinBtn, ViewPinBtn })
        {
            b.Content = docked ? "\uE77A" : "\uE718";
            b.ToolTip = docked ? "固定を解除。上端にマウスを当てると表示されます" : "バーを固定";
        }
    }
    readonly DispatcherTimer _barTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };

    void LayoutFull()
    {
        bool wall = Wall;
        LayoutBar();
        LayoutSide();
        LayoutView();
        LayoutInfo();
        Photos.Wall = wall;
        WinBtns.Visibility = wall ? Visibility.Visible : Visibility.Collapsed;
        Toolbar.Margin = new(8, 0, wall ? 0 : 12, 0);
        ViewTools.Margin = new(8, 0, _full ? 0 : 12, 0);
        ViewWinBtns.Visibility = _full ? Visibility.Visible : Visibility.Collapsed;
        foreach (var b in new[] { FullBtn, ViewFullBtn })
        {
            b.Content = _screen.Cover ? "\uE73F" : "\uE740";
            b.ToolTip = _screen.Cover ? "全画面を終了 (F / F11)" : "全画面。タスクバーも隠す (F / F11)";
        }
    }

    /// <summary>メニューの上にいるか、メニューから開いたものを使っている間は隠さない。</summary>
    bool BarInUse => AskTrash.IsVisible || (ViewerOpen ? Look.IsOpen || (Mouse.Captured is System.Windows.Media.Visual c && ViewBar.IsAncestorOf(c)) || (PointerIn is { } q ? q.Y < ViewBar.ActualHeight + 16 : InTitleBar(CursorAt())) : Look.IsOpen || _viewMenu?.IsOpen == true || Search.IsKeyboardFocusWithin || (Mouse.Captured is System.Windows.Media.Visual v && TopBar.IsAncestorOf(v))
        || (PointerIn is { } p ? p.Y < TopBar.ActualHeight + 16 : InTitleBar(CursorAt())));

    /// <summary>固定していないメニューを、上端から引き出す(しまう)。</summary>
    internal void ShowBar(bool on, bool animate = true)
    {
        if (ViewerOpen) { ShowViewBar(on, animate); return; }
        if (BarDocked || on == _bar) return;
        _bar = on;
        if (on) { TopBar.Visibility = Visibility.Visible; HideToast(null, EventArgs.Empty); _barTimer.Start(); }
        else
        {
            _barTimer.Stop();
            if (TopBar.IsKeyboardFocusWithin) Photos.Focus();
        }
        if (animate) Slide(BarShift, System.Windows.Media.TranslateTransform.YProperty, on, -58, () => { if (!_bar && !BarDocked) TopBar.Visibility = Visibility.Collapsed; });
    }
    internal bool BarShown => _bar && TopBar.IsVisible;

    bool _viewBar;
    /// <summary>1枚表示で、固定していない上のバーを上端から引き出す(しまう)。</summary>
    void ShowViewBar(bool on, bool animate)
    {
        if (BarDocked || on == _viewBar) return;
        _viewBar = on;
        if (on) { ViewBar.Visibility = Visibility.Visible; HideToast(null, EventArgs.Empty); _barTimer.Start(); }
        else
        {
            _barTimer.Stop();
            if (ViewBar.IsKeyboardFocusWithin) View.Focus();
        }
        if (animate) Slide(ViewShift, System.Windows.Media.TranslateTransform.YProperty, on, -58, () => { if (!_viewBar && !BarDocked) ViewBar.Visibility = Visibility.Collapsed; });
    }

    void LayoutView()
    {
        if (!ViewerOpen) return;
        _viewBar = false;
        _barTimer.Stop();
        ViewShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
        bool docked = BarDocked;
        ViewBar.Visibility = docked ? Visibility.Visible : Visibility.Collapsed;
        ViewBar.SetResourceReference(BackgroundProperty, docked ? "Bg" : "Float");
        ViewBar.BorderThickness = new(0, 0, 0, docked ? 0 : 1);
        View.Margin = ViewError.Margin = new(0, docked ? ViewTools.Height : 0, 0, 0); // 固定中は、写真をバーの下に収める
        FadeChrome(true);
        foreach (var b in new[] { PrevBtn, NextBtn }) ShowArrow(b, false); // マウスを左右へ寄せるまで出さない
    }

    /// <summary>前後の矢印。隠している間は押せない。</summary>
    static void ShowArrow(Button b, bool on)
    {
        if (b.IsHitTestVisible == on) return;
        b.IsHitTestVisible = on;
        b.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(on ? 100 : 200)));
    }

    void FadeChrome(bool on)
    {
        _idle.Stop();
        if (on) _idle.Start();
        Viewer.Cursor = on ? null : Cursors.None;
        double zone = Math.Clamp(View.ActualWidth * 0.15, 120, 260), x = _lastMouse.X - Viewer.Margin.Left, right = View.ActualWidth - x;
        ShowArrow(PrevBtn, on && !_side && x >= 0 && x < zone);
        ShowArrow(NextBtn, on && right >= 0 && right < zone);
    }

    bool _coverFromMax, _coverInViewer;
    internal bool CoverOn => _screen.Cover;

    /// <summary>タスクバーを残して広げる。</summary>
    internal void Maximize(bool hint = true)
    {
        if (_full) return;
        _window = WindowRect;
        _fullFromGrid = true; // 1枚表示で広げても、一覧に戻ったときは広いまま
        SetScreen(true, false, hint);
    }

    /// <summary>画面全部を使う全画面と、その前の状態を行き来する。</summary>
    internal void ToggleFull()
    {
        if (_screen.Cover) { SetScreen(_coverFromMax, false, false); return; }
        _coverFromMax = _full;
        _coverInViewer = ViewerOpen;
        if (!_full)
        {
            _window = WindowRect;
            _fullFromGrid = !ViewerOpen;
        }
        SetScreen(true, true, true);
    }

    internal void RestoreWindow() => SetScreen(false, false, false);

    void SetScreen(bool on, bool cover, bool hint)
    {
        if (!cover) _coverInViewer = false;
        _screen.Toggling = LayoutFull;
        _screen.Set(on, cover);
        if (!hint) HideToast(null, EventArgs.Empty);
        else if (ViewerOpen) { _hinted = true; Toast([.. EdgeHints(), ("E", "Exif"), ("I", "情報パネル"), ("Esc", _coverInViewer ? "全画面を終了" : "一覧に戻る")]); }
        else
        {
            (string?, string)[] keys = [.. EdgeHints(), ("E", "Exif"), ("I", "情報パネル"), ("Ctrl+ホイール", "大きさ")];
            Toast(cover ? [.. keys, ("Esc", "全画面を終了")] : keys); // 広げただけの窓は、Escでは縮まない
        }
    }

    bool InfoFits => ListArea.ActualWidth >= 660;

    /// <summary>右のパネルを出し入れする。消すときは場所をすぐ空け、写真に重ねたまま薄れさせる。変わったら true。</summary>
    static bool ShowPane(Border pane, int column, bool on, StackPanel inside)
    {
        if (on == (pane.Visibility == Visibility.Visible && !Fade.Leaving(pane))) return false;
        Grid.SetColumn(pane, on ? column : 0);
        Grid.SetColumnSpan(pane, on ? 1 : column + 1);
        Panel.SetZIndex(pane, on ? 0 : 2);
        void Hide() { pane.Visibility = Visibility.Collapsed; inside.Children.Clear(); }
        if (on) { Fade.Show(pane); pane.Visibility = Visibility.Visible; }
        else if (pane.IsVisible) Fade.Out(pane, Hide);
        else Hide();
        return true;
    }

    void LayoutInfo()
    {
        ShowPane(Info, 1, _s.ShowInfo, InfoPanel);
        NextBtn.Margin = new(12, 12, 12 + (_s.ShowInfo ? Info.Width : 0), 12); // 矢印は写真の右端に置く
        // 窓が狭いと写真の場所がなくなるので、広がるまで隠しておく
        bool list = _s.ShowInfo && InfoFits;
        ListInfoPanel.Margin = new(22, BarDocked ? 16 : 72, 22, 20);
        if (!ShowPane(ListInfo, 2, list, ListInfoPanel)) return;
        _listed = null;
        _pointed.Stop();
        if (!list) return;
        ListInfoPanel.Children.Clear();
        _pointed.Start();
    }

    internal void ToggleInfo()
    {
        _s.ShowInfo = !_s.ShowInfo;
        UpdateToggles();
        LayoutInfo();
        _ = UpdateInfo();
        if (_s.ShowInfo && !ViewerOpen && !InfoFits) Toast((null, "窓を広げると、情報パネルが出ます"));
    }

    void Back_Click(object s, RoutedEventArgs e) => CloseViewer();
    void Full_Click(object s, RoutedEventArgs e) => ToggleFull();
    void Restore_Click(object s, RoutedEventArgs e) => RestoreWindow();
    void Min_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Close_Click(object s, RoutedEventArgs e) => Close();
    void Exif_Click(object s, RoutedEventArgs e) => ToggleExif();
    void GridExif_Click(object s, RoutedEventArgs e) => ToggleGridExif();
    void Tile_Click(object s, RoutedEventArgs e) => ToggleTile();
    void Info_Click(object s, RoutedEventArgs e) => ToggleInfo();
    void Reveal_Click(object s, RoutedEventArgs e) => Reveal();
    void Zoom_Click(object s, RoutedEventArgs e) => View.ToggleActual();
    void Prev_Click(object s, RoutedEventArgs e) => Step(-1);
    void Next_Click(object s, RoutedEventArgs e) => Step(1);

    // ---- キーボード ----

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Updated.IsVisible && e.Key != Key.System)
        {
            if (e.Key is Key.Enter or Key.Escape or Key.Space) Updated.Visibility = Visibility.Collapsed;
            e.Handled = true;
            return;
        }
        if (AskTrash.IsVisible && e.Key != Key.System)
        {
            if (e.Key == Key.Escape) CloseAsk(false); else if (e.Key == Key.Enter && !e.IsRepeat) CloseAsk(true);
            e.Handled = true;
            return;
        }
        if (FolderMoving) { if (e.Key == Key.Escape) EndDrag(); e.Handled = true; return; } // 並び替えの途中は、Escでやめるだけ
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (e.Key == Key.F11) { ToggleFull(); e.Handled = true; return; }
        if (e.Key == Key.F5) { _loader.Retry(); Photos.Exifs.Retry(); Photos.QueueRedraw(); _lib.Reload(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.Z && !Search.IsKeyboardFocusWithin && Undo()) { e.Handled = true; return; }
        if (ctrl && e.Key == Key.F && ViewerOpen) CloseViewer(); // 検索は一覧で行う
        if (!Search.IsKeyboardFocusWithin && TrashByKey(e)) { e.Handled = true; return; }
        if (ViewerOpen)
        {
            e.Handled = true;
            switch (e.Key)
            {
                case Key.Right or Key.Down or Key.Space or Key.PageDown: Step(1); break;
                case Key.Left or Key.Up or Key.Back or Key.PageUp: Step(-1); break;
                case Key.Home: ShowAt(0); break;
                case Key.End: ShowAt(Photos.Items.Count - 1); break;
                case Key.Escape when _coverInViewer: ToggleFull(); break;
                case Key.Escape or Key.Enter: CloseViewer(); break;
                case Key.F: ToggleFull(); break;
                case Key.I: ToggleInfo(); break;
                case Key.B when ctrl: Sidebar_Click(null, null); break;
                case Key.C when ctrl: CopyFile(); break;
                case Key.E when ctrl: Reveal(); break;
                case Key.E when !ctrl: ToggleExif(); break;
                case Key.OemPlus or Key.Add: View.ZoomBy(1.4); break;
                case Key.OemMinus or Key.Subtract: View.ZoomBy(1 / 1.4); break;
                case Key.D0 or Key.NumPad0: View.Fit(); break;
                case Key.D1 or Key.NumPad1: View.ZoomTo(1); break;
                default: e.Handled = false; break;
            }
            return;
        }
        if (ctrl && e.Key == Key.F) { ShowBar(true); Search.Focus(); Search.SelectAll(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.B) { Sidebar_Click(null, null); e.Handled = true; return; }
        if (Search.IsKeyboardFocusWithin)
        {
            if (e.Key == Key.Escape) { Search.Text = ""; Photos.Focus(); e.Handled = true; }
            else if (e.Key is Key.Enter or Key.Down && e.Key != Key.ImeProcessed) { Photos.Focus(); e.Handled = true; }
            return;
        }
        if (e.Key == Key.Escape)
        {
            // 押すたびに、直前にしたことを1つずつ戻す。窓の大きさは変えない。タスクバーまで隠した全画面だけは、抜けられるようにする
            if (Search.Text.Length > 0) { ClearSearch(); Refresh(false); }
            else if (Photos.Ringed >= 0) Photos.Current = -1;
            else if (_screen.Cover) ToggleFull();
            e.Handled = true;
            return;
        }
        if (ctrl && e.Key == Key.C) { CopyFile(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.E) { Reveal(); e.Handled = true; return; }
        if (e.Key == Key.E && Keyboard.Modifiers == ModifierKeys.None) { ToggleGridExif(); e.Handled = true; return; }
        if (e.Key == Key.I && Keyboard.Modifiers == ModifierKeys.None) { ToggleInfo(); e.Handled = true; return; }
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.None) { ToggleFull(); e.Handled = true; return; }
        if (e.Key == Key.T && Keyboard.Modifiers == ModifierKeys.None) { ToggleTile(); e.Handled = true; return; }
        if (FolderList.IsKeyboardFocusWithin) return;
        if (Keyboard.Modifiers == ModifierKeys.None && Photos.HandleKey(e.Key)) e.Handled = true;
    }
}
