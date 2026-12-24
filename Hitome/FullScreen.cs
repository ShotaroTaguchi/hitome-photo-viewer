using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Hitome;

/// <summary>
/// 枠なしの全画面と元の状態を、1回の大きさ変更で行き来する。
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
    [DllImport("user32.dll")] static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint h, int flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(nint m, ref MonitorInfo i);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint h, out Rect r);
    [DllImport("user32.dll")] static extern int MapWindowPoints(nint from, nint to, ref Rect r, int n);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint h, int attr, ref int v, int size);

    const int Style = -16, Maximized = 3;
    const nint Frame = 0x00CF0000, MaximizedBit = 0x01000000; // WS_OVERLAPPEDWINDOW, WS_MAXIMIZE
    const uint Changed = 0x0220; // SWP_FRAMECHANGED | SWP_NOOWNERZORDER

    Placement _place;
    Rect _rect;
    nint _style;

    public bool On { get; private set; }
    /// <summary>窓の大きさを変える直前に呼ばれる。中身の配置をここで変えれば、描き直しが1回で済む。</summary>
    public Action? Toggling;

    public void Toggle()
    {
        var h = new WindowInteropHelper(window).Handle;
        if (h == 0) return;
        int off = 1, on = 0;
        DwmSetWindowAttribute(h, 3, ref off, 4); // Windowsの拡大縮小アニメーションを止める
        On = !On;
        Toggling?.Invoke();
        if (On)
        {
            _place.Length = Marshal.SizeOf<Placement>();
            GetWindowPlacement(h, ref _place);
            GetWindowRect(h, out _rect);
            _style = GetStyle(h, Style);
            var m = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            GetMonitorInfo(MonitorFromWindow(h, 2), ref m);
            SetStyle(h, _style & ~(Frame | MaximizedBit));
            Move(h, m.Monitor);
        }
        else
        {
            // 枠を戻してから、元の大きさへ直接移る
            SetStyle(h, _style & ~MaximizedBit);
            if ((_style & MaximizedBit) != 0)
            {
                ShowWindow(h, Maximized);
                _place.Show = Maximized;
                SetWindowPlacement(h, ref _place); // 最大化を解除したときの位置を元どおりにする
            }
            else Move(h, _rect);
        }
        DwmSetWindowAttribute(h, 3, ref on, 4);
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
