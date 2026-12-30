using Microsoft.UI.Xaml;
using Nuvio.Desktop.Party;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    private void AttachReactions(PartyPanel panel)
    {
        // Keep the corner clear of transport controls, captions and modal menus.
        panel.ReactionLayer.Margin = new Thickness(18, 84, 18, 0);
        PlayerStage.Children.Insert(PlayerStage.Children.IndexOf(Chrome), panel.ReactionLayer);
    }

    private void DetachReactions(PartyPanel panel)
    {
        panel.ClearReactions();
        PlayerStage.Children.Remove(panel.ReactionLayer);
    }
}
