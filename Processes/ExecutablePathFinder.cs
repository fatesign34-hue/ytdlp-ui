namespace IDM_UltraV3Pro.Processes;

public static class ExecutablePathFinder
{
    public static string? Find(string executable)
    {
        if (string.IsNullOrWhiteSpace(executable))
        {
            return null;
        }

        if (File.Exists(executable))
        {
            return Path.GetFullPath(executable);
        }

        string? environmentPath = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(environmentPath))
        {
            return null;
        }

        IEnumerable<string> names = Path.HasExtension(executable)
            ? new[] { executable }
            : new[] { executable, executable + ".exe", executable + ".cmd", executable + ".bat" };

        foreach (string directory in environmentPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string name in names)
            {
                try
                {
                    string candidate = Path.Combine(directory.Trim(), name);
                    if (File.Exists(candidate))
                    {
                        return Path.GetFullPath(candidate);
                    }
                }
                catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
                {
                }
            }
        }

        return null;
    }
}
