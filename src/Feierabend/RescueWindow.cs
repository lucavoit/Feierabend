using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Feierabend.Core;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>Opens in place of the app when its data can't be read. It says why, and offers a way on.</summary>
internal sealed class RescueWindow : Window
{
    private const string Newest = "https://github.com/madebyotters/Feierabend/releases/latest";
    private readonly TextBlock _problem = Look.Label("", 14, FontWeight.Medium, "Hot");

    /// <param name="start">Starts the app again. This window closes when it returns true.</param>
    public RescueWindow(Exception error, string database, Func<bool> start)
    {
        (Name, Title, Width, SizeToContent, CanResize) = ("Rescue", "Feierabend", 520, SizeToContent.Height, false);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        this.Paint(BackgroundProperty, "Bg");
        _problem.IsVisible = false;
        var folder = Path.GetDirectoryName(database)!;

        void Again(Action? first = null)
        {
            try
            {
                first?.Invoke();
                if (start())
                    Close();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                (_problem.Text, _problem.IsVisible) = (e.Message, true);
            }
        }

        var quit = Look.Button("RescueQuit", T("Quit", "Beenden"), Close);
        var tryAgain = Look.Button("RescueAgain", T("Try again", "Noch einmal versuchen"), () => Again(), true);
        if (DamagedData.IsNewer(error))
            Content = Page(T("Your data is from a newer version", "Deine Daten sind von einer neueren Version"),
                T($"This is Feierabend {Program.Version.ToString(3)}, and a newer one has already used your data. Get the newest version, and everything is there again.", $"Das ist Feierabend {Program.Version.ToString(3)}, und eine neuere Version hat deine Daten schon verwendet. Hol dir die neueste Version, dann ist alles wieder da."),
                Look.Button("RescueUpdate", T("Get the newest version", "Neueste Version holen"), () => _ = Launcher.LaunchUriAsync(new(Newest)), true), quit);
        else if (!DamagedData.IsDamage(error))
            Content = Page(T("Your data can’t be opened", "Deine Daten lassen sich nicht öffnen"),
                T($"Your computer says: {error.Message}", $"Dein Computer meldet: {error.Message}") + "\n" + T($"The data is in {folder}", $"Die Daten liegen in {folder}"), tryAgain, quit);
        else if (DamagedData.NewestBackup(Path.Combine(folder, "backups")) is { } backup)
            Content = Page(T("Your data is damaged", "Deine Daten sind beschädigt"),
                T($"There is a backup from {backup.Day.In("d MMMM yyyy")}. Times you tracked after it are missing there. The damaged file is kept.", $"Es gibt eine Sicherung vom {backup.Day.In("d MMMM yyyy")}. Zeiten, die du danach erfasst hast, fehlen darin. Die beschädigte Datei bleibt erhalten."),
                Look.Button("RescueBackup", T("Use the backup", "Sicherung verwenden"), () => Again(() => DamagedData.Replace(database, backup.File, DateTime.Now)), true), quit);
        else
            Content = Page(T("Your data is damaged", "Deine Daten sind beschädigt"),
                T("There is no backup that can be read. You can start from the beginning. The damaged file is kept.", "Es gibt keine lesbare Sicherung. Du kannst von vorne beginnen. Die beschädigte Datei bleibt erhalten."),
                Look.Button("RescueFresh", T("Start from the beginning", "Von vorne beginnen"), () => Again(() => DamagedData.Replace(database, null, DateTime.Now)), true), quit);
    }

    private StackPanel Page(string title, string text, params Control[] buttons)
    {
        var page = Look.Stack(14, Look.Heading(title, 24), Look.Label(text), _problem, Look.Side(buttons));
        page.Margin = new Thickness(28, 24);
        return page;
    }
}
