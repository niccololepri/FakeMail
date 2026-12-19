namespace FakeMail;

internal static class FolderCopy
{
    /// <summary>Copies a folder with everything in it, byte for byte.</summary>
    public static void Copy(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        foreach (string folder in Directory.GetDirectories(source))
            Copy(folder, Path.Combine(target, Path.GetFileName(folder)));
    }

    /// <summary><paramref name="name"/> if it is free in <paramref name="folder"/>, else <c>name-2</c>, <c>name-3</c>…</summary>
    public static string FreePath(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        for (int n = 2; Directory.Exists(path); n++)
            path = Path.Combine(folder, $"{name}-{n}");
        return path;
    }
}
