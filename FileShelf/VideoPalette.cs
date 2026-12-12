using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FileShelf;

// Keep one pair of brand colors. The video surface and control states are derived from it.
internal static class VideoPalette
{
    private static readonly Color Gold = Color.FromArgb(255, 196, 165, 120);
    private static readonly Color Plum = Color.FromArgb(255, 68, 45, 73);

    private static Color Blend(Color from, Color to, double amount)
    {
        byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return Color.FromArgb(255, Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
    }

    private static Color Shade(Color color, double amount) => Blend(color, Microsoft.UI.Colors.Black, amount);
    private static Color Mute(Color color, double amount)
    {
        byte gray = (byte)Math.Round(0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B);
        return Blend(color, Color.FromArgb(255, gray, gray, gray), amount);
    }

    private static readonly Color CardGold = Shade(Mute(Gold, .24), .075);
    private static readonly Color BrightGold = Blend(Gold, Microsoft.UI.Colors.White, .50);
    private static readonly Color InkPlum = Shade(Plum, .22);
    private static SolidColorBrush Brush(Color color) => new(color);
    internal static Brush Card() => Brush(CardGold);
    internal static Brush Ink() => Brush(InkPlum);

    internal static void StyleSlider(Slider slider)
    {
        if (new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast) return;
        var idleTrack = Blend(Plum, CardGold, .28);
        var disabledTrack = Blend(Plum, CardGold, .34);
        slider.CornerRadius = new CornerRadius(3);
        slider.Resources["SliderTrackThemeHeight"] = 5d;
        slider.Resources["SliderThumbBorderBrush"] = Brush(InkPlum);
        slider.Resources["SliderOuterThumbBackground"] = Brush(Plum);
        foreach (var (suffix, track, fill, thumb) in new[]
        {
            ("", idleTrack, InkPlum, BrightGold),
            ("PointerOver", Blend(Plum, CardGold, .20), Shade(Plum, .32), BrightGold),
            ("Pressed", Blend(Plum, CardGold, .17), Shade(Plum, .43), Blend(Gold, Microsoft.UI.Colors.White, .65)),
            ("Disabled", disabledTrack, disabledTrack, Blend(Plum, Gold, .57))
        })
        {
            slider.Resources["SliderTrackFill" + suffix] = Brush(track);
            slider.Resources["SliderTrackValueFill" + suffix] = Brush(fill);
            slider.Resources["SliderThumbBackground" + suffix] = Brush(thumb);
        }
    }

    internal static void StyleButton(Button button)
    {
        if (new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast) return;
        AcrylicBrush Acrylic(Color tint) => new()
        {
            TintColor = tint,
            TintOpacity = .86,
            TintLuminosityOpacity = .80,
            FallbackColor = tint
        };
        button.RequestedTheme = ElementTheme.Dark;
        button.CornerRadius = new CornerRadius(8);
        button.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        foreach (var (suffix, tint, border) in new[]
        {
            ("", InkPlum, Blend(Plum, Gold, .42)),
            ("PointerOver", Plum, Blend(Plum, Gold, .61)),
            ("Pressed", Shade(Plum, .35), Blend(Plum, Gold, .47)),
            ("Disabled", Mute(Plum, .27), Blend(Plum, Gold, .29))
        })
        {
            button.Resources["ButtonBackground" + suffix] = Acrylic(tint);
            button.Resources["ButtonForeground" + suffix] = Brush(BrightGold);
            button.Resources["ButtonBorderBrush" + suffix] = Brush(border);
        }
        button.Background = (Brush)button.Resources["ButtonBackground"];
        button.Foreground = (Brush)button.Resources["ButtonForeground"];
        button.BorderBrush = (Brush)button.Resources["ButtonBorderBrush"];
        button.BorderThickness = new Thickness(1);
    }
}
