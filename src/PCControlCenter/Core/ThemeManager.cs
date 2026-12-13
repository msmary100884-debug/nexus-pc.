using System;
using System.Windows;
using System.Windows.Media;

namespace PCControlCenter.Core
{
    public static class ThemeManager
    {
        public static bool MicaSupported => Environment.OSVersion.Version.Build >= 22621;
        public static Color Parse(string hex, Color fallback) { try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return fallback; } }

        public static void Apply(string theme, string accentHex)
        {
            bool dark = !string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase);
            var accent = Parse(accentHex, Color.FromRgb(0, 200, 255));
            var r = Application.Current.Resources;
            Brush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
            r["AccentBrush"] = B(accent);
            r["AccentSoftBrush"] = B(Color.FromArgb(60, accent.R, accent.G, accent.B));
            r["AccentColor"] = accent;
            var hi = Color.FromRgb((byte)Math.Min(255, accent.R + 70), (byte)Math.Min(255, accent.G + 70), (byte)Math.Min(255, accent.B + 70));
            r["AccentGlossBrush"] = new LinearGradientBrush(hi, accent, 90);
            if (dark)
            {
                r["BgSolidBrush"] = B(Color.FromRgb(8, 40, 72));
                r["BgBrush"] = MicaSupported
                    ? (Brush)new LinearGradientBrush(Color.FromArgb(185, 6, 28, 58), Color.FromArgb(225, 10, 70, 96), 60)
                    : new LinearGradientBrush(Color.FromRgb(6, 28, 58), Color.FromRgb(10, 70, 96), 60);
                r["PanelBrush"] = new LinearGradientBrush(Color.FromArgb(58, 255, 255, 255), Color.FromArgb(20, 160, 230, 255), 90);
                r["PanelBorderBrush"] = new LinearGradientBrush(Color.FromArgb(120, 255, 255, 255), Color.FromArgb(30, 255, 255, 255), 90); r["GlossRimBrush"] = new LinearGradientBrush(Color.FromArgb(160, 255, 255, 255), Color.FromArgb(20, 255, 255, 255), 90);
                r["PanelHoverBrush"] = B(Color.FromArgb(50, 255, 255, 255));
                r["TextBrush"] = B(Color.FromRgb(238, 250, 255));
                r["SubTextBrush"] = B(Color.FromRgb(160, 200, 222));
                r["InputBrush"] = B(Color.FromArgb(40, 255, 255, 255));
                r["PopupBrush"] = B(Color.FromRgb(12, 52, 84));
                r["GridLineBrush"] = B(Color.FromArgb(26, 255, 255, 255));
            }
            else
            {
                r["BgSolidBrush"] = B(Color.FromRgb(214, 240, 252));
                r["BgBrush"] = MicaSupported
                    ? (Brush)new LinearGradientBrush(Color.FromArgb(190, 226, 248, 255), Color.FromArgb(225, 200, 232, 250), 60)
                    : new LinearGradientBrush(Color.FromRgb(226, 248, 255), Color.FromRgb(200, 232, 250), 60);
                r["PanelBrush"] = new LinearGradientBrush(Color.FromArgb(200, 255, 255, 255), Color.FromArgb(140, 255, 255, 255), 90);
                r["PanelBorderBrush"] = new LinearGradientBrush(Color.FromArgb(200, 255, 255, 255), Color.FromArgb(70, 120, 180, 210), 90); r["GlossRimBrush"] = new LinearGradientBrush(Color.FromArgb(220, 255, 255, 255), Color.FromArgb(60, 255, 255, 255), 90);
                r["PanelHoverBrush"] = B(Color.FromArgb(230, 255, 255, 255));
                r["TextBrush"] = B(Color.FromRgb(24, 28, 40));
                r["SubTextBrush"] = B(Color.FromRgb(96, 104, 124));
                r["InputBrush"] = B(Color.FromArgb(200, 255, 255, 255));
                r["PopupBrush"] = B(Color.FromRgb(250, 251, 254));
                r["GridLineBrush"] = B(Color.FromArgb(30, 0, 0, 0));
            }
        }
    }
}
