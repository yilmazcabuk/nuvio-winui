using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Accounts;
using Nuvio.Domain.Accounts;
using Windows.System;
using Windows.UI;

namespace Nuvio.Desktop.Profiles;

public sealed partial class ProfilePicker : UserControl, IBackTarget
{
    private readonly ProfilePickerViewModel model;
    private ProfileEditor? editor;
    private readonly HashSet<string> revealedCards = [];

    public ProfilePicker(AccountService accounts, IAccountSession session, IReadOnlyList<AccountProfile> profiles,
        Action<AccountProfile, UnlockedProfile> selected, Action signOut,
        Action<IReadOnlyList<AccountProfile>>? profilesChanged = null)
    {
        model = new ProfilePickerViewModel(accounts, session, profiles, selected, signOut, profilesChanged);
        InitializeComponent();
        DataContext = model;
        model.PropertyChanged += (_, _) =>
        {
            UpdateBusyRing();
            BackChanged?.Invoke();
        };
        SetAccent(model.DefaultColor);
        Backdrop.PictureChanged += ready =>
        {
            if (ready) DesktopMotion.Reveal(Backdrop, DesktopMotion.Normal);
        };
        Loaded += (_, _) =>
        {
            DesktopMotion.EffectsChanged += UpdateBusyRing;
            UpdateBusyRing();
        };
        Unloaded += (_, _) =>
        {
            DesktopMotion.EffectsChanged -= UpdateBusyRing;
            BusyRing.IsActive = false;
        };
        Loaded += RevealHeading;
        Loaded += RestoreSelection;
    }

    private void UpdateBusyRing()
    {
        var active = IsLoaded && !model.Available && DesktopMotion.EffectsEnabled;
        BusyRing.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        BusyRing.IsActive = active;
    }

    private async void RevealHeading(object sender, RoutedEventArgs args)
    {
        Loaded -= RevealHeading;
        await LaunchMark.Revealing;
        if (!IsLoaded || model.Locked != null) return;
        DesktopMotion.Reveal(Wordmark, DesktopMotion.Normal, offsetY: 4);
        DesktopMotion.Reveal(Heading, DesktopMotion.Normal, offsetY: 4);
        DesktopMotion.Reveal(ManageButton, DesktopMotion.Normal);
    }

    private async void RevealCard(object sender, RoutedEventArgs args)
    {
        await LaunchMark.Revealing;
        // Resizing and resolving avatar URLs rebuild the rows. Stagger each profile only once.
        if (sender is not Button { IsLoaded: true, DataContext: ProfileCard card } button ||
            model.Locked != null || !revealedCards.Add(card.AutomationId)) return;
        var index = model.Rows.SelectMany(row => row).TakeWhile(item => item != card).Count();
        // Keep the button and its focus ring fixed. Let only the avatar and label settle.
        if (button.Content is StackPanel content && button.FocusState == FocusState.Unfocused)
            DesktopMotion.Reveal(content, DesktopMotion.Normal, offsetY: 6, delay: Math.Min(index, 4) * 24);
    }

    private async void RestoreSelection(object sender, RoutedEventArgs args)
    {
        Loaded -= RestoreSelection;
        if (model.TakeStartupCard() is { } startup) await SelectAsync(startup);
        if (IsLoaded) await model.LoadAvatarsAsync();
    }

    internal IReadOnlyList<ProfileAvatar> Avatars => model.Avatars;

    internal Task RefreshAfterRetirementAsync() => model.RefreshAfterRetirementAsync();

    public void Cancel()
    {
        model.Cancel();
        editor?.Hide();
        Pin.Password = "";
    }

    private void Resize(object sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width;
        var compact = width < 768;
        VisualStateManager.GoToState(this, compact ? "CompactPicker" : "WidePicker", false);
        model.Arrange(Math.Clamp((int)((width - 16) / 170), 1, compact ? 2 : 6));
    }

    private void ShowBackdrop(string? url, string? server)
    {
        if (Backdrop.SourcePath == url && Backdrop.BuiltInServer == server) return;
        Backdrop.SourcePath = null;
        Backdrop.BuiltInServer = server;
        Backdrop.SourcePath = url;
    }

