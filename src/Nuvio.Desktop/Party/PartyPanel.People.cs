using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;
using Nuvio.Application.Party;
using Nuvio.Desktop.Profiles;
using Nuvio.Domain.Party;

namespace Nuvio.Desktop.Party;

public sealed partial class PartyPanel
{
    private sealed record Person(PartyMember Member, bool Host, bool Me = false,
        PartyReadiness Readiness = PartyReadiness.Unknown, VoiceMember? Voice = null);

    private Person[] roster = [];
    private (ChoiceButton Button, TextBlock Caption, FrameworkElement Page)[] tabs = [];

    private static Brush Ink(string key) => (Brush)App.Current.Resources[key];

    private void ConfigureTabs()
    {
        tabs = [(ChatTab, ChatLabel, ChatPage), (PeopleTab, PeopleLabel, PeoplePage),
            (VoiceTab, VoiceLabel, VoicePage), (SettingsTab, SettingsLabel, SettingsPage)];
        foreach (var (button, caption, _) in tabs) ToolTipService.SetToolTip(button, caption.Text);
        if (!session.VoiceAvailable)
        {
            VoiceTab.Visibility = Visibility.Collapsed;
            Tabs.ColumnDefinitions[2].Width = new GridLength(0);
        }
    }

    private void FitPanel(object sender, SizeChangedEventArgs args)
    {
        var size = args.NewSize;
        Summary.Visibility = VisibleWhen(size.Height >= 330 || session.Snapshot?.Party?.Playback?.Waiting == true);
        UpdateReactions();
        double width = (size.Width - 21) / (session.VoiceAvailable ? 4 : 3);
        bool showText = size.Height >= 270;
        foreach (var (button, caption, _) in tabs)
        {
            if (button.Visibility != Visibility.Visible || !showText) continue;
            caption.Visibility = Visibility.Visible;
            caption.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            showText = caption.DesiredSize.Width + 8 <= width;
        }
        foreach (var (_, caption, _) in tabs) caption.Visibility = VisibleWhen(showText);
    }

    internal void OpenChat()
    {
        SelectTab(ChatTab);
        Message.Focus(FocusState.Programmatic);
    }

    internal void OpenVoice() => SelectTab(session.VoiceAvailable ? VoiceTab : PeopleTab);

    private void ChangeTab(object sender, RoutedEventArgs args) => SelectTab((ChoiceButton)sender);

    private void SelectTab(ChoiceButton current)
    {
        foreach (var (button, caption, page) in tabs)
        {
            bool selected = button == current;
            page.Visibility = VisibleWhen(selected);
            button.SetSelection(selected, button == ChatTab ? ChatTabName : caption.Text);
            button.Background = selected ? Ink("Accent") : null;
            button.Foreground = Ink(selected ? "AccentForeground" : "SecondaryText");
        }
        if (current == ChatTab) ResumeChat();
    }

    private void WaitForEveryone(object sender, RoutedEventArgs args) => Run(() => session.SetWaitingAsync(true));

    private void ResumeRoom(object sender, RoutedEventArgs args) => Run(() => session.SetWaitingAsync(false));

    private void ToggleAway(object sender, RoutedEventArgs args)
    {
        session.Away = MarkAway.IsChecked == true;
        session.MaintainRealtime();
        Render();
    }

    private void RenderReadiness()
    {
        if (session.Snapshot is not { Party: { } room } state) return;
        var labels = UiStrings.Current;
        bool waiting = room.Playback?.Waiting == true;
        bool host = session.Connected && state.IsHost;
        var episode = Episode(room.Media);
        var count = $"{labels[LabelKey.PartyPeople]} · {state.Members.Length}/{room.MaxMembers}";
        var ready = $"{labels[LabelKey.PartyReady]} · {session.ReadyCount}/{state.Members.Length}";
        PeopleTitle.Text = ready;
        Summary.Visibility = VisibleWhen(waiting || Active.ActualHeight >= 330);
        RoomTitle.Text = waiting && episode.Length > 0 ? $"{episode} · {Title(room.Media)}" : Title(room.Media);
        RoomInfo.Text = !session.Connected ? labels[LabelKey.PartyReconnecting] :
            waiting ? session.AllReady ? labels[LabelKey.PartyAllReady] :
                $"{labels[LabelKey.PartyWaiting]} · {session.ReadyCount}/{state.Members.Length}" :
            episode.Length > 0 ? $"{episode} · {count}" : count;
        InviteShortcut.Visibility = VisibleWhen(!waiting || !host);
        StartTogether.Visibility = VisibleWhen(waiting && host);
        StartTogether.Content = labels[session.AllReady ? LabelKey.ActionPlay : LabelKey.PartyPlayAnyway];
        HoldRoom.Visibility = VisibleWhen(host && !waiting);
        MarkAway.IsChecked = session.Away;
        MarkAway.IsEnabled = session.RealtimeConnected;
    }

