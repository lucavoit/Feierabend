using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core.Dockhand;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>What Feierabend and Dockhand share. Dockhand's settings have the same three switches, and there is only one of each.</summary>
internal sealed class TogetherSettings : UserControl
{
    private const string DockhandPage = "https://github.com/madebyotters/dockhand/releases";
    private readonly DeckLink _deck;

    public TogetherSettings(DeckLink deck)
    {
        _deck = deck;
        Update();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _deck.StateChanged += Update;
        _deck.TogetherChanged += Update;
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _deck.StateChanged -= Update;
        _deck.TogetherChanged -= Update;
    }

    private void Update()
    {
        var (on, links) = (_deck.IsTogether, _deck.Links);
        var parts = Look.Stack(10);
        if (!on)
        {
            var why = Look.Label(_deck.State switch
            {
                DeckState.Connected => T("This Dockhand is too old for it. A newer one can share more than keys.", "Dieses Dockhand ist dafür zu alt. Ein neueres kann mehr teilen als Tasten."),
                DeckState.Off or DeckState.Refused => T("Switch on the keys above first. Dockhand puts them on your stream deck and knows your ride home.", "Schalte zuerst oben die Tasten ein. Dockhand bringt sie auf dein Stream Deck und kennt deine Fahrt nach Hause."),
                _ => T("Dockhand isn't running. It puts keys for Feierabend on your stream deck and knows your ride home.", "Dockhand läuft nicht. Es bringt Tasten für Feierabend auf dein Stream Deck und kennt deine Fahrt nach Hause."),
            });
            why.Name = "TogetherWhy";
            var get = Look.Button("GetDockhand", T("Get Dockhand", "Dockhand holen"), () => _ = TopLevel.GetTopLevel(this)?.Launcher.LaunchUriAsync(new(DockhandPage)));
            get.HorizontalAlignment = HorizontalAlignment.Left;
            parts.Children.AddRange([why, get]);
        }
        var switches = Look.Stack(6,
            One(DeckLinks.EndName, T("When your workday ends", "Wann dein Arbeitstag endet"), T("For the way home key in Dockhand", "Für die Heimweg-Taste in Dockhand"), links.End),
            One(DeckLinks.RideName, T("Your ride home", "Deine Fahrt nach Hause"), T("Shown under your day", "Steht unter deinem Tag"), links.Ride),
            One(DeckLinks.HeliName, T("Heli walks between them", "Heli geht hin und her"), T("Off: each app has its own", "Aus: Jede App hat ihren eigenen"), links.Heli));
        (switches.Name, switches.IsEnabled, switches.Opacity) = ("TogetherSwitches", on, on ? 1 : .5);
        parts.Children.Add(switches);
        Content = parts;
    }

    private CheckBox One(string name, string title, string about, bool isOn)
    {
        var box = new CheckBox { Name = "Link_" + name, IsChecked = isOn, Content = Look.Stack(0, Look.Label(title), Look.Label(about, 14, color: "Dim")) }.Say(title);
        box.IsCheckedChanged += (_, _) => _deck.Switch(name, box.IsChecked == true);
        return box;
    }
}
