using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Accounts;
using Nuvio.Domain.Accounts;
using Windows.System;
using Windows.UI;

namespace Nuvio.Desktop.Profiles;

public sealed partial class ProfilePicker : UserControl
{
    private readonly ProfilePickerViewModel model;

    public ProfilePicker(AccountService accounts, IAccountSession session, IReadOnlyList<AccountProfile> profiles,
        Action<AccountProfile, IReadOnlyList<LibraryTitle>> selected, Action signOut)
    {
        model = new ProfilePickerViewModel(accounts, session, profiles, selected, signOut);
        InitializeComponent();
        DataContext = model;
        SetAccent(model.DefaultColor);
    }

    public void Cancel()
    {
        model.Cancel();
        Pin.Password = "";
    }

    private void Resize(object sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width;
        var compact = width < 768;
        Wordmark.Height = compact ? 34 : 42;
        model.Arrange(Math.Clamp((int)((width - 16) / 170), 1, compact ? 2 : 6));
    }

    private void SetAccent(Color color)
    {
        Accent.Color = Color.FromArgb(84, color.R, color.G, color.B);
        Highlight.Color = Color.FromArgb(42, color.R, color.G, color.B);
        AccentEdge.Color = HighlightEdge.Color = Color.FromArgb(0, color.R, color.G, color.B);
    }

    private void Preview(object sender)
    {
        if (sender is Button { DataContext: ProfileCard card }) SetAccent(card.Accent.Color);
    }

    private void Hover(object sender, PointerRoutedEventArgs args) => Preview(sender);
    private void Leave(object sender, PointerRoutedEventArgs args) => SetAccent(model.DefaultColor);
    private void FocusCard(object sender, RoutedEventArgs args) => Preview(sender);
    private void BlurCard(object sender, RoutedEventArgs args) => SetAccent(model.DefaultColor);

    private async void ChooseProfile(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ProfileCard card }) return;
        await model.SelectAsync(card);
        if (model.Locked != null)
        {
            SetAccent(card.Accent.Color);
            Pin.Focus(FocusState.Programmatic);
        }
    }

    private async Task SubmitPinAsync()
    {
        if (model.Locked is not { } card || !model.Available) return;
        var value = Pin.Password;
        Pin.Password = "";
        await model.SelectAsync(card, value);
        if (IsLoaded && model.Locked != null && model.Available) Pin.Focus(FocusState.Programmatic);
    }

    private async void Unlock(object sender, RoutedEventArgs args) => await SubmitPinAsync();

    private async void PinKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter) return;
        args.Handled = true;
        await SubmitPinAsync();
    }

    private void Back(object sender, RoutedEventArgs args)
    {
        Pin.Password = "";
        model.Back();
        SetAccent(model.DefaultColor);
    }

    private void HandleKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Escape || model.Locked == null) return;
        args.Handled = true;
        Back(sender, args);
    }
}
