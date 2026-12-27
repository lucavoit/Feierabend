using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Feierabend.Core.Dockhand;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>The switch for the keys on a deck, and whether it works right now.</summary>
internal sealed class DeckSettings : UserControl
{
    private readonly DeckLink _deck;
    private readonly CheckBox _on = new() { Name = "Dockhand", Content = T("Control Feierabend from my deck", "Feierabend von meinem Deck aus steuern") };
    private readonly ContentControl _state = new() { Name = "DockhandState" };

    public DeckSettings(DeckLink deck)
    {
        _deck = deck;
        Content = Look.Stack(8, _on, _state);
        Update();
        _on.IsCheckedChanged += (_, _) => { if (_on.IsChecked is { } on && on != deck.Enabled) deck.SetEnabled(on); };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _deck.StateChanged += Update;
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _deck.StateChanged -= Update;
    }

    private void Update()
    {
        _on.IsChecked = _deck.Enabled;
        var (text, color) = _deck.State switch
        {
            DeckState.Searching => (T("Dockhand isn't running. The keys work as soon as it is.", "Dockhand läuft nicht. Sobald es läuft, funktionieren die Tasten."), "Dim"),
            DeckState.Asking => (T("Dockhand asks if Feierabend may connect. Choose Yes there.", "Dockhand fragt, ob sich Feierabend verbinden darf. Wähl dort Ja."), "Hot"),
            DeckState.Connected => (T("Connected. The keys are in Dockhand's editor under Feierabend.", "Verbunden. Die Tasten findest du im Editor von Dockhand unter Feierabend."), "Good"),
            DeckState.Refused => (T("Dockhand didn't allow it. Wait a minute, then switch it on to ask again.", "Dockhand hat es nicht erlaubt. Warte eine Minute und schalte es ein, um noch einmal zu fragen."), "Hot"),
            _ => ("", "Dim"),
        };
        _state.IsVisible = text.Length > 0;
        _state.Content = Look.Label(text, 14, FontWeight.SemiBold, color);
    }
}
