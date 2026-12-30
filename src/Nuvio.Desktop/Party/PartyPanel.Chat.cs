using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Localization;
using Nuvio.Domain.Party;
using VirtualKey = Windows.System.VirtualKey;

namespace Nuvio.Desktop.Party;

public sealed partial class PartyPanel
{
    private bool shown;
    private bool followLatest = true;
    private long joinedAt;
    private PartyMessage[] displayed = [];
    private readonly HashSet<long> unreadIds = [];
    internal int UnreadCount => unreadIds.Count;
    private bool ChatVisible => shown && IsLoaded && ChatTab.Selected && confirm == null;
    private bool ReadingLatest => ChatScroll.ScrollableHeight - ChatScroll.VerticalOffset <= 12;
    private string ChatTabName => UnreadCount == 0 ? ChatLabel.Text :
        $"{ChatLabel.Text} · {UiStrings.Current[LabelKey.PartyChatNewMessages]} {UnreadCount}";

    internal void SetVisible(bool visible)
    {
        shown = visible;
        if (visible && ChatTab.Selected) ResumeChat();
    }

    private void MessageKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter) return;
        args.Handled = true;
        if (!args.KeyStatus.WasKeyDown) Send(sender, new());
    }

    private async void Send(object sender, RoutedEventArgs args)
    {
        string text = Message.Text;
        if (string.IsNullOrWhiteSpace(text) || busy) return;
        bool sent = await RunAsync(() => session.SendAsync(text));
        if (detached) return;
        if (sent && Message.Text == text) Message.Text = "";
        if (ChatVisible) Message.Focus(FocusState.Programmatic);
    }

    private void ResetChat()
    {
        displayed = [];
        followLatest = true;
        Chat.Children.Clear();
        EmptyChat.Visibility = Visibility.Visible;
        MarkRead();
    }

    private void ReadChat(object sender, ScrollViewerViewChangedEventArgs args)
    {
        if (!ChatVisible) return;
        followLatest = ReadingLatest;
        if (followLatest) MarkRead();
    }

    private void MarkRead()
    {
        if (UnreadCount == 0) return;
        unreadIds.Clear();
        RefreshBadge();
    }

    private void RefreshBadge()
    {
        Unread.Visibility = Badge.Visibility = VisibleWhen(UnreadCount != 0);
        BadgeText.Text = UnreadCount > 99 ? "99+" : UnreadCount.ToString();
        ChatTab.SetSelection(ChatTab.Selected, ChatTabName);
        StatusChanged?.Invoke();
    }

    private void ShowLatest(object sender, RoutedEventArgs args)
    {
        if (!ChatVisible) return;
        followLatest = true;
        MarkRead();
        ResumeChat();
        ChatScroll.Focus(FocusState.Keyboard);
    }

    private void ResumeChat()
    {
        if (!shown) return;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (detached || !ChatVisible) return;
            ChatScroll.UpdateLayout();
            if (followLatest)
                ChatScroll.ChangeView(null, ChatScroll.ScrollableHeight, null, disableAnimation: true);
            if (ReadingLatest) MarkRead();
        });
    }

    private void UpdateChat(PartyMessage[] messages)
    {
        if (displayed == messages || displayed.SequenceEqual(messages)) return;
        var oldIds = displayed.Select(m => m.Id).ToHashSet();
        var nextIds = messages.Select(m => m.Id).ToHashSet();
        bool following = followLatest && (!ChatVisible || ReadingLatest);
        int before = UnreadCount;
        unreadIds.IntersectWith(nextIds);
        // Messages fetched after joining can include earlier history or our own sends.
        if (!ChatVisible || !following)
            foreach (var message in messages)
                if (!message.Mine && message.SentAt >= joinedAt && !oldIds.Contains(message.Id))
                    unreadIds.Add(message.Id);

        // The session keeps 100 messages. Keep the same elements for retained rows, including
        // when an earlier message arrives after our send was acknowledged.
        double offset = ChatScroll.VerticalOffset;
        for (int i = displayed.Length - 1; i >= 0; --i)
        {
            if (nextIds.Contains(displayed[i].Id)) continue;
            var child = (FrameworkElement)Chat.Children[i];
            if (!following && child.ActualOffset.Y < offset)
                offset = Math.Max(0, offset - child.ActualHeight - Chat.Spacing);
            Chat.Children.RemoveAt(i);
        }
        for (int i = 0; i < messages.Length; i++)
            if (!oldIds.Contains(messages[i].Id)) Chat.Children.Insert(i, Bubble(messages[i]));
        displayed = messages;
        EmptyChat.Visibility = VisibleWhen(messages.Length == 0);
        if (before != UnreadCount) RefreshBadge();
        followLatest = following;
        if (!ChatVisible) return;
        if (following) ResumeChat();
        else if (offset < ChatScroll.VerticalOffset)
            ChatScroll.ChangeView(null, offset, null, disableAnimation: true);
    }

    private Grid Bubble(PartyMessage message)
    {
        var row = new Grid
        {
            ColumnSpacing = 8, Margin = message.Mine ? new Thickness(30, 0, 0, 0) : new Thickness(0, 0, 16, 0),
            HorizontalAlignment = message.Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left
        };
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        if (!message.Mine)
        {
            var member = roster.FirstOrDefault(m => m.Member.Id == message.MemberId);
            var avatar = Avatar(message.Name, member?.Member.AvatarColor, size: 28);
            avatar.VerticalAlignment = VerticalAlignment.Top;
            row.Children.Add(avatar);
        }
        var stack = new StackPanel { Spacing = 3 };
        var name = message.Mine ? UiStrings.Current[LabelKey.PartyYou] : message.Name;
        var time = message.SentAt is > 0 and < 253402300800000 ?
            " · " + DateTimeOffset.FromUnixTimeMilliseconds(message.SentAt).ToLocalTime().ToString("t", CultureInfo.CurrentCulture) : "";
        stack.Children.Add(new TextBlock
        {
            Style = DesignMetrics.Style("CaptionText"), Text = name + time,
            Foreground = Ink(message.Mine ? "Accent" : "SecondaryText")
        });
        stack.Children.Add(new TextBlock
        {
            Style = DesignMetrics.Style("BodyText"), Text = message.Body, IsTextSelectionEnabled = true
        });
        var bubble = new Border
        {
            Background = Ink(message.Mine ? "SelectionTint" : "FieldSurface"),
            Padding = new Thickness(12, 8, 12, 10), Child = stack,
            CornerRadius = message.Mine ? new CornerRadius(14, 14, 4, 14) : new CornerRadius(4, 14, 14, 14)
        };
        Grid.SetColumn(bubble, 1);
        row.Children.Add(bubble);
        return row;
    }
}
