using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Hitome;

/// <summary>
/// 元の窓と、枠なしの最大化(タスクバーは残す)・全画面(画面全部)を、1回の大きさ変更で行き来する。
/// WindowState と WindowStyle を順に変える方法では、いったん元の大きさに戻る動きが見えてしまう。
/// </summary>
sealed class FullScreen(Window window)
{
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect Monitor, Work; public int Flags; }
    [StructLayout(LayoutKind.Sequential)] struct Placement { public int Length, Flags, Show, MinX, MinY, MaxX, MaxY; public Rect Normal; }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern nint GetStyle(nint h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern nint SetWindowLong(nint h, int i, nint v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int t, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint h, out Rect r);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(nint h, ref Placement p);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(nint h, ref Placement p);
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint h, int flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(nint m, ref MonitorInfo i);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint h, out Rect r);
    [DllImport("user32.dll")] static extern int MapWindowPoints(nint from, nint to, ref Rect r, int n);
    [StructLayout(LayoutKind.Sequential)] struct AppBar { public int Size; public nint Window; public int Message, Edge; public Rect Area; public nint Param; }
    [DllImport("shell32.dll")] static extern nint SHAppBarMessage(int msg, ref AppBar d);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint h, int attr, ref int v, int size);

    const int Style = -16;
    // 題名の帯・枠・最大化ボタン。最小化とシステムメニューは残し、タスクバーから普通に操作できるようにする
    const nint Frame = 0x00C50000, MaximizedBit = 0x01000000;
    const uint Changed = 0x0220; // SWP_FRAMECHANGED | SWP_NOOWNERZORDER

    Placement _place;
    Rect _rect;
    nint _style;

    /// <summary>枠なしで広がっている。</summary>
    public bool On { get; private set; }
    /// <summary>タスクバーも覆って、画面全部を使っている。</summary>
    public bool Cover { get; private set; }
    /// <summary>窓の大きさを変える直前に呼ばれる。中身の配置をここで変えれば、描き直しが1回で済む。</summary>
    public Action? Toggling;
    /// <summary>動作確認用。常に表示するタスクバーが下端にあるものとして扱う高さ(px)。</summary>
    internal static int TestTaskbar;

    public void Set(bool on, bool cover)
    {
        var h = new WindowInteropHelper(window).Handle;
        if (h == 0 || (on == On && cover == Cover)) return;
        int off = 1, restore = 0;
        DwmSetWindowAttribute(h, 3, ref off, 4); // Windowsの拡大縮小アニメーションを止める
        bool was = On;
        (On, Cover) = (on, cover);
        Toggling?.Invoke();
        if (on)
        {
            if (!was)
            {
                _place.Length = Marshal.SizeOf<Placement>();
                GetWindowPlacement(h, ref _place);
                GetWindowRect(h, out _rect);
                _style = GetStyle(h, Style);
                SetStyle(h, _style & ~(Frame | MaximizedBit));
            }
            Move(h, Area(h));
        }
        else
        {
            // 枠を戻してから、元の大きさへ直接移る
            // 外した枠だけを足す。覚えた値をそのまま戻すと、表示前に広げた場合に「非表示」まで戻って窓が消える
            SetStyle(h, GetStyle(h, Style) | (_style & Frame));
            if ((_style & MaximizedBit) != 0)
            {
                _place.Show = 1; // 最大化も枠なしで扱うので、戻る先はその前の窓
                SetWindowPlacement(h, ref _place);
            }
            else Move(h, _rect);
        }
        DwmSetWindowAttribute(h, 3, ref restore, 4);
    }

    /// <summary>タスクバーの設定や画面の解像度が変わったとき、広さを合わせ直す。</summary>
    public void Refit()
    {
        var h = new WindowInteropHelper(window).Handle;
        if (!On || h == 0 || window.WindowState == WindowState.Minimized) return;
        var to = Area(h);
        GetWindowRect(h, out var now);
        if (!now.Equals(to)) Move(h, to);
    }

    Rect Area(nint h)
    {
        var m = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(MonitorFromWindow(h, 2), ref m);
        if (Cover) return m.Monitor;
        var r = m.Work;
        if (TestTaskbar > 0) { r = m.Monitor; r.B -= TestTaskbar; return r; }
        // 自動で隠れるタスクバーは、窓が画面を完全に覆うと出てこないことがある。その辺だけ1px空ける
        bool Hidden(int edge)
        {
            var d = new AppBar { Size = Marshal.SizeOf<AppBar>(), Edge = edge, Area = m.Monitor };
            return SHAppBarMessage(0xB, ref d) != 0; // ABM_GETAUTOHIDEBAREX
        }
        if (Hidden(0) && r.L == m.Monitor.L) r.L++;
        if (Hidden(1) && r.T == m.Monitor.T) r.T++;
        if (Hidden(2) && r.R == m.Monitor.R) r.R--;
        if (Hidden(3) && r.B == m.Monitor.B) r.B--;
        return r;
    }

    /// <summary>枠の有無を変える。変えた瞬間にも中身の大きさが再計算されるので、窓を動かすまで元の大きさに固定する。</summary>
    void SetStyle(nint h, nint style)
    {
        GetClientRect(h, out var keep);
        MapWindowPoints(h, 0, ref keep, 2);
        nint Hold(nint w, int msg, nint wp, nint lp, ref bool handled)
        {
            if (msg != 0x0083) return 0; // WM_NCCALCSIZE
            Marshal.StructureToPtr(keep, lp, false);
            handled = true;
            return 0;
        }
        var source = HwndSource.FromHwnd(h);
        source?.AddHook(Hold);
        SetWindowLong(h, Style, style);
        source?.RemoveHook(Hold);
    }

    static void Move(nint h, Rect r) => SetWindowPos(h, 0, r.L, r.T, r.R - r.L, r.B - r.T, Changed);
}
