using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace IDM_UltraV3Pro.Infrastructure;

internal static class OutputLauncher
{
    internal static void Open(string? path, bool folder)
    {
        string? error = TryOpen(path, folder, HasMediaHandler, Start);
        if (error != null)
        {
            MessageBox.Show(UiText.Get(error), UiText.Get(folder ? "OpenFolder" : "OpenFile"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    internal static string? TryOpen(string? path, bool folder, Func<string, bool> hasHandler, Action<string> launch)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)
            || !(folder ? Directory.Exists(path) : File.Exists(path)))
        {
            return folder ? "MissingFolder" : "MissingFile";
        }

        try
        {
            if (!folder && !hasHandler(Path.GetExtension(path)))
            {
                return "NoDefaultApp";
            }

            launch(path);
            return null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return null; // The user dismissed the system picker.
        }
        catch (Win32Exception ex) when (!folder && ex.NativeErrorCode is 1155 or 31)
        {
            return "NoDefaultApp";
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException
            or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return "OpenFailed";
        }
    }

    private static void Start(string path)
    {
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private static bool HasMediaHandler(string extension)
    {
        if (extension.ToLowerInvariant() is not (".mp4" or ".webm" or ".mkv" or ".mov" or ".m4v" or ".mp3"
            or ".m4a" or ".ogg" or ".wav" or ".flac" or ".opus" or ".aac"))
        {
            return true; // Preserve shell handling for direct downloads and other file types.
        }

        uint length = 0;
        // Query the friendly app name without launching it. Leave ambiguous results to the shell.
        int result = AssocQueryStringW(0, 4, extension, null, 0, ref length);
        return result is not (unchecked((int)0x80070483) or unchecked((int)0x80070002));
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int AssocQueryStringW(uint flags, uint kind, string association, string? extra,
        nint buffer, ref uint length);
}
