using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Application.Party;
using Nuvio.Desktop.Party;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Party;

namespace Nuvio.Desktop.Player;

// The panel owns the heartbeat timer even while its dialog is closed.
internal sealed record SuspendedParty(PartySession Session, PartyPanel Panel);

public sealed partial class PlayerView
{
    private PartySession? party;
    private PartyPanel? partyPanel;
    private ContentDialog? partyDialog;

    internal void EnableParty(PartyService service, PlaybackSession session, SuspendedParty? suspended = null)
    {
        if (suspended != null && suspended.Session.TryResumePlayer(session, _player))
        {
            party = suspended.Session;
            partyPanel = suspended.Panel;
            partyPanel.MicrophoneChanged += ShowMicrophone;
        }
        else
        {
            suspended?.Panel.Detach();
            if (PartyMedia.From(session) == null) return;
            party = service.Open(session, _player);
        }
        WatchParty.Visibility = Visibility.Visible;
    }

    private async void ShowParty(object sender, RoutedEventArgs args)
    {
        if (_detached || party == null || partyDialog != null) return;
        if (partyPanel == null)
        {
            partyPanel = new PartyPanel(party);
            partyPanel.MicrophoneChanged += ShowMicrophone;
        }
        var styles = Microsoft.UI.Xaml.Application.Current.Resources;
        partyDialog = new ContentDialog
        {
            Style = (Style)styles["SystemSettingsDialog"],
            XamlRoot = XamlRoot,
            Title = new TextBlock { Text = UiStrings.Current[LabelKey.PartyTitle], Style = (Style)styles["DialogHeading"] },
            Content = partyPanel,
            CloseButtonText = UiStrings.Current[LabelKey.ActionBack]
        };
        try { await partyDialog.ShowDismissibleAsync(); }
        catch (System.Runtime.InteropServices.COMException) when (_detached) { }
        finally
        {
            // The panel and room outlive the dialog, but a destructive prompt belongs to this opening.
            partyPanel?.CancelConfirmation();
            partyDialog.Content = null;
            partyDialog = null;
        }
    }

    private void ShowMicrophone(bool active) => LiveMic.Visibility = VisibleWhen(active);

    private void MutePartyMic(object sender, RoutedEventArgs args) => partyPanel?.MuteMic();

    private bool TryPartyControl(bool? paused = null, long? position = null)
    {
        if (party?.Snapshot == null || partyPanel == null) return false;
        if (!party.CanControl) ShowMessage(UiStrings.Current[party.Connected ? LabelKey.PartyHostOnlyNote : LabelKey.PartyReconnecting]);
        else partyPanel.ChangePlayback(paused, position);
        return true;
    }

    private void SuspendParty()
    {
        if (party?.Snapshot == null || partyPanel == null)
        {
            CloseParty();
            return;
        }
        party.SuspendPlayer();
        partyPanel.PlayerSuspended();
        partyPanel.CancelConfirmation();
        partyDialog?.Hide();
    }

    internal SuspendedParty? TakeParty()
    {
        if (party?.Snapshot == null || partyPanel == null) return null;
        SuspendParty();
        partyPanel.MicrophoneChanged -= ShowMicrophone;
        var suspended = new SuspendedParty(party, partyPanel);
        party = null;
        partyPanel = null;
        return suspended;
    }

    private void CloseParty()
    {
        partyDialog?.Hide();
        if (partyPanel != null)
        {
            partyPanel.MicrophoneChanged -= ShowMicrophone;
            partyPanel.Detach();
        }
        else if (party != null) _ = party.DisposeAsync();
    }
}
