using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Hitome;

public enum ThemeChoice { Dark, Light, Auto }

/// <summary>配色。画面の色はすべてここの名前で参照し、切り替えると開いたまま反映される。</summary>
static class Theme
{
    static readonly (string Key, string Dark, string Light)[] Palette =
    [
        // 暗いほうは黒に寄せる。真っ黒にはせず、手前に重なるものほど明るくする
        ("Bg",        "#0A0A0A",   "#FFFFFF"),   // 一覧の背景。写真を区切る線の色にもなる
        ("Panel",     "#0A0A0A",   "#F6F6F6"),   // フォルダ一覧と情報パネル。暗いほうは背景とひと続きに見せる
        ("Pop",       "#1A1A1A",   "#FFFFFF"),
        ("Line",      "#2E2E2E",   "#DEDEDE"),
        ("Field",     "#171717",   "#F1F1F1"),
        ("Cell",      "#181818",   "#EBEBEB"),   // 読み込み中の枠
        ("Stage",     "#0A0A0A",   "#F1F1F1"),   // 1枚表示の背景
        ("Float",     "#DB121212", "#EDFFFFFF"), // 写真の上に浮かべる操作部
        ("FloatLine", "#26FFFFFF", "#1F000000"),
        ("Hover",     "#18FFFFFF", "#0F000000"),
        ("Press",     "#2EFFFFFF", "#1E000000"),
        ("Fg",        "#F2F2F2",   "#1B1B1B"),
        ("Sub",       "#A0A0A0",   "#5F5F5F"),
        ("Accent",    "#6CB6FF",   "#0067C0"),
        ("OnAccent",  "#101010",   "#FFFFFF"),
        ("Edge",      "#8A8A8A",   "#767676"),
        ("Track",     "#424242",   "#CFCFCF"),
        ("Knob",      "#E6E6E6",   "#484848"),
        ("Grip",      "#6A6A6A",   "#ADADAD"),
        ("GripHot",   "#9A9A9A",   "#7D7D7D"),
        ("Lane",      "#10FFFFFF", "#0E000000"), // スクロールバーなどの通る道。タイルでは写真に重なるので、透かす
    ];

    public static bool IsLight { get; private set; }
    public static event Action? Changed;

    public static Brush Get(string key) => (Brush)Application.Current.Resources[key];

    public static void Apply(ThemeChoice c)
    {
        IsLight = c == ThemeChoice.Light || (c == ThemeChoice.Auto && WindowsIsLight());
        foreach (var (key, dark, light) in Palette)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(IsLight ? light : dark));
            b.Freeze();
            Application.Current.Resources[key] = b;
        }
        Changed?.Invoke();
    }

    static bool WindowsIsLight()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is not 0; }
        catch { return true; }
    }
}
