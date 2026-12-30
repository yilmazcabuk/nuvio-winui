using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;
using Nuvio.Application.Party;

namespace Nuvio.Desktop.Party;

public sealed partial class PartyPanel
{
    private static readonly (PartyReaction Kind, string Symbol, LabelKey Name)[] reactions =
    [
        (PartyReaction.Heart, "❤️", LabelKey.PartyHeart),
        (PartyReaction.Laugh, "😂", LabelKey.PartyLaugh),
        (PartyReaction.Wow, "😮", LabelKey.PartyWow),
        (PartyReaction.Clap, "👏", LabelKey.PartyClap),
        (PartyReaction.Sad, "😢", LabelKey.PartySad),
        (PartyReaction.Fire, "🔥", LabelKey.PartyFire)
    ];

    internal StackPanel ReactionLayer { get; } = new()
    {
        IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top,
        HorizontalAlignment = HorizontalAlignment.Right, Spacing = 5
    };
    private readonly List<(Guid Member, long Expires)> visibleReactions = [];
    private bool live;
    private PartyReadiness myReadiness;

    private static TextBlock Emoji(string symbol) => new()
    {
        Text = symbol, FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 20,
        IsColorFontEnabled = true, VerticalAlignment = VerticalAlignment.Center,
        IsTextScaleFactorEnabled = false
    };

    private void ConfigureReactions()
    {
        if (session.IsCompanion) CompanionReactions.Child = ReactionLayer;
        foreach (var (kind, symbol, name) in reactions)
        {
            var button = new Button
            {
                Style = DesignMetrics.Style("SubtleAction"), Content = Emoji(symbol),
                HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0, MinHeight = 36,
                Padding = new Thickness(0, 3, 0, 3), CornerRadius = new CornerRadius(10)
            };
            var label = UiStrings.Current[name];
            AutomationProperties.SetName(button, label);
            AutomationProperties.SetAutomationId(button, $"PartyReaction{kind}");
            ToolTipService.SetToolTip(button, label);
            button.Click += (_, _) => _ = ReactAsync(kind);
            Grid.SetColumn(button, QuickReactions.Children.Count);
            QuickReactions.Children.Add(button);
        }
        session.ReactionReceived += ReceiveReaction;
    }

    private void ToggleReactions(object sender, RoutedEventArgs args) => UpdateReactions();

    private void UpdateReactions()
    {
        live = session.RealtimeConnected;
        bool enabled = ShowReactions.IsChecked == true;
        if (!enabled) ClearReactions();
        QuickReactions.Visibility = VisibleWhen(enabled && live && Active.ActualHeight >= 300);
    }

    private void RefreshSocialState()
    {
        // Local decoding and socket changes don't always produce a remote room event.
        if (session.Snapshot?.MemberId is Guid me &&
            (myReadiness != session.Readiness(me) || live != session.RealtimeConnected))
        {
            RenderPeople();
            RenderReadiness();
            UpdateReactions();
            StatusChanged?.Invoke();
        }
        while (visibleReactions.Count > 0 && visibleReactions[0].Expires <= Environment.TickCount64)
            RemoveReaction(0);
    }

    private async Task ReactAsync(PartyReaction kind)
    {
        if (detached || !session.RealtimeConnected || ShowReactions.IsChecked != true) return;
        // A transient reaction must not lock the playback or chat controls.
        try { await session.SendReactionAsync(kind); }
        catch (OperationCanceledException) { }
        catch (PartyException) { UpdateReactions(); }
    }

    private void ReceiveReaction(Guid member, PartyReaction kind)
    {
        if (detached || ShowReactions.IsChecked != true || ReactionLayer.Parent == null ||
            session.Snapshot is not { } state || state.Members.FirstOrDefault(m => m.Id == member) is not { } sender)
            return;
        var (_, symbol, key) = reactions.Single(r => r.Kind == kind);
        var name = state.MemberId == member ? UiStrings.Current[LabelKey.PartyYou] : sender.DisplayName;
        var label = new TextBlock
        {
            Text = name, Style = DesignMetrics.Style("FieldLabel"), MaxWidth = 154,
            MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        content.Children.Add(Emoji(symbol));
        content.Children.Add(label);
        var chip = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right, Background = Ink("ElevatedSurface"),
            BorderBrush = Ink("DividerBrush"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20), Padding = new Thickness(12, 6, 14, 6), Child = content
        };
        AutomationProperties.SetName(chip, $"{name} · {UiStrings.Current[key]}");
        AutomationProperties.SetLiveSetting(chip, AutomationLiveSetting.Polite);
        // Keep the display bounded and transient. A new reaction replaces the sender's previous one.
        int previous = visibleReactions.FindIndex(r => r.Member == member);
        if (previous >= 0) RemoveReaction(previous);
        int limit = session.IsCompanion || XamlRoot?.Size.Height < 480 ? 1 : 3;
        while (visibleReactions.Count >= limit) RemoveReaction(0);
        visibleReactions.Add((member, Environment.TickCount64 + 2800));
        ReactionLayer.Children.Add(chip);
        DesktopMotion.Reveal(chip, DesktopMotion.Normal, offsetY: 8);
    }

    private void RemoveReaction(int index)
    {
        ReactionLayer.Children.RemoveAt(index);
        visibleReactions.RemoveAt(index);
    }

    internal void ClearReactions()
    {
        visibleReactions.Clear();
        ReactionLayer.Children.Clear();
    }
}
