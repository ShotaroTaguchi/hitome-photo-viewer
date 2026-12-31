using System.Windows;

namespace Hitome;

/// <summary>上のバーとフォルダ一覧の固定。ピンはいつも出し、押せばその場で効く。窓、最大化、全画面で別々に覚える。</summary>
public partial class MainWindow
{
    enum Screen { Window, Max, Full }

    /// <summary>一覧の広がり方。1枚表示だけを全画面にしている間は、戻ったときの広さとして数える。</summary>
    Screen ListScreen => !Wall ? Screen.Window : _screen.Cover && !_coverInViewer ? Screen.Full : Screen.Max;
    Screen ViewScreen => !_full ? Screen.Window : _screen.Cover ? Screen.Full : Screen.Max;

    bool BarPinned(Screen at) => at switch { Screen.Max => _s.TopBarPinnedMax, Screen.Full => _s.TopBarPinnedFull, _ => _s.TopBarPinned };
    bool BarDocked => BarPinned(ListScreen);
    bool ViewDocked => BarPinned(ViewScreen);

    bool ListSideDocked => ListScreen switch { Screen.Max => _s.SidebarMax, Screen.Full => _s.SidebarFull, _ => _s.Sidebar };
    /// <summary>一覧では最初から固定なので、同じ扱いにすると写真を開くたびに小さくなる。1枚表示では別に覚える。</summary>
    bool ViewSideDocked => ViewScreen switch { Screen.Max => _s.ViewSidebarMax, Screen.Full => _s.ViewSidebarFull, _ => _s.ViewSidebar };
    /// <summary>いま見ている画面で、フォルダ一覧が固定されているか。</summary>
    bool SideDocked => ViewerOpen ? ViewSideDocked : ListSideDocked;

    void BarPin_Click(object sender, RoutedEventArgs e)
    {
        var at = ViewerOpen ? ViewScreen : ListScreen;
        bool on = !BarPinned(at);
        if (at == Screen.Max) _s.TopBarPinnedMax = on;
        else if (at == Screen.Full) _s.TopBarPinnedFull = on;
        else _s.TopBarPinned = on;
        LayoutBar();
        LayoutView();
        LayoutInfo();
        if (!on) ShowBar(true, false); // 外したときは、マウスが離れるまで見せておく
    }

    internal void Sidebar_Click(object? sender, RoutedEventArgs? e)
    {
        bool on = !SideDocked;
        if (ViewerOpen)
        {
            if (ViewScreen == Screen.Max) _s.ViewSidebarMax = on;
            else if (ViewScreen == Screen.Full) _s.ViewSidebarFull = on;
            else _s.ViewSidebar = on;
        }
        else if (ListScreen == Screen.Max) _s.SidebarMax = on;
        else if (ListScreen == Screen.Full) _s.SidebarFull = on;
        else _s.Sidebar = on;
        LayoutSide();
    }

    /// <summary>固定する。外したときは、マウスが離れるまでそのまま見せておく。</summary>
    void Pin_Click(object sender, RoutedEventArgs e)
    {
        Sidebar_Click(null, null);
        if (!SideDocked) ShowSide(true, false);
    }
}