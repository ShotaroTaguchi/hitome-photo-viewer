using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;

namespace Hitome;

/// <summary>
/// 使っていないスクロールバーを隠す。動いたときと、カーソルを合わせている間だけ出す。
/// 透明なだけで場所は空けたままなので、出ても消えても、中身の並びは動かない。
/// </summary>
static class AutoHide
{
    public static readonly DependencyProperty OnProperty =
        DependencyProperty.RegisterAttached("On", typeof(bool), typeof(AutoHide), new(false, Attach));
    public static bool GetOn(DependencyObject d) => (bool)d.GetValue(OnProperty);
    public static void SetOn(DependencyObject d, bool on) => d.SetValue(OnProperty, on);

    static void Attach(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollBar bar || e.NewValue is not true) return;
        bar.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.Zero));
        bar.ValueChanged += (_, _) => Show(bar);
        bar.MouseEnter += (_, _) => Show(bar);
        bar.MouseLeave += (_, _) => Show(bar);
        bar.LostMouseCapture += (_, _) => Show(bar);
    }

    static void Show(ScrollBar bar)
    {
        bar.BeginAnimation(UIElement.OpacityProperty, null);
        if (bar.IsMouseOver || bar.IsMouseCaptureWithin) return;
        bar.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(0.3)) { BeginTime = TimeSpan.FromSeconds(1) });
    }
}
