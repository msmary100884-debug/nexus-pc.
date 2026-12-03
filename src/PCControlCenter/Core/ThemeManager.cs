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
            if (dark)
            {
                r["BgSolidBrush"] = B(Color.FromRgb(14, 16, 26));
                r["BgBrush"] = MicaSupported
                    ? (Brush)new LinearGradientBrush(Color.FromArgb(170, 12, 14, 28), Color.FromArgb(215, 20, 12, 38), 60)
                    : new LinearGradientBrush(Color.FromRgb(12, 14, 26), Color.FromRgb(22, 14, 40), 60);
                r["PanelBrush"] = new LinearGradientBrush(Color.FromArgb(34, 255, 255, 255), Color.FromArgb(14, 255, 255, 255), 90);
                r["PanelBorderBrush"] = new LinearGradientBrush(Color.FromArgb(70, 255, 255, 255), Color.FromArgb(14, 255, 255, 255), 90);
                r["PanelHoverBrush"] = B(Color.FromArgb(50, 255, 255, 255));
                r["TextBrush"] = B(Color.FromRgb(240, 243, 250));
                r["SubTextBrush"] = B(Color.FromRgb(158, 166, 186));
                r["InputBrush"] = B(Color.FromArgb(40, 255, 255, 255));
                r["PopupBrush"] = B(Color.FromRgb(28, 31, 46));
                r["GridLineBrush"] = B(Color.FromArgb(26, 255, 255, 255));
            }
            else
            {
                r["BgSolidBrush"] = B(Color.FromRgb(238, 241, 248));
                r["BgBrush"] = MicaSupported
                    ? (Brush)new LinearGradientBrush(Color.FromArgb(185, 240, 243, 250), Color.FromArgb(225, 226, 232, 246), 60)
                    : new LinearGradientBrush(Color.FromRgb(240, 243, 250), Color.FromRgb(226, 232, 246), 60);
                r["PanelBrush"] = new LinearGradientBrush(Color.FromArgb(200, 255, 255, 255), Color.FromArgb(140, 255, 255, 255), 90);
                r["PanelBorderBrush"] = new LinearGradientBrush(Color.FromArgb(120, 255, 255, 255), Color.FromArgb(50, 120, 130, 160), 90);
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
