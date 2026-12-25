using System.IO;
using System.IO.Enumeration;

namespace FiveMServerLauncher.Service;

/// <summary>File and folder steps that never follow a link or junction out of a tree.</summary>
internal static class FileTree
{
    public static bool Exists(string path) => Directory.Exists(path) || File.Exists(path);

    public static bool IsLink(string path) => IsLink(File.GetAttributes(path));

    /// <summary>True when the path is a link or has one anywhere inside.</summary>
    public static bool IsOrHoldsLink(string path) =>
        IsLink(path) || (Directory.Exists(path) && new FileSystemEnumerable<bool>(
            path,
            (ref FileSystemEntry entry) => IsLink(entry.Attributes),
            new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
        {
            ShouldRecursePredicate = (ref FileSystemEntry entry) => !IsLink(entry.Attributes)
        }.Any(isLink => isLink));

    /// <summary>
    /// The files of a folder, or the file itself. <paramref name="strict"/> throws on a folder
    /// that cannot be read instead of leaving it out.
    /// </summary>
    public static IEnumerable<FileInfo> FilesOf(string path, bool strict = false) =>
        File.Exists(path)
            ? [new FileInfo(path)]
            : new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = !strict,
                // Also keeps the recursion from following links.
                AttributesToSkip = FileAttributes.ReparsePoint
            });

    public static long SizeOf(string path)
    {
        try
        {
            return Exists(path) && !IsLink(path) ? FilesOf(path).Sum(file => file.Length) : 0;
        }
        catch (Exception exception) when (IsFault(exception))
        {
            return 0;
        }
    }

    public static void Move(string from, string to)
    {
        if (Directory.Exists(from))
        {
            Directory.Move(from, to);
        }
        else
        {
            File.Move(from, to);
        }
    }

    /// <summary>True when nothing is left. A file that cannot go does not stop the others.</summary>
    public static bool TryDelete(string path, Action<long>? freed = null)
    {
        if (!Exists(path))
        {
            return true;
        }

        try
        {
            if (IsLink(path))
            {
                return false;
            }

            foreach (var file in FilesOf(path))
            {
                TryDeleteFile(file, freed);
            }

            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }

            return !Exists(path);
        }
        catch (Exception exception) when (IsFault(exception))
        {
            return false;
        }
    }

    public static bool IsFault(Exception exception) => exception is IOException or UnauthorizedAccessException;

    private static void TryDeleteFile(FileInfo file, Action<long>? freed)
    {
        try
        {
            var bytes = file.Length;

            if (file.IsReadOnly)
            {
                file.IsReadOnly = false;
            }

            file.Delete();
            freed?.Invoke(bytes);
        }
        catch (Exception exception) when (IsFault(exception))
        {
            // Left behind: the caller sees that the path still exists.
        }
    }

    private static bool IsLink(FileAttributes attributes) => attributes.HasFlag(FileAttributes.ReparsePoint);
}
