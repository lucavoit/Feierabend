using Avalonia;
using Avalonia.Media;
using Feierabend.Core;
using OtterKit;
using OtterKit.Ui;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>How new versions look in this app. Everything else about them comes from otter-kit.</summary>
internal static class NewVersions
{
    private static readonly IBrush Pill = Look.Paint("#1CFFFFFF"), PillOver = Look.Paint("#30FFFFFF");

    /// <param name="heliIsHere">Heli brings the new version himself, so he is away from his meadow for that time.</param>
    public static UpdateLook In(Tracker tracker, Action<bool>? heliIsHere = null) => new("Feierabend", T, () =>
    {
        IBrush C(string name) => Application.Current!.TryGetResource(name, Application.Current.ActualThemeVariant, out var b) && b is IBrush brush ? brush : Brushes.Gray;
        return new(C("Bg"), C("Ink"), C("Dim"), C("Line"), C("Side"), Look.Petrol, Look.PetrolOver, Look.White, C("Hot"), Pill, PillOver, Look.White);
    }, () => T("Your times stay where they are.", "Deine Zeiten bleiben, wo sie sind."), () => tracker.HeliOn ? Otter.Helpmut : null, Here: heliIsHere);
}
