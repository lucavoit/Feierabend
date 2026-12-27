using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Feierabend.Core.Dockhand;

namespace Feierabend;

/// <summary>The switch for the keys on a deck, and whether it works right now.</summary>
internal sealed class DeckSettings : UserControl
{
    private readonly DeckLink _deck;
    private readonly CheckBox _on = new() { Name = "Dockhand", Content = "Control Feierabend from my deck" };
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
            DeckState.Searching => ("Dockhand isn't running. The keys work as soon as it is.", "Dim"),
            DeckState.Asking => ("Dockhand asks if Feierabend may connect. Choose Yes there.", "Hot"),
            DeckState.Connected => ("Connected. The keys are in Dockhand's editor under Feierabend.", "Good"),
            DeckState.Refused => ("Dockhand didn't allow it. Wait a minute, then switch it on to ask again.", "Hot"),
            _ => ("", "Dim"),
        };
        _state.IsVisible = text.Length > 0;
        _state.Content = Look.Label(text, 14, FontWeight.SemiBold, color);
    }
}
