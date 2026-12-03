using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace PCControlCenter.Core
{
    public static class Fmt
    {
        public static string Bytes(double b)
        {
            string[] u = { "B", "KB", "MB", "GB", "TB" }; int i = 0;
            while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
            return (i == 0 ? b.ToString("0") : b.ToString("0.#")) + " " + u[i];
        }
        public static string Rate(double bytesPerSec) => Bytes(bytesPerSec) + "/s";
        public static string Mbps(double bytesPerSec) => (bytesPerSec * 8 / 1_000_000).ToString("0.0") + " Mbps";
    }

    public class BytesConverter : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) => v == null ? "" : Fmt.Bytes(System.Convert.ToDouble(v));
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }
    public class BoolToVis : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) { bool b = v is bool x && x; if (p as string == "!") b = !b; return b ? Visibility.Visible : Visibility.Collapsed; }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }
    public class NullToVis : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) => (v == null || (v is string s && s.Length == 0)) ? Visibility.Collapsed : Visibility.Visible;
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }
    /// <summary>Maps severity text (Good/Info/Warning/Critical) to a colour brush.</summary>
    public class SeverityBrush : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c)
        {
            switch ((v ?? "").ToString())
            {
                case "Good": case "OK": case "Safe": return Brushes.LimeGreen;
                case "Warning": case "Medium": return Brushes.Orange;
                case "Critical": case "High": case "Suspicious": return Brushes.OrangeRed;
                default: return Brushes.DeepSkyBlue;
            }
        }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }
}
