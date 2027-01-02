using System.Windows;

namespace Hitome;

/// <summary>上のバーとフォルダ一覧の固定。ピンはいつも出し、押せばその場で効く。窓、最大化、全画面で共通。</summary>
public partial class MainWindow
{
    bool BarDocked => _s.TopBarPinned;
    /// <summary>フォルダ一覧は、一覧では最初から固定なので、同じ扱いにすると写真を開くたびに小さくなる。1枚表示では別に覚える。</summary>
    bool SideDocked => ViewerOpen ? _s.ViewSidebar : _s.Sidebar;

    void BarPin_Click(object sender, RoutedEventArgs e)
    {
        _s.TopBarPinned = !_s.TopBarPinned;
        LayoutBar();
        LayoutView();
        LayoutInfo();
        if (!BarDocked) ShowBar(true, false); // 外したときは、マウスが離れるまで見せておく
    }

    internal void Sidebar_Click(object? sender, RoutedEventArgs? e)
    {
        bool was = SideDocked;
        if (ViewerOpen) _s.ViewSidebar = !_s.ViewSidebar; else _s.Sidebar = !_s.Sidebar;
        LayoutSide();
        if (!was) return;
        // 写真はすぐ広げ、フォルダ一覧はその上に重ねたまま薄れさせる
        if (ViewerOpen) LendSide(true);
        Side.Visibility = Visibility.Visible;
        Fade.Out(Side, () => { if (!_side && !SideDocked) Side.Visibility = Visibility.Collapsed; });
    }

    /// <summary>固定する。外したときは、マウスが離れるまでそのまま見せておく。</summary>
    void Pin_Click(object sender, RoutedEventArgs e)
    {
        Sidebar_Click(null, null);
        if (!SideDocked) ShowSide(true, false);
    }

    /// <summary>端に寄せると出るものの案内。固定して見えているものは省く。</summary>
    IEnumerable<(string? Key, string Text)> EdgeHints()
    {
        if (!BarDocked) yield return ("上端", "メニュー");
        if (!SideDocked) yield return ("左端", "フォルダ");
    }
}
