using Parallax.App;

namespace Parallax.Adapters;

public static class BoundedFiles
{
    public const int ManifestLimit = 64 * 1024;
    public const int DataLimit = 4 * 1024 * 1024;
    public const int PackLimit = 32 * 1024 * 1024;
    public const int CollectionLimit = 128 * 1024 * 1024;
    public const int MaxPacks = 64;
    public const int MaxEntries = 128;

    public static void NoLinks(string path)
    {
        for (string? cursor = Path.GetFullPath(path); cursor != null; cursor = Path.GetDirectoryName(cursor))
        {
            if ((File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                throw new ValidationError("PATH", "Links and reparse points are not permitted.");
        }
    }

    public static string Inside(string root, string relative)
    {
        if (relative.Contains('\\') || relative.Contains(':') || Path.IsPathRooted(relative) ||
            relative.Split('/').Any(x => x is "" or "." or ".." || Reserved(x)))
            throw new ValidationError("PATH", "Expected a portable relative path.");
        string full = Path.GetFullPath(relative, Path.GetFullPath(root));
        if (Path.GetRelativePath(root, full).Replace('\\', '/') != relative)
            throw new ValidationError("PATH", "Invalid relative path.");
        return full;
    }

    private static bool Reserved(string component)
    {
        string stem = component.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" ||
            (stem.Length == 4 && stem[3] is >= '1' and <= '9' && stem[..3] is "COM" or "LPT");
    }

    public static byte[] Read(string path, int maxLength)
    {
        NoLinks(path);
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length > maxLength) throw new ValidationError("SIZE", "File exceeds the permitted size.");
        byte[] bytes = new byte[checked((int)input.Length)];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new ValidationError("SIZE", "File changed while reading.");
        return bytes;
    }

    public static byte[] ReadInside(string root, string file, int maxLength) => Read(Inside(root, file), maxLength);
}
