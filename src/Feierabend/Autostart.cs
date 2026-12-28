using Microsoft.Win32;

namespace Feierabend;

/// <summary>Starts the tray icon when you sign in, for the current user only: the Run key on Windows, an autostart entry on Linux.</summary>
internal static class Autostart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool Available => OperatingSystem.IsWindows() || OperatingSystem.IsLinux();

    public static bool On
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Registry.CurrentUser.OpenSubKey(Key);
                return key?.GetValue("Feierabend") is not null;
            }
            return OperatingSystem.IsLinux() && File.Exists(EntryPath());
        }
        set
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Registry.CurrentUser.CreateSubKey(Key);
                if (value)
                    key.SetValue("Feierabend", Launch.TrayCommand());
                else
                    key.DeleteValue("Feierabend", false);
            }
            else if (OperatingSystem.IsLinux())
            {
                if (value)
                    Write(EntryPath());
                else if (File.Exists(EntryPath())) // File.Delete throws when even the folder is missing
                    File.Delete(EntryPath());
            }
        }
    }

    /// <summary>The XDG autostart entry, which KDE, GNOME and others read at sign-in.</summary>
    internal static string Entry(string command) => $"""
        [Desktop Entry]
        Type=Application
        Name=Feierabend
        Exec={command}
        Icon=io.github.lucavoit.Feierabend
        Terminal=false
        X-GNOME-Autostart-enabled=true

        """;

    private static void Write(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, Entry(Launch.TrayCommand()));
    }

    // HOME, not XDG_CONFIG_HOME: a Flatpak points that one into its own folder, where the desktop does not look.
    internal static string EntryPath(string? home = null) =>
        Path.Combine(home ?? Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "autostart", "feierabend.desktop");
}
