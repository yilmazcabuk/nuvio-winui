using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Localization;
using Nuvio.Application.Party;
using Nuvio.Domain.Party;
using Nuvio.Windows.Integration;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Nuvio.Desktop.Party;

public sealed partial class PartyPanel
{
    private PartyPreview? invitation;
    private CancellationTokenSource? artwork;
    internal event Action<PartyPreview>? WatchRequested;
    internal Func<PartyMedia, string?>? PreviewArtwork { get; set; }
    internal Func<PartyMedia, CancellationToken, Task<string?>>? PreviewArtworkAsync { get; set; }

    internal void Prefill(string invite)
    {
        Code.Text = invite;
        if (IsLoaded) LookupRoom();
        else Loaded += PreviewOnLoad;
    }

    private void PreviewOnLoad(object sender, RoutedEventArgs args)
    {
        Loaded -= PreviewOnLoad;
        LookupRoom();
    }

    private void CodeKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter) return;
        args.Handled = true;
        if (!args.KeyStatus.WasKeyDown) LookupRoom();
    }

    private void PreviewRoom(object sender, RoutedEventArgs args) => LookupRoom();

    private async void LookupRoom()
    {
        string input = AppLink.Parse(Code.Text) is { Kind: LinkKind.Party } link ? link.Value : Code.Text;
        if (!await RunAsync(async () =>
        {
            var preview = await session.PreviewAsync(input);
            if (!detached) ShowPreview(preview);
        })) return;
        if (Watch.IsEnabled && Watch.Visibility == Visibility.Visible) Watch.Focus(FocusState.Programmatic);
        else if (Companion.IsEnabled && session.IsCompanion) Companion.Focus(FocusState.Programmatic);
    }

    private static string Title(PartyMedia media) => media.CatalogEntry().Title.Name;

    private static string Episode(PartyMedia media) =>
        media.Season is { } season && media.Episode is { } episode
            ? UiStrings.Current.Format(LabelKey.ComposePlayerEpisodeCodeFull, season, episode) : "";

    private void ShowPreview(PartyPreview preview)
    {
        if (preview.Media is not { } media) return;
        var strings = UiStrings.Current;
        invitation = preview;
        Lookup.Visibility = Visibility.Collapsed;
        Preview.Visibility = Visibility.Visible;
        PreviewTitle.Text = Title(media);
        PreviewEpisode.Text = Episode(media);
        PreviewEpisode.Visibility = VisibleWhen(PreviewEpisode.Text.Length > 0);
        PreviewHost.Text = preview.Host == null ? "" : $"{strings[LabelKey.PartyHost]} · {preview.Host.DisplayName}";
        PreviewHost.Visibility = VisibleWhen(preview.Host != null);
        Capacity.Text = $"{strings[LabelKey.PartyPeople]} · {preview.Members}/{preview.MaxMembers}";
        PreviewPeople.Children.Clear();
        foreach (var member in preview.Participants ?? [])
            PreviewPeople.Children.Add(MemberRow(new(member, member.Id == preview.Host?.Id)));
        PreviewPeople.Visibility = VisibleWhen(PreviewPeople.Children.Count != 0);

        bool full = preview.Members >= preview.MaxMembers;
        bool mismatch = !session.IsCompanion && media.Key != session.Media?.Key;
        PreviewWarning.Visibility = VisibleWhen(full || mismatch);
        PreviewWarning.Text = strings[full ? LabelKey.PartyFull : LabelKey.PartyWrongVideo];
        Watch.Visibility = VisibleWhen(!session.IsCompanion || WatchRequested != null);
        Companion.Visibility = VisibleWhen(session.IsCompanion);
        Watch.IsEnabled = !full && !mismatch;
        Companion.IsEnabled = !full;
        Entry.ChangeView(null, 0, null, true);
        StopArtwork();
        Poster.SourcePath = PreviewArtwork?.Invoke(media);
        if (string.IsNullOrEmpty(Poster.SourcePath) && PreviewArtworkAsync != null)
        {
            artwork = new CancellationTokenSource();
            _ = LoadPosterAsync(media, artwork.Token);
        }
    }

    private async Task LoadPosterAsync(PartyMedia media, CancellationToken ct)
    {
        try
        {
            var path = await PreviewArtworkAsync!(media, ct);
            if (!ct.IsCancellationRequested) Poster.SourcePath = path;
        }
        catch (Exception error) when (error is OperationCanceledException or HttpRequestException or IOException
            or Application.Accounts.AccountException or Application.Streams.StreamDiscoveryException)
        {
            // An unavailable catalog image must never prevent joining a room.
        }
    }

    private void StopArtwork()
    {
        artwork?.Cancel();
        artwork?.Dispose();
        artwork = null;
        Poster.SourcePath = null;
    }

    private void ClearPreview()
    {
        StopArtwork();
        invitation = null;
        PreviewPeople.Children.Clear();
        Preview.Visibility = Visibility.Collapsed;
        Lookup.Visibility = Visibility.Visible;
    }

    private void ChangeCode(object sender, RoutedEventArgs args)
    {
        ClearPreview();
        Notify("");
        Code.Focus(FocusState.Programmatic);
        Code.SelectAll();
    }

    private async void WatchHere(object sender, RoutedEventArgs args)
    {
        if (invitation == null || !Watch.IsEnabled || busy) return;
        if (session.IsCompanion) WatchRequested?.Invoke(invitation);
        else await JoinInvitationAsync(invitation);
    }

    private async void JoinCompanion(object sender, RoutedEventArgs args)
    {
        if (session.IsCompanion && invitation != null && Companion.IsEnabled) await JoinInvitationAsync(invitation);
    }

    internal async Task<bool> JoinInvitationAsync(PartyPreview preview)
    {
        if (detached || busy || session.Snapshot != null) return false;
        Code.Text = preview.Code;
        if (await RunAsync(() => session.JoinAsync(preview))) return session.Connected;
        if (!detached) ClearPreview();
        return false;
    }

    private void CopyInvite(object sender, RoutedEventArgs args)
    {
        if (session.Snapshot?.Party is not { } room || PartySnapshot.ParseCode(room.Code) is not { } code) return;
        bool copied = false;
        try
        {
            var data = new DataPackage();
            data.SetText("nuvio://party/" + code);
            copied = Clipboard.SetContentWithOptions(data, new ClipboardContentOptions
            {
                IsAllowedInHistory = false, IsRoamable = false
            });
        }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { }
        if (!copied) SelectTab(SettingsTab);
        Notify(UiStrings.Current[copied ? LabelKey.ActionCopied : LabelKey.PartyCopyFailed]);
    }
}
