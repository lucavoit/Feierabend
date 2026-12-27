using Microsoft.Win32;

namespace Feierabend;

/// <summary>Starts the tray icon with Windows, for the current user only.</summary>
internal static class Autostart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool Available => OperatingSystem.IsWindows();

    public static bool On
    {
        get
        {
            if (!OperatingSystem.IsWindows())
                return false;
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue("Feierabend") is not null;
        }
        set
        {
            if (!OperatingSystem.IsWindows())
                return;
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            if (value)
                key.SetValue("Feierabend", $"\"{Environment.ProcessPath}\" {Program.TrayOnly}");
            else
                key.DeleteValue("Feierabend", false);
        }
    }
}
