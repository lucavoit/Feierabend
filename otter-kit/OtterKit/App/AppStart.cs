namespace OtterKit;

/// <summary>How this copy of the app is started from outside: at sign-in, by another app or in a terminal.</summary>
public static class AppStart
{
    /// <summary>
    /// The command line. A Flatpak is started through flatpak, an AppImage through its own file: the process path of
    /// either points into a place that is gone after the app ends.
    /// </summary>
    public static string Command(string arguments = "", Func<string, string?>? environment = null, string? processPath = null, string otherwise = "")
    {
        environment ??= Environment.GetEnvironmentVariable;
        if (environment("FLATPAK_ID") is { Length: > 0 } flatpak)
            return $"flatpak run {flatpak} {arguments}".TrimEnd();
        var exe = environment("APPIMAGE") is { Length: > 0 } image ? image : processPath ?? Environment.ProcessPath ?? otherwise;
        return $"{(exe.Contains(' ') ? $"\"{exe}\"" : exe)} {arguments}".TrimEnd();
    }
}
