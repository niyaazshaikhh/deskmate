namespace DeskMate.Application.Storage;

public static class LocalStoragePaths
{
    public static void EnsureRegularFileIfPresent(string path)
    {
        if (ReadAttributes(path) is { } attributes &&
            (attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
        {
            throw new IOException("The storage path must refer to a regular file.");
        }
    }

    public static void EnsureRegularDirectories(string path)
    {
        for (var directory = new DirectoryInfo(path); directory is not null; directory = directory.Parent)
        {
            if (ReadAttributes(directory.FullName) is { } attributes &&
                ((attributes & FileAttributes.ReparsePoint) != 0 || (attributes & FileAttributes.Directory) == 0))
            {
                throw new IOException("The storage directory must be a regular directory.");
            }
        }
    }

    private static FileAttributes? ReadAttributes(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
