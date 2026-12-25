using System.Text;

namespace FiveMServerLauncher.Service;

/// <summary>A kind of line in <c>fivem.cfg</c> that can be reset on its own.</summary>
public enum FiveMConfigLines
{
    /// <summary>
    /// Keys the user bound to server commands. Without its line a command gets the server's
    /// default key again as soon as the server registers it.
    /// </summary>
    Keybinds,

    /// <summary>FiveM's own saved options.</summary>
    Settings
}

/// <summary>
/// The line rules of <c>fivem.cfg</c>, a list of console commands FiveM runs at start. Every
/// line of another kind keeps its exact bytes and order.
/// </summary>
public static class FiveMConfigFile
{
    public static long SizeOf(byte[] config, FiveMConfigLines kind) =>
        Lines(config).Where(line => IsKind(line, kind)).Sum(line => (long)line.Length);

    public static byte[] Remove(byte[] config, FiveMConfigLines kind) =>
        Join(Lines(config).Where(line => !IsKind(line, kind)));

    /// <summary>The current file with one kind of line taken from <paramref name="saved"/>.</summary>
    public static byte[] Replace(byte[] current, byte[] saved, FiveMConfigLines kind)
    {
        var lines = Lines(current).Where(line => !IsKind(line, kind)).ToList();
        var restored = Lines(saved).Where(line => IsKind(line, kind)).Select(Terminated).ToList();

        // FiveM writes keys right after unbindall, which would clear any key before it, and
        // settings last.
        var position = kind == FiveMConfigLines.Keybinds
            ? lines.FindLastIndex(line => CommandOf(line) == "unbindall") + 1
            : lines.Count;

        if (position > 0 && restored.Count > 0)
        {
            lines[position - 1] = Terminated(lines[position - 1]);
        }

        lines.InsertRange(position, restored);
        return Join(lines);
    }

    private static bool IsKind(string line, FiveMConfigLines kind) => kind switch
    {
        FiveMConfigLines.Keybinds => CommandOf(line) is "bind" or "rbind",
        FiveMConfigLines.Settings => CommandOf(line) is "seta",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    private static string CommandOf(string line) =>
        line.Split([' ', '\t', '\r', '\n'], 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(string.Empty)
            .ToLowerInvariant();

    private static string Terminated(string line) => line.EndsWith('\n') ? line : line + "\r\n";

    // Latin-1 maps every byte to one character and back, so nothing is lost whatever the
    // file's encoding. Each line keeps its own ending.
    private static List<string> Lines(byte[] config)
    {
        var text = Encoding.Latin1.GetString(config);
        var lines = new List<string>();

        for (int start = 0, end; start < text.Length; start = end)
        {
            end = text.IndexOf('\n', start) + 1;
            end = end == 0 ? text.Length : end;
            lines.Add(text[start..end]);
        }

        return lines;
    }

    private static byte[] Join(IEnumerable<string> lines) => Encoding.Latin1.GetBytes(string.Concat(lines));
}