    private void SetAccent(Color color, AccountProfile? profile = null)
    {
        ShowBackdrop(model.BackgroundFor(profile), profile is { ProfileBackgroundUrl: null } ? model.Server : null);
        Accent.Color = Color.FromArgb(84, color.R, color.G, color.B);
        Highlight.Color = Color.FromArgb(42, color.R, color.G, color.B);
        AccentEdge.Color = HighlightEdge.Color = Color.FromArgb(0, color.R, color.G, color.B);
    }

    private void Preview(object sender)
    {
        if (sender is Button { DataContext: ProfileCard { Profile: not null } card }) SetAccent(card.Accent.Color, card.Profile);
    }

    private void Hover(object sender, PointerRoutedEventArgs args) => Preview(sender);
    private void Leave(object sender, PointerRoutedEventArgs args) => SetAccent(model.DefaultColor);
    private void FocusCard(object sender, RoutedEventArgs args) => Preview(sender);
    private void BlurCard(object sender, RoutedEventArgs args) => SetAccent(model.DefaultColor);

    private async void ChooseProfile(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ProfileCard card }) return;
        if (model.Managing)
        {
            if (editor != null || !model.Available) return;
            var dialog = editor = new ProfileEditor(card.Profile, model) { XamlRoot = XamlRoot };
            using var loading = new CancellationTokenSource();
            if (card.Profile != null)
            {
                dialog.PreviewBackground += ShowBackdrop;
                dialog.Loaded += async (_, _) =>
                {
                    var items = await model.LoadBackgroundsAsync(loading.Token);
                    if (!loading.IsCancellationRequested && dialog.IsLoaded) dialog.SetBackgrounds(items);
                };
            }
            try
            {
                await dialog.ShowDismissibleAsync();
            }
            finally
            {
                loading.Cancel();
                dialog.ClearPins();
                editor = null;
                SetAccent(model.DefaultColor);
            }
            return;
        }
        await SelectAsync(card);
    }

    private async Task SelectAsync(ProfileCard card)
    {
        await model.SelectAsync(card);
        if (IsLoaded && model.Locked != null)
        {
            SetAccent(card.Accent.Color, card.Profile);
            DesktopMotion.Reveal(PinForm);
            AutomationProperties.SetHelpText(Pin, "");
            Pin.Focus(FocusState.Programmatic);
        }
    }

    private async void Manage(object sender, RoutedEventArgs args)
    {
        model.ToggleManagement();
        if (model.Managing) await model.LoadAvatarsAsync(editing: true);
    }

    private async void Refresh(object sender, RoutedEventArgs args) => await model.RefreshAsync();

    private async Task SubmitPinAsync()
    {
        if (model.Locked is not { } card || !model.Available) return;
        var value = Pin.Password;
        Pin.Password = "";
        await model.SelectAsync(card, value);
        if (IsLoaded && model.Locked != null && model.Available)
        {
            AutomationProperties.SetHelpText(Pin, model.Error);
            Pin.Focus(FocusState.Keyboard);
            if (model.Error.Length > 0) FormFeedback.Announce(PinError);
        }
        else if (IsLoaded && model.Locked == null) SetAccent(model.DefaultColor);
    }

    private async void Unlock(object sender, RoutedEventArgs args) => await SubmitPinAsync();

    private async void PinKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter) return;
        args.Handled = true;
        if (!args.KeyStatus.WasKeyDown) await SubmitPinAsync();
    }

    internal event Action? BackChanged;
    public bool CanGoBack => model.Locked != null || model.Managing && model.Available;

    public void GoBack()
    {
        if (editor != null || !CanGoBack) return;
        if (model.Managing)
        {
            model.ToggleManagement();
            ManageButton.Focus(FocusState.Programmatic);
            return;
        }
        var profile = model.Locked?.Profile;
        Pin.Password = "";
        model.Back();
        SetAccent(model.DefaultColor);
        if (profile == null) return;
        Choices.UpdateLayout();
        RestoreCardFocus(Choices, profile.ProfileIndex);
    }

    // Resizing while the PIN form is open can recreate the profile buttons.
    private static bool RestoreCardFocus(DependencyObject parent, int profileIndex)
    {
        if (parent is Button { DataContext: ProfileCard card } button)
            return card.Profile?.ProfileIndex == profileIndex && button.Focus(FocusState.Programmatic);
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (RestoreCardFocus(VisualTreeHelper.GetChild(parent, i), profileIndex)) return true;
        return false;
    }

    private void HandleKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Escape || !CanGoBack || editor != null) return;
        args.Handled = true;
        GoBack();
    }
}
