using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;

namespace Hitome;

/// <summary>
/// 消えるときだけの短いフェード。出すときと写真の並べ直しは待たせず、透明度だけを動かす。
/// Windowsでアニメーションを切っている人には、すぐに消す。
/// </summary>
static class Fade
{
    static readonly TimeSpan Short = TimeSpan.FromMilliseconds(140);

    static DoubleAnimation To0(TimeSpan time, TimeSpan wait = default) =>
        new(0, SystemParameters.ClientAreaAnimation ? time : TimeSpan.Zero) { BeginTime = wait };

    /// <summary>薄れさせ、消えきったら done を呼ぶ。途中で Show すれば、呼ばずに元へ戻る。</summary>
    public static void Out(UIElement e, Action done)
    {
        e.IsHitTestVisible = false;
        var fade = To0(Short);
        fade.Completed += (_, _) => { if (Leaving(e) && e.Opacity < 0.01) { Show(e); done(); } };
        e.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>消えていく途中か。</summary>
    public static bool Leaving(UIElement e) => !e.IsHitTestVisible;

    public static void Show(UIElement e)
    {
        e.BeginAnimation(UIElement.OpacityProperty, null);
        e.IsHitTestVisible = true;
    }

    // ---- 使っている間だけ見せるもの ----

    /// <summary>
    /// スクロールバーと、幅を変える境目につける。動いたときと、カーソルを合わせている間だけ出す。
    /// 透明なだけで場所は空けたままなので、出ても消えても、中身の並びは動かない。
    /// </summary>
    public static readonly DependencyProperty IdleProperty =
        DependencyProperty.RegisterAttached("Idle", typeof(bool), typeof(Fade), new(false, Attach));
    public static bool GetIdle(DependencyObject d) => (bool)d.GetValue(IdleProperty);
    public static void SetIdle(DependencyObject d, bool on) => d.SetValue(IdleProperty, on);

    static void Attach(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Control c || e.NewValue is not true) return;
        c.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.Zero));
        if (c is ScrollBar bar) bar.ValueChanged += (_, _) => Used(c);
        c.MouseEnter += (_, _) => Used(c);
        c.MouseLeave += (_, _) => Used(c);
        c.LostMouseCapture += (_, _) => Used(c);
    }

    static void Used(Control c)
    {
        c.BeginAnimation(UIElement.OpacityProperty, null);
        if (c.IsMouseOver || c.IsMouseCaptureWithin) return;
        // スクロールバーは読み返すことがあるので少し残し、境目の線は離れたらすぐ消し始める
        c.BeginAnimation(UIElement.OpacityProperty, c is ScrollBar ? To0(TimeSpan.FromSeconds(0.3), TimeSpan.FromSeconds(1)) : To0(Short));
    }
}
