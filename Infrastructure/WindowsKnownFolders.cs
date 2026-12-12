using System.Runtime.InteropServices;

namespace IDM_UltraV3Pro.Infrastructure;

internal static class WindowsKnownFolders
{
    private static readonly Guid DownloadsFolderId = new("374DE290-123F-4565-9164-39C4925E467B");

    public static string GetDownloadsPath()
    {
        if (OperatingSystem.IsWindows())
        {
            IntPtr pathPointer = IntPtr.Zero;

            try
            {
                int result = SHGetKnownFolderPath(DownloadsFolderId, 0, IntPtr.Zero, out pathPointer);
                if (result == 0 && pathPointer != IntPtr.Zero)
                {
                    string? path = Marshal.PtrToStringUni(pathPointer);
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        return Path.GetFullPath(path);
                    }
                }
            }
            finally
            {
                if (pathPointer != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(pathPointer);
                }
            }
        }

        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(profile, "Downloads");
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(
        [MarshalAs(UnmanagedType.LPStruct)] Guid knownFolderId,
        uint flags,
        IntPtr token,
        out IntPtr path);
}
