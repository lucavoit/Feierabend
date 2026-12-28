using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>
/// Starts the program the user chose for handing over hours, and waits for it to end. It learns through its environment where to read the hours
/// (docs/EXPORT.md), so the key is never part of a command line that others could see.
/// </summary>
internal sealed class ProgramRun(Func<string> address, string key, IReadOnlyList<DateOnly> days)
{
    public static readonly string[] WindowsTypes = [".exe", ".bat", ".cmd", ".ps1", ".py"];

    public IReadOnlyList<DateOnly> Days => days;
    public bool Ended { get; private set; }

    /// <summary>On the app's thread, with what went wrong or null.</summary>
    public event Action<string?>? Finished;

    public void Start(string path)
    {
        try
        {
            var process = Process.Start(Command(path)) ?? throw new InvalidOperationException();
            _ = Wait(process);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            End(T($"{Path.GetFileName(path)} can't be started. Choose your program again.", $"{Path.GetFileName(path)} kann nicht gestartet werden. Wähl dein Programm noch einmal aus."));
        }

        async Task Wait(Process process)
        {
            using (process)
            {
                await process.WaitForExitAsync().ConfigureAwait(false);
                var code = process.ExitCode;
                End(code == 0 ? null : T($"{Path.GetFileName(path)} stopped with error {code}.", $"{Path.GetFileName(path)} wurde mit Fehler {code} beendet."));
            }
        }
    }

    private void End(string? problem) => Dispatcher.UIThread.Post(() =>
    {
        Ended = true;
        Finished?.Invoke(problem);
    });

    internal ProcessStartInfo Command(string path)
    {
        var start = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".py" => new ProcessStartInfo(OperatingSystem.IsWindows() ? "py" : "python3", [path]),
            ".ps1" => new ProcessStartInfo("powershell", ["-NoProfile", "-File", path]),
            _ => new ProcessStartInfo(path),
        };
        start.UseShellExecute = false; // the environment can't be set otherwise
        start.WorkingDirectory = Path.GetDirectoryName(path) ?? "";
        start.Environment["FEIERABEND_URL"] = address();
        start.Environment["FEIERABEND_KEY"] = key;
        start.Environment["FEIERABEND_DAYS"] = string.Join(',', days.Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        return start;
    }
}
