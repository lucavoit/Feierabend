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
    private const string DockhandPage = "https://github.com/otterwerk/dockhand/releases";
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
        var about = Look.Label(T("Feierabend and Dockhand help each other: their otters go on visits. Dockmar looks after your keys there.", "Feierabend und Dockhand helfen einander: Ihre Otter besuchen sich. Dockmar kümmert sich dort um deine Tasten."), 14, color: "Dim");
        about.VerticalAlignment = VerticalAlignment.Center;
        var pair = new OtterPair(Otter.Helpmut, Otter.Dockmar) { Opacity = on ? 1 : .5, Margin = new(16, 0, 0, 0) };
        Grid.SetColumn(pair, 1);
        parts.Children.Add(new Grid { ColumnDefinitions = new("*,Auto"), Children = { about, pair } });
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
            One(DeckLinks.EndName, T("Helpmut tells when your day ends", "Helpmut sagt, wann dein Tag endet"), T("For the way home key in Dockhand", "Für die Heimweg-Taste in Dockhand"), links.End),
            One(DeckLinks.RideName, T("Dockmar brings your ride home", "Dockmar bringt deine Fahrt nach Hause"), T("Shown under your day", "Steht unter deinem Tag"), links.Ride),
            One(DeckLinks.HeliName, T("The otters visit each other", "Die Otter besuchen einander"), T("Off: each stays at home", "Aus: Jeder bleibt zu Hause"), links.Heli));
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
