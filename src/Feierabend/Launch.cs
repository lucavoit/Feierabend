namespace Feierabend;

/// <summary>How this copy is started from outside, by Windows at sign-in or by a deck key.</summary>
internal static class Launch
{
    /// <summary>In there, programs of the user can't be started.</summary>
    public static bool InFlatpak { get; } = Environment.GetEnvironmentVariable("FLATPAK_ID") is { Length: > 0 };

    /// <summary>
    /// The command line that starts the tray icon. A Flatpak is started through flatpak, an AppImage through its own file:
    /// the process path of either points into a place that is gone after the app ends.
    /// </summary>
    public static string TrayCommand() => Command($"{Program.TrayOnly}");

    internal static string Command(string arguments, Func<string, string?>? environment = null, string? processPath = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        if (environment("FLATPAK_ID") is { Length: > 0 } flatpak)
            return $"flatpak run {flatpak} {arguments}";
        var exe = environment("APPIMAGE") is { Length: > 0 } image ? image : processPath ?? Environment.ProcessPath ?? "feierabend";
        return $"\"{exe}\" {arguments}";
    }
}
