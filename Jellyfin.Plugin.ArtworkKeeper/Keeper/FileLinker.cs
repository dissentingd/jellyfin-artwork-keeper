using System.Runtime.InteropServices;

namespace Jellyfin.Plugin.ArtworkKeeper.Keeper;

/// <summary>How a stored file was made.</summary>
public enum StoreMode
{
    /// <summary>Not stored.</summary>
    None,

    /// <summary>A hard link: shares the original's disk space, survives its deletion.</summary>
    Linked,

    /// <summary>A full copy.</summary>
    Copied,
}

/// <summary>Hard-links files, falling back to copying.</summary>
internal static partial class FileLinker
{
    /// <summary>Stores <paramref name="source"/> at <paramref name="destination"/>, replacing anything there.</summary>
    /// <param name="source">Existing file.</param>
    /// <param name="destination">Where to put the link or copy.</param>
    /// <param name="allowCopy">Whether to copy when a hard link isn't possible.</param>
    /// <returns>How it was stored.</returns>
    public static StoreMode Store(string source, string destination, bool allowCopy)
    {
        if (!File.Exists(source))
        {
            return StoreMode.None;
        }

        File.Delete(destination);
        if (TryHardLink(source, destination))
        {
            return StoreMode.Linked;
        }

        if (!allowCopy)
        {
            return StoreMode.None;
        }

        File.Copy(source, destination, overwrite: true);
        return StoreMode.Copied;
    }

    private static bool TryHardLink(string source, string destination)
    {
        try
        {
            return OperatingSystem.IsWindows()
                ? CreateHardLinkW(destination, source, IntPtr.Zero)
                : Link(source, destination) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLinkW(string newFileName, string existingFileName, IntPtr securityAttributes);

    [LibraryImport("libc", EntryPoint = "link", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int Link(string oldPath, string newPath);
}
