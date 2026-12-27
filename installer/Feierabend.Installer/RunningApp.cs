using System;
using System.ComponentModel;
using System.Diagnostics;
using InstallKit;

/// <summary>Runs on the user's computer as part of the installer.</summary>
public static class RunningApp
{
    /// <summary>
    /// Closes Feierabend and waits until it is gone, before Windows looks at any file. CloseApplication alone only
    /// asks it to close: when it was still running a moment later, removing its exe needed a restart.
    /// </summary>
    public static void Close(InstallEvent install)
    {
        foreach (var app in Process.GetProcessesByName("Feierabend"))
        {
            try
            {
                // Without /F this asks the app to quit, so that it also removes its tray icon.
                using (var ask = Process.Start(new ProcessStartInfo("taskkill.exe", "/PID " + app.Id) { UseShellExecute = false, CreateNoWindow = true }))
                    ask?.WaitForExit(3000);
                if (!app.WaitForExit(3000))
                {
                    install.Log("Feierabend did not close by itself and is ended.");
                    app.Kill();
                    app.WaitForExit(5000);
                }
                install.Log("Feierabend did stop: " + app.HasExited);
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException)
            {
                // Already gone, or it runs for another user. CloseApplication tries that one as administrator.
                install.Log("Feierabend was not closed: " + e.Message);
            }
        }
    }
}
