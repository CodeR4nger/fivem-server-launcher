using System.Globalization;

namespace FiveMServerLauncher.Core;

public static class ByteSize
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    /// <summary>
    /// A size as Windows writes it (1 KB = 1024 B): one decimal from GB up, whole numbers below.
    /// </summary>
    public static string Format(long bytes, CultureInfo culture)
    {
        double value = bytes;
        var unit = 0;

        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value.ToString(unit >= 3 ? "0.0" : "0", culture)} {Units[unit]}";
    }
}
