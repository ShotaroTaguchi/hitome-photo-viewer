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
    bool _syncing, _full;
    WindowState _beforeFull;
    int _index = -1;
    string? _viewPath;
    Point _lastMouse;

    internal int LibraryCount => _all.Length;
    internal bool Busy { get; private set; } = true;
    internal bool ViewerOpen => _index >= 0;

    public MainWindow()
    {
        InitializeComponent();
        _loader = new(_store);
        _lib = new(_store);
        Photos.Loader = View.Loader = _loader;
        Photos.RowHeight = SizeSlider.Value = _s.RowHeight;
        Side.Visibility = _s.Sidebar ? Visibility.Visible : Visibility.Collapsed;
        Info.Visibility = _s.ShowInfo ? Visibility.Visible : Visibility.Collapsed;
        foreach (var r in _s.Roots) _expanded.Add(r);

        Width = Math.Max(MinWidth, _s.Width);
        Height = Math.Max(MinHeight, _s.Height);
        if (_s.Left + 100 < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
            && _s.Left + Width > SystemParameters.VirtualScreenLeft + 100
            && _s.Top >= SystemParameters.VirtualScreenTop
            && _s.Top + 60 < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight)
        { Left = _s.Left; Top = _s.Top; }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (_s.Maximized) WindowState = WindowState.Maximized;

        _loader.Loaded += Photos.QueueRedraw;
        _lib.Changed += all => Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => OnLibrary(all));
        _lib.Status += t => Dispatcher.BeginInvoke(() => { Busy = t != null; StatusText.Text = t ?? ""; });

        Photos.Opened += OpenViewer;
        Photos.Scrolled += SyncBar;
        Photos.ContextMenu = PhotoMenu();
        Photos.ContextMenuOpening += (_, e) => { if (Photos.HitTest(Mouse.GetPosition(Photos)) < 0) e.Handled = true; };
        View.ContextMenu = PhotoMenu();
        View.Changed += UpdateViewerText;

        Bar.Scroll += (_, e) =>
        {
            Photos.ScrollTo(e.NewValue, e.ScrollEventType is ScrollEventType.LargeIncrement or ScrollEventType.LargeDecrement);
            if (e.ScrollEventType == ScrollEventType.ThumbTrack) ShowScrub(); else ScrubLabel.Visibility = Visibility.Collapsed;
        };
        Bar.LostMouseCapture += (_, _) => ScrubLabel.Visibility = Visibility.Collapsed;
        SizeSlider.ValueChanged += (_, _) => { Photos.RowHeight = SizeSlider.Value; _s.RowHeight = Photos.RowHeight; };
        Search.TextChanged += (_, _) =>
        {
            SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _searchDelay.Stop(); _searchDelay.Start();
        };
        _searchDelay.Tick += (_, _) => { _searchDelay.Stop(); Refresh(true); };
        FolderList.SelectionChanged += (_, _) =>
        {
            if (_syncing || FolderList.SelectedItem is not FolderRow r) return;
            _s.Folder = r.Path;
            Refresh(true);
        };
        FolderList.MouseDoubleClick += (_, _) => { if (FolderList.SelectedItem is FolderRow r) Toggle(r); };
        FolderList.PreviewKeyDown += FolderList_KeyDown;
        FolderList.PreviewMouseRightButtonUp += FolderList_RightClick;

        _idle.Tick += (_, _) => { if (!Chrome.IsMouseOver || !IsActive || Mouse.DirectlyOver == View) FadeChrome(false); };
        Viewer.MouseMove += (_, e) =>
        {
            var p = e.GetPosition(this);
            if ((p - _lastMouse).Length < 3) return;
            _lastMouse = p;
            FadeChrome(true);
        };

        PreviewMouseWheel += (_, e) =>
        {
            if (ViewerOpen || Keyboard.Modifiers != ModifierKeys.Control) return;
            SizeSlider.Value *= Math.Pow(1.0012, e.Delta);
            e.Handled = true;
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
            if (e.Data.GetData(DataFormats.FileDrop) is string[] f)
                AddRoots(f.Select(x => Directory.Exists(x) ? x : Path.GetDirectoryName(x)!));
        };

        UpdateViewText();
        UpdateEmpty();
        Loaded += (_, _) => { _lib.Start(_s.Roots); Photos.Focus(); };
        Closing += (_, _) => SaveState();
        Closed += (_, _) => _lib.Dispose();
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        int dark = 1, color = 0x1B1B1B;
        DwmSetWindowAttribute(h, 20, ref dark, 4);
        DwmSetWindowAttribute(h, 35, ref color, 4);
    }

    void SaveState()
    {
        if (_full) ToggleFull();
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (!b.IsEmpty) (_s.Left, _s.Top, _s.Width, _s.Height) = (b.Left, b.Top, b.Width, b.Height);
        _s.Maximized = WindowState == WindowState.Maximized;
        _s.Save();
    }

    // ---- 写真一覧 ----

    void OnLibrary(Photo[] all)
    {
        _all = all.Where(p => _s.Roots.Any(r => Library.IsUnder(p.Path, r))).ToArray();
        _tree = Folders.Build(_all, _s.Roots);
        BuildFolderList();
        Refresh(false);
    }

    void Refresh(bool toTop)
    {
        IEnumerable<Photo> q = _all;
        if (_s.Folder is { } f) q = q.Where(p => Library.IsUnder(p.Path, f));
        foreach (var w in Search.Text.Split([' ', '　'], StringSplitOptions.RemoveEmptyEntries))
            q = q.Where(p => Folders.Relative(p.Path, _s.Roots).Contains(w, StringComparison.CurrentCultureIgnoreCase));
        var (items, groups) = Folders.Arrange(q, _s.Sort, _s.Group, _s.Roots);
        Photos.SetItems(items, groups, toTop);

        TitleText.Text = _s.Folder == null ? "すべての写真" : (FolderList.SelectedItem as FolderRow)?.Name ?? Path.GetFileName(_s.Folder);
        CountText.Text = $"{items.Count:N0}枚";
        UpdateEmpty();

        // 閲覧中に一覧が変わっても、見ている写真を保つ
        if (ViewerOpen)
        {
            int i = _viewPath == null ? -1 : Photos.IndexOf(_viewPath);
            if (i >= 0)
            {
                bool changed = _shown is { } s && !s.SameFile(items[i]);
                _index = i;
                if (changed) ShowAt(i); else UpdateViewerText();
            }
            else if (items.Count == 0) CloseViewer();
            else ShowAt(Math.Min(_index, items.Count - 1));
        }
    }

    void UpdateEmpty()
    {
        Empty.Visibility = Photos.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        bool none = _s.Roots.Count == 0;
        EmptyBtn.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = none ? "写真の入ったフォルダを追加してください\nサブフォルダの中まで、まとめて一覧できます"
            : Search.Text.Length > 0 ? "一致する写真がありません"
            : Busy ? "写真を探しています…" : "写真がありません";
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
        ScrubText.Text = _s.Group == GroupMode.Folder ? Folders.Relative(p.Dir, _s.Roots)
            : _s.Group == GroupMode.None && _s.Sort == SortMode.Name ? p.Name : $"{p.Date:yyyy年M月}";
        ScrubLabel.Visibility = Visibility.Visible;
        double y = Bar.Maximum > 0 ? Bar.Value / Bar.Maximum * (Photos.ActualHeight - 50) : 0;
        ScrubLabel.Margin = new(0, Math.Max(0, y), 10, 0);
    }

    // ---- フォルダ ----

    void BuildFolderList()
    {
        var rows = new List<FolderRow> { new() { Name = "すべての写真", Count = _all.Length } };
        void Add(FolderRow r)
        {
            r.Expanded = _expanded.Contains(r.Path!);
            rows.Add(r);
            if (r.Expanded) r.Children.ForEach(Add);
        }
        _tree.ForEach(Add);
        _syncing = true;
        FolderList.ItemsSource = rows;
        FolderList.SelectedItem = rows.FirstOrDefault(r => string.Equals(r.Path, _s.Folder, StringComparison.OrdinalIgnoreCase));
        _syncing = false;
    }

    void Toggle(FolderRow r)
    {
        if (r.Children.Count == 0 || r.Path == null) return;
        if (!_expanded.Remove(r.Path)) _expanded.Add(r.Path);
        else if (_s.Folder != null && !string.Equals(_s.Folder, r.Path, StringComparison.OrdinalIgnoreCase) && Library.IsUnder(_s.Folder, r.Path))
        { _s.Folder = r.Path; BuildFolderList(); Refresh(true); return; }
        BuildFolderList();
    }

    void Expander_Down(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FolderRow r) Toggle(r);
        e.Handled = true;
    }

    void FolderList_KeyDown(object sender, KeyEventArgs e)
    {
        if (FolderList.SelectedItem is not FolderRow r) return;
        if ((e.Key == Key.Right && !r.Expanded) || (e.Key == Key.Left && r.Expanded))
        {
            Toggle(r);
            e.Handled = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                (FolderList.ItemContainerGenerator.ContainerFromItem(FolderList.SelectedItem) as UIElement)?.Focus());
        }
    }

    void FolderList_RightClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not FolderRow { Path: { } path } r) return;
        var m = new ContextMenu();
        m.Items.Add(Item("エクスプローラーで開く", () => Launch(path)));
        if (r.IsRoot)
        {
            m.Items.Add(new Separator());
            m.Items.Add(Item("一覧から外す (ファイルは消えません)", () => RemoveRoot(path)));
        }
        m.IsOpen = true;
        e.Handled = true;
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
        _s.Folder = null;
        _s.Save();
        OnLibrary(_all);
        _lib.SetRoots(_s.Roots);
    }

    void RemoveRoot(string path)
    {
        _s.Roots.Remove(path);
        if (_s.Folder != null && Library.IsUnder(_s.Folder, path)) _s.Folder = null;
        _s.Save();
        OnLibrary(_all);
        _lib.SetRoots(_s.Roots);
    }

    void Sidebar_Click(object? sender, RoutedEventArgs? e)
    {
        _s.Sidebar = !_s.Sidebar;
        Side.Visibility = _s.Sidebar ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---- 表示メニュー ----

    static readonly (SortMode, string)[] Sorts = [(SortMode.Newest, "新しい順"), (SortMode.Oldest, "古い順"), (SortMode.Name, "ファイル名順")];
    static readonly (GroupMode, string)[] GroupNames = [(GroupMode.Month, "月ごと"), (GroupMode.Day, "日ごと"), (GroupMode.Folder, "フォルダごと"), (GroupMode.None, "まとめない")];

    void UpdateViewText() =>
        ViewText.Text = $"{GroupNames.First(g => g.Item1 == _s.Group).Item2} · {Sorts.First(s => s.Item1 == _s.Sort).Item2}";

    static MenuItem Item(string text, Action run, string? key = null, bool on = false)
    {
        var m = new MenuItem { Header = text, InputGestureText = key ?? "", IsChecked = on };
        m.Click += (_, _) => run();
        return m;
    }

    void ViewMenu_Click(object sender, RoutedEventArgs e)
    {
        var m = new ContextMenu { PlacementTarget = ViewBtn, Placement = PlacementMode.Bottom };
        foreach (var (g, t) in GroupNames) m.Items.Add(Item(t, () => SetView(_s.Sort, g), on: g == _s.Group));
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

    ContextMenu PhotoMenu()
    {
        var m = new ContextMenu();
        m.Items.Add(Item("エクスプローラーで表示", Reveal, "Ctrl+E"));
        m.Items.Add(Item("既定のアプリで開く", () => { if (Target is { } p) Launch(p.Path); }));
        m.Items.Add(new Separator());
        m.Items.Add(Item("ファイルをコピー", CopyFile, "Ctrl+C"));
        m.Items.Add(Item("パスをコピー", () => { if (Target is { } p) Try(() => Clipboard.SetText(p.Path)); }));
        m.Items.Add(new Separator());
        m.Items.Add(Item("このフォルダだけを表示", () => { if (Target is { } p) GoToFolder(p.Dir); }));
        return m;
    }

    Photo? Target => ViewerOpen ? _shown : Photos.Current >= 0 && Photos.Current < Photos.Items.Count ? Photos.Items[Photos.Current] : null;

    internal void GoToFolder(string dir)
    {
        var path = Target?.Path;
        if (ViewerOpen) CloseViewer();
        _s.Folder = dir;
        for (var d = Path.GetDirectoryName(dir); d != null && _s.Roots.Any(r => Library.IsUnder(d, r)); d = Path.GetDirectoryName(d)) _expanded.Add(d);
        Search.Text = "";
        BuildFolderList();
        if (FolderList.SelectedItem != null) FolderList.ScrollIntoView(FolderList.SelectedItem);
        Refresh(true);
        if (path != null) { Photos.Current = Photos.IndexOf(path); Photos.EnsureVisible(Photos.Current, false); }
    }

    static void Try(Action a) { try { a(); } catch (Exception e) when (e is ExternalException or System.ComponentModel.Win32Exception or IOException) { } }
    static void Launch(string path) => Try(() => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }));
    void Reveal() { if (Target is { } p) Try(() => Process.Start("explorer.exe", $"/select,\"{p.Path}\"")); }
    void CopyFile() { if (Target is { } p) Try(() => Clipboard.SetFileDropList(new StringCollection { p.Path })); }

    // ---- 1枚表示 ----

    Photo? _shown;

    internal void OpenViewer(int i)
    {
        Viewer.Visibility = Visibility.Visible;
        Viewer.UpdateLayout();
        ShowAt(i);
        FadeChrome(true);
    }

    void ShowAt(int i)
    {
        var items = Photos.Items;
        if (i < 0 || i >= items.Count) return;
        bool back = i < _index;
        _index = i;
        _shown = items[i];
        _viewPath = _shown.Path;
        Photos.Current = i;
        var next = i + 1 < items.Count ? items[i + 1] : null;
        var prev = i > 0 ? items[i - 1] : null;
        View.Show(_shown, back ? prev : next, back ? next : prev);
        UpdateInfo();
    }

    internal void Step(int d) => ShowAt(Math.Clamp(_index + d, 0, Photos.Items.Count - 1));

    internal void CloseViewer()
    {
        if (!ViewerOpen) return;
        if (_full) ToggleFull();
        _idle.Stop();
        Viewer.Cursor = null;
        Viewer.Visibility = Visibility.Collapsed;
        _index = -1;
        _viewPath = null;
        _shown = null;
        View.Clear();
        UpdateLayout();
        Photos.EnsureVisible(Photos.Current, false);
        Photos.Focus();
    }

    void UpdateViewerText()
    {
        if (_shown is not { } p) return;
        ViewName.Text = p.Name;
        ViewSub.Text = $"{_index + 1:N0} / {Photos.Items.Count:N0}   ·   {p.Date:yyyy/MM/dd HH:mm}   ·   {Folders.Relative(p.Dir, _s.Roots)}";
        ZoomBtn.Content = View.IsFit ? "全体" : $"{View.ZoomPercent:0}%";
        ViewError.Text = View.Error ?? "";
        PrevBtn.Visibility = _index > 0 ? Visibility.Visible : Visibility.Hidden;
        NextBtn.Visibility = _index < Photos.Items.Count - 1 ? Visibility.Visible : Visibility.Hidden;
    }

    async void UpdateInfo()
    {
        if (!_s.ShowInfo || _shown is not { } p) return;
        var exif = await Task.Run(() => Imaging.ReadExif(p));
        if (_shown?.Path != p.Path) return;
        var rows = new List<(string, string)>
        {
            ("ファイル名", p.Name),
            (p.Taken == new Photo(p.Path, p.Size, p.MtimeUtc, false).Taken ? "日時" : "撮影日時", $"{p.Date:yyyy年M月d日 HH:mm:ss}"),
        };
        rows.AddRange(exif);
        if (p.W > 0) rows.Add(("サイズ", $"{p.W:N0} × {p.H:N0}  ({p.W * (double)p.H / 1e6:0.0}MP)"));
        rows.Add(("容量", p.Size > 1 << 20 ? $"{p.Size / 1048576.0:0.0} MB" : $"{p.Size / 1024.0:0} KB"));
        rows.Add(("フォルダ", p.Dir));
        InfoPanel.Children.Clear();
        foreach (var (k, v) in rows)
        {
            InfoPanel.Children.Add(new TextBlock { Text = k, FontSize = 11.5, Foreground = (System.Windows.Media.Brush)FindResource("Sub") });
            InfoPanel.Children.Add(new TextBlock { Text = v, TextWrapping = TextWrapping.Wrap, Margin = new(0, 3, 0, 16) });
        }
    }

    void FadeChrome(bool on)
    {
        _idle.Stop();
        if (on) _idle.Start();
        Viewer.Cursor = on ? null : Cursors.None;
        Chrome.IsHitTestVisible = on;
        Chrome.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(on ? 100 : 300)));
    }

    void ToggleFull()
    {
        _full = !_full;
        if (_full)
        {
            _beforeFull = WindowState;
            // 最大化のままだとタスクバーが残るため、いったん戻してから枠を外す
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = _beforeFull;
        }
    }

    internal void ToggleInfo()
    {
        _s.ShowInfo = !_s.ShowInfo;
        Info.Visibility = _s.ShowInfo ? Visibility.Visible : Visibility.Collapsed;
        UpdateInfo();
    }

    void Back_Click(object s, RoutedEventArgs e) => CloseViewer();
    void Full_Click(object s, RoutedEventArgs e) => ToggleFull();
    void Info_Click(object s, RoutedEventArgs e) => ToggleInfo();
    void Reveal_Click(object s, RoutedEventArgs e) => Reveal();
    void Zoom_Click(object s, RoutedEventArgs e) => View.ToggleActual();
    void Prev_Click(object s, RoutedEventArgs e) => Step(-1);
    void Next_Click(object s, RoutedEventArgs e) => Step(1);

    // ---- キーボード ----

    void OnKey(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (e.Key == Key.F11) { ToggleFull(); e.Handled = true; return; }
        if (ViewerOpen)
        {
            e.Handled = true;
            switch (e.Key)
            {
                case Key.Right or Key.Down or Key.Space or Key.PageDown: Step(1); break;
                case Key.Left or Key.Up or Key.Back or Key.PageUp: Step(-1); break;
                case Key.Home: ShowAt(0); break;
                case Key.End: ShowAt(Photos.Items.Count - 1); break;
                case Key.Escape when _full: ToggleFull(); break;
                case Key.Escape or Key.Enter: CloseViewer(); break;
                case Key.F: ToggleFull(); break;
                case Key.I: ToggleInfo(); break;
                case Key.C when ctrl: CopyFile(); break;
                case Key.E when ctrl: Reveal(); break;
                case Key.OemPlus or Key.Add: View.ZoomBy(1.4); break;
                case Key.OemMinus or Key.Subtract: View.ZoomBy(1 / 1.4); break;
                case Key.D0 or Key.NumPad0: View.Fit(); break;
                case Key.D1 or Key.NumPad1: View.ZoomTo(1); break;
                default: e.Handled = false; break;
            }
            return;
        }
        if (ctrl && e.Key == Key.F) { Search.Focus(); Search.SelectAll(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.B) { Sidebar_Click(null, null); e.Handled = true; return; }
        if (e.Key == Key.F5) { _lib.Rescan(); e.Handled = true; return; }
        if (Search.IsKeyboardFocusWithin)
        {
            if (e.Key == Key.Escape) { Search.Text = ""; Photos.Focus(); e.Handled = true; }
            else if (e.Key is Key.Enter or Key.Down && e.Key != Key.ImeProcessed) { Photos.Focus(); e.Handled = true; }
            return;
        }
        if (ctrl && e.Key == Key.C) { CopyFile(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.E) { Reveal(); e.Handled = true; return; }
        if (FolderList.IsKeyboardFocusWithin) return;
        if (Keyboard.Modifiers == ModifierKeys.None && Photos.HandleKey(e.Key)) e.Handled = true;
    }
}
