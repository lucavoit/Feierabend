using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Avalonia.Threading;
using Feierabend.Core;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>
/// Starts the program the user chose for handing over hours, and waits for it to end. It learns through its environment where to read the hours
/// (docs/EXPORT.md), so the key is never part of a command line that others could see.
/// </summary>
internal sealed class ProgramRun(Func<string> address, Connector connector, IReadOnlyList<DateOnly> days)
{
    public static readonly string[] WindowsTypes = [".exe", ".bat", ".cmd", ".ps1", ".py"];

    public IReadOnlyList<DateOnly> Days => days;
    public int Connector => connector.Id;
    /// <summary>The last line it printed.</summary>
    public string? Line { get; private set; }
    public bool Ended { get; private set; }

    /// <summary>On the app's thread, with what went wrong or null.</summary>
    public event Action<string?>? Finished;
    /// <summary>On the app's thread, when there is a new line.</summary>
    public event Action? Said;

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
                string? last = null, error = null;
                var reading = Task.WhenAll(
                    Read(process.StandardOutput, line => Dispatcher.UIThread.Post(() => { Line = last = line; Said?.Invoke(); })),
                    Read(process.StandardError, line => error = char.IsWhiteSpace(line[0]) ? error : line)); // a stack trace is indented, what went wrong is not
                await process.WaitForExitAsync().ConfigureAwait(false);
                // A browser it started may stay open and keep the output with it.
                await Task.WhenAny(reading, Task.Delay(1000)).ConfigureAwait(false);
                var code = process.ExitCode;
                Dispatcher.UIThread.Post(() => End(code == 0 ? null : Problem(error ?? last) ?? T($"{Path.GetFileName(path)} stopped with error {code}.", $"{Path.GetFileName(path)} wurde mit Fehler {code} beendet.")));
            }
        }

        static async Task Read(StreamReader from, Action<string> each)
        {
            while (await from.ReadLineAsync().ConfigureAwait(false) is { } line)
                if (line.Trim().Length > 0)
                    each(line.TrimEnd() is { Length: > 200 } much ? much[..200] + "…" : line.TrimEnd());
        }
    }

    /// <summary>What .NET puts in front of an error it didn't expect helps nobody.</summary>
    private static string? Problem(string? line)
    {
        const string Start = "Unhandled exception. ";
        if (line is null || !line.StartsWith(Start, StringComparison.Ordinal))
            return line;
        var rest = line[Start.Length..];
        return rest.IndexOf(": ", StringComparison.Ordinal) is > 0 and var at ? rest[(at + 2)..] : rest;
    }

    private void End(string? problem)
    {
        Ended = true;
        Finished?.Invoke(problem);
    }

    internal ProcessStartInfo Command(string path)
    {
        var start = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".py" => new ProcessStartInfo(OperatingSystem.IsWindows() ? "py" : "python3", [path]),
            ".ps1" => new ProcessStartInfo("powershell", ["-NoProfile", "-File", path]),
            _ => new ProcessStartInfo(path),
        };
        start.UseShellExecute = false; // the environment can't be set otherwise
        (start.RedirectStandardOutput, start.RedirectStandardError, start.CreateNoWindow) = (true, true, true);
        start.StandardOutputEncoding = start.StandardErrorEncoding = Encoding.UTF8;
        (start.Environment["PYTHONIOENCODING"], start.Environment["PYTHONUNBUFFERED"]) = ("utf-8", "1"); // or its lines come late and with wrong umlauts
        start.WorkingDirectory = Path.GetDirectoryName(path) ?? "";
        start.Environment["FEIERABEND_URL"] = address();
        start.Environment["FEIERABEND_KEY"] = connector.Key;
        return start;
    }
}
