using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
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
    private const string PipeName = "Feierabend.Show", Leaving = "leaving";

    /// <summary>The version typed into the Release workflow, which hands it to the build.</summary>
    public static Version Version { get; } = typeof(Program).Assembly.GetName().Version ?? new();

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
        using var file = OnlyOne(single, first);
        if (file is null)
            return 0;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject);
#pragma warning disable AVALONIA_X11_CSD // The title bar needs it on Linux. Without it the window has the normal one of the desktop.
        return AppBuilder.Configure<App>().UsePlatformDetect().With(new X11PlatformOptions { EnableDrawnDecorations = true }).StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
#pragma warning restore AVALONIA_X11_CSD
    }

    internal static void Log(object error)
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.AppendAllText(Path.Combine(DataFolder, "error.log"), $"{DateTime.Now:s} {error}\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // What can't be written down, say on a full disk, must not end the app.
        }
    }

    /// <summary>What this process holds while it is the only one, or null if another one runs and stays.</summary>
    private static IDisposable? OnlyOne(Mutex single, bool first)
    {
        if (first && Lock(DataFolder) is { } free)
            return free;
        if (!RunningAppLeaves() || !(first || TakeOver(single)))
            return null;
        for (var i = 0; i < 100; i++)
        {
            if (Lock(DataFolder) is { } mine)
                return mine;
            Thread.Sleep(100);
        }
        return null;
    }

    /// <summary>
    /// On Linux .NET's mutex only counts within one session, and an app that starts at sign-in is in another one than
    /// an app that you click. So there it is a locked file beside the data. Null while another process has it.
    /// </summary>
    internal static IDisposable? Lock(string folder)
    {
        if (!OperatingSystem.IsLinux())
            return new MemoryStream();
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new MemoryStream(); // then the data can't be opened either, and a window says so
        }
        try
        {
            return new FileStream(Path.Combine(folder, "running.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (UnauthorizedAccessException)
        {
            return new MemoryStream();
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>The app runs once per user. Starting it again opens the window of the one that runs, unless this one is newer:
    /// installing a Flatpak leaves the old version running, so that one quits and this one takes its place.</summary>
    private static bool RunningAppLeaves()
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            pipe.Connect(2000);
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            return Ask(pipe, Version, patience.Token).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log(e);
            return false;
        }
    }

    private static bool TakeOver(Mutex single)
    {
        try
        {
            return single.WaitOne(TimeSpan.FromSeconds(10));
        }
        catch (AbandonedMutexException)
        {
            return true; // the old one ended without letting go of it, and now it is ours
        }
    }

    /// <summary>The second start says its version. True if the running app quits for it. Versions up to 1.1.0 don't answer.</summary>
    internal static async Task<bool> Ask(Stream pipe, Version mine, CancellationToken stop)
    {
        await pipe.WriteAsync(Encoding.UTF8.GetBytes($"{mine}\n"), stop).ConfigureAwait(false);
        using var reader = new StreamReader(pipe, leaveOpen: true);
        return await reader.ReadLineAsync(stop).ConfigureAwait(false) == Leaving;
    }

    /// <summary>The running app's side of <see cref="Ask"/>. True if the other one is newer, so this one has to quit.</summary>
    internal static async Task<bool> Answer(Stream pipe, Version mine, CancellationToken stop)
    {
        using var reader = new StreamReader(pipe, leaveOpen: true);
        if (!Version.TryParse(await reader.ReadLineAsync(stop).ConfigureAwait(false), out var other) || other <= mine)
            return false;
        await pipe.WriteAsync(Encoding.UTF8.GetBytes($"{Leaving}\n"), stop).ConfigureAwait(false);
        return true;
    }

    public static async Task ListenForSecondStart(Action show, Action quit)
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                var leave = false;
                try
                {
                    using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    leave = await Answer(pipe, Version, patience.Token).ConfigureAwait(false);
                }
                catch (Exception e) when (e is IOException or OperationCanceledException)
                {
                    // An older version only connects and says nothing. It wants the window too.
                }
                Dispatcher.UIThread.Post(leave ? quit : show);
                if (leave)
                    return;
            }
            catch (IOException e)
            {
                Log(e);
                await Task.Delay(5000).ConfigureAwait(false);
            }
        }
    }
}
