using System.Globalization;

namespace ExplorerUtils;

internal static class FileSize {

    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB", "EB"];

    public static string Format(long bytes) {

        if (bytes < 1024) {
            return bytes == 1 ? "1 byte" : $"{bytes:N0} bytes";
        }

        var size = bytes / 1024d;
        var unit = 1;

        while (size >= 1024 && unit < Units.Length - 1) {
            size /= 1024;
            unit++;
        }

        return $"{size:N1} {Units[unit]}";
    }

    public static bool TryBound(string text, bool minimum, out long? bytes) {

        bytes = null;
        text = text.Trim();

        if (text.Length == 0) {
            return true;
        }

        var end = text.Length;

        while (end > 0 && char.IsAsciiLetter(text[end - 1])) {
            end--;
        }

        var suffix = text[end..].ToUpperInvariant();
        var unit = suffix is "" or "BYTE" or "BYTES" ? 0 : Array.IndexOf(Units, suffix);
        const NumberStyles style = NumberStyles.AllowDecimalPoint;
        var number = text.AsSpan(0, end).TrimEnd();

        if (unit < 0 || !decimal.TryParse(number, style, CultureInfo.CurrentCulture, out var value) &&
            !decimal.TryParse(number, style, CultureInfo.InvariantCulture, out value)) {
            return false;
        }

        var factor = 1L << (unit * 10);

        if (value > long.MaxValue / (decimal)factor) {
            return false;
        }

        bytes = (long)(minimum ? decimal.Ceiling(value * factor) : decimal.Floor(value * factor));

        return true;
    }
}