    private void RenderPeople()
    {
        if (session.Snapshot is not { Party: { } room } state)
        {
            roster = [];
            Members.Children.Clear();
            VoiceRoster.Children.Clear();
            return;
        }
        var people = state.Members.Select(m => new Person(m, m.Id == room.HostMemberId, m.Id == state.MemberId,
            session.Readiness(m.Id), displayedVoiceMembers?.FirstOrDefault(v => v.MemberId == m.Id))).ToArray();
        // A command can briefly show Buffering between two timer ticks. Compare the next
        // decoder sample with what is actually on screen, even when it changed twice.
        myReadiness = people.FirstOrDefault(person => person.Me)?.Readiness ?? PartyReadiness.Unknown;
        if (roster.SequenceEqual(people)) return;
        roster = people;
        Members.Children.Clear();
        VoiceRoster.Children.Clear();
        foreach (var person in people)
        {
            Members.Children.Add(MemberRow(person));
            if (person.Voice != null) VoiceRoster.Children.Add(MemberRow(person with { Readiness = PartyReadiness.Unknown }));
        }
    }

    private static Border Avatar(string name, string? color, bool speaking = false, int size = 36)
    {
        var initial = string.IsNullOrWhiteSpace(name) ? "?" : StringInfo.GetNextTextElement(name.Trim()).ToUpperInvariant();
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
            Background = color == null ? Ink("SelectionTint") : new SolidColorBrush(ProfileCard.Parse(color, 70)),
            BorderThickness = new Thickness(speaking ? 2 : 0), BorderBrush = Ink("Accent"),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = initial, Style = DesignMetrics.Style("FieldLabel"), TextWrapping = TextWrapping.NoWrap,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
    }

    private static Grid MemberRow(Person person)
    {
        var strings = UiStrings.Current;
        var member = person.Member;
        bool speaking = person.Voice is { Muted: false, Deafened: false, Speaking: true };
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(Avatar(member.DisplayName, member.AvatarColor, speaking));
        var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(info, 1);
        row.Children.Add(info);
        info.Children.Add(new TextBlock
        {
            Style = DesignMetrics.Style("FieldLabel"),
            Text = member.DisplayName + (person.Me ? $" · {strings[LabelKey.PartyYou]}" : ""),
            MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis
        });
        LabelKey? playback = person.Readiness switch
        {
            PartyReadiness.Ready => LabelKey.PartyReady,
            PartyReadiness.Loading => LabelKey.PartyLoading,
            PartyReadiness.Paused => LabelKey.PartyPaused,
            PartyReadiness.Away => LabelKey.PartyAway,
            PartyReadiness.Disconnected => LabelKey.PartyDisconnected,
            PartyReadiness.Buffering => LabelKey.PartyBuffering,
            PartyReadiness.Companion => LabelKey.PartyCompanion,
            _ => null
        };
        LabelKey? voice = person.Voice switch
        {
            { Deafened: true } => LabelKey.PartyDeafened,
            { Muted: true } => LabelKey.ComposePlayerMuted,
            { Speaking: true } => LabelKey.PartySpeaking,
            { } => LabelKey.WindowsVoice,
            _ => null
        };
        if (playback != null || voice != null)
            info.Children.Add(new TextBlock
            {
                Style = DesignMetrics.Style("CaptionText"), Foreground = Ink(speaking ? "Accent" : "SecondaryText"),
                Text = string.Join(" · ", new[] { playback, voice }.OfType<LabelKey>().Select(key => strings[key]))
            });
        if (person.Host)
        {
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var badge = new Border
            {
                Background = Ink("SelectionTint"), Padding = new Thickness(8, 4, 8, 4),
                CornerRadius = new CornerRadius(9), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 104,
                Child = new TextBlock { Style = DesignMetrics.Style("CaptionText"),
                    Text = strings[LabelKey.PartyHost], Foreground = Ink("Accent") }
            };
            Grid.SetColumn(badge, 2);
            row.Children.Add(badge);
        }
        return row;
    }
}
