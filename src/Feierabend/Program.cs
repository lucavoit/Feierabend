using System.Diagnostics;
using System.IO.Pipes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Feierabend;

internal static class Program
{
    /// <summary>Started with Windows: only the tray icon, no window.</summary>
    public const string TrayOnly = "--tray";
    /// <summary>What the installer starts. The first time it opens the window, after an update only the tray icon.</summary>
    private const string Installed = "--installed", Uninstall = "--uninstall";
    private const string PipeName = "Feierabend.Show";

    /// <summary>FEIERABEND_DATA points the app at another folder, for trying things out.</summary>
    public static string DataFolder { get; } = Environment.GetEnvironmentVariable("FEIERABEND_DATA") is { Length: > 0 } folder
        ? folder : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Feierabend");

    /// <summary>FEIERABEND_NOW lets the app start at another time, for tests and screenshots.</summary>
    public static TimeProvider Clock { get; } = DateTime.TryParse(Environment.GetEnvironmentVariable("FEIERABEND_NOW"), System.Globalization.CultureInfo.InvariantCulture, out var start)
        ? new ShiftedClock(start - DateTime.Now) : TimeProvider.System;

    private sealed class ShiftedClock(TimeSpan by) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + by;
    }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains(Uninstall))
        {
            Autostart.On = false;
            return 0;
        }
        if (args.Contains(Installed))
        {
            // Started with Windows from another place before, such as a test build: from now on this one.
            if (Autostart.On)
                Autostart.On = true;
            // On its own, because the installer waits for this process to end.
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, Directory.Exists(DataFolder) ? TrayOnly : "") { UseShellExecute = true });
            return 0;
        }
        using var single = new Mutex(true, @"Local\Feierabend", out var first);
        if (!first)
        {
            ShowRunningApp();
            return 0;
        }
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject);
#pragma warning disable AVALONIA_X11_CSD // The title bar needs it on Linux. Without it the window has the normal one of the desktop.
        return AppBuilder.Configure<App>().UsePlatformDetect().With(new X11PlatformOptions { EnableDrawnDecorations = true }).StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
#pragma warning restore AVALONIA_X11_CSD
    }

    private static void Log(object error)
    {
        Directory.CreateDirectory(DataFolder);
        File.AppendAllText(Path.Combine(DataFolder, "error.log"), $"{DateTime.Now:s} {error}\n");
    }

    /// <summary>The app runs once per user. Starting it again opens the window of the one that runs.</summary>
    private static void ShowRunningApp()
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(2000);
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            Log(e);
        }
    }

    public static async Task ListenForSecondStart(Action show)
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                Dispatcher.UIThread.Post(show);
            }
            catch (IOException e)
            {
                Log(e);
                await Task.Delay(5000).ConfigureAwait(false);
            }
        }
    }
}
