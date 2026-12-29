using Microsoft.Win32;

namespace Feierabend;

/// <summary>Starts the tray icon when you sign in, for the current user only: the Run key on Windows, an autostart entry on Linux.</summary>
internal static class Autostart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    internal static LinuxAutostart Linux { get; } = new("feierabend", "Feierabend", "io.github.madebyotters.Feierabend", Launch.TrayCommand);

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
            return OperatingSystem.IsLinux() && Linux.IsOn;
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
                    Linux.Enable();
                else
                    Linux.Disable();
            }
        }
    }
}
