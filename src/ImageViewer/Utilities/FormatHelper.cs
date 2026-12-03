using System;
using System.Globalization;

namespace ImageViewer.Utilities
{
    /// <summary>界面上使用的文本格式化。</summary>
    public static class FormatHelper
    {
        private static readonly string[] SizeUnits = { "B", "KB", "MB", "GB", "TB" };

        public static string FormatBytes(long bytes)
        {
            if (bytes <= 0)
            {
                return "0 B";
            }

            double value = bytes;
            int unit = 0;
            while (value >= 1024d && unit < SizeUnits.Length - 1)
            {
                value /= 1024d;
                unit++;
            }

            string pattern = value < 10 && unit > 0 ? "0.##" : "0.#";
            return value.ToString(pattern, CultureInfo.InvariantCulture) + " " + SizeUnits[unit];
        }

        public static string FormatDateTime(DateTime value)
        {
            if (value.Year < 1900)
            {
                return "—";
            }

            return value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        public static string FormatPercent(double scale)
        {
            return Math.Round(scale * 100d).ToString("0", CultureInfo.InvariantCulture) + "%";
        }
    }
}
