#nullable enable
// 归序 2.0 · 桌面入口主题画刷、强调色解析与对比度工具。
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Color = System.Windows.Media.Color;

namespace Orderly.Desktop;

sealed partial class Workbench
{
    // 主题：改写实例画刷（按钮、球体、图标即时生效），并按需重建托盘图标。
    void ApplyEntryTheme(bool refreshTrayIcon)
    {
        var a = entryAccent;
        var on = EntryContrast(a, Colors.White) >= EntryContrast(a, EntryDarkInkColor) ? Colors.White : EntryDarkInkColor;
        entryOnAccent = on;
        entryBrushAccent.Color = a;
        entryBrushAccentHover.Color = EntryMix(a, on, 0.10);
        entryBrushAccentPressed.Color = EntryMix(a, on, 0.20);
        entryBrushAccentDeep.Color = EntryMix(a, EntryDarkInkColor, 0.30);
        entryBrushOnAccent.Color = on;
        entryBrushAccentSoft.Color = EntryMix(EntrySurfaceColor, a, 0.12);
        entryBrushAccentSoftHover.Color = EntryMix(EntrySurfaceColor, a, 0.20);
        entryBrushBallOutline.Color = Color.FromArgb(64, on.R, on.G, on.B);
        entryBrushBallRim.Color = Color.FromArgb(76, on.R, on.G, on.B);
        if (entryBallGradient != null)
        {
            entryBallGradient.GradientStops[0].Color = EntryMix(a, Colors.White, 0.24);
            entryBallGradient.GradientStops[1].Color = a;
            entryBallGradient.GradientStops[2].Color = EntryMix(a, EntryDarkInkColor, 0.16);
        }
        if (entryReduce)
        {
            if (entryBallBody?.RenderTransform is ScaleTransform scale)
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                scale.ScaleX = scale.ScaleY = 1;
            }
            if (entryPanel != null)
            {
                entryPanel.BeginAnimation(Window.OpacityProperty, null);
                entryPanel.Opacity = 1;
            }
        }
        if (refreshTrayIcon && entryTray != null) EntryRefreshTray(regenerateIcon: true);
    }

    // ───────────── 颜色工具 ─────────────

    static Color EntryParseAccent(string? accent)
    {
        if (!string.IsNullOrWhiteSpace(accent))
        {
            var hex = accent.Trim();
            if (hex.StartsWith('#')) hex = hex.Substring(1);
            if (hex.Length == 3) hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
            if (hex.Length == 6 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
                return Color.FromRgb((byte)((value >> 16) & 0xFF), (byte)((value >> 8) & 0xFF), (byte)(value & 0xFF));
        }
        return EntryDefaultAccent;
    }

    static Color EntryMix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(255,
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    static double EntryChannel(byte v)
    {
        double s = v / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    static double EntryLuminance(Color c) => 0.2126 * EntryChannel(c.R) + 0.7152 * EntryChannel(c.G) + 0.0722 * EntryChannel(c.B);

    static double EntryContrast(Color a, Color b)
    {
        double la = EntryLuminance(a), lb = EntryLuminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }
}
