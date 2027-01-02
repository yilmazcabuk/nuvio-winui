using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Accounts;
using Nuvio.Application.Localization;
using Nuvio.Domain.Accounts;

namespace Nuvio.Desktop.Profiles;

public sealed partial class ProfileEditor : ContentDialog
{
    private enum Operation { Identity, SetPin, ClearPin, Delete }
    private sealed record Choice(string Name, Operation Kind)
    {
        public override string ToString() => Name;
    }
    private sealed record Picture(string Name, string? Url, ProfileAvatar? Avatar = null, bool Initials = false,
        string? BuiltInServer = null)
    {
        public override string ToString() => Name;
    }
    private sealed record Tint(string Name, string Hex)
    {
        public SolidColorBrush Brush { get; } = new(ProfileCard.Parse(Hex));
        public override string ToString() => Name;
    }
    private sealed record BackdropChoice(string Name, string? Url, ProfileBackground? Image = null, bool Reset = false,
        string? BuiltInServer = null)
    {
        public override string ToString() => Name;
    }

    private readonly AccountProfile? profile;
    private readonly ProfilePickerViewModel model;
    private readonly string server;
    private Operation Action => (ActionPicker.SelectedItem as Choice)?.Kind ?? Operation.Identity;
    internal event Action<string?, string?>? PreviewBackground;

    internal ProfileEditor(AccountProfile? profile, ProfilePickerViewModel model)
    {
        this.profile = profile;
        this.model = model;
        server = model.Server;
        var avatars = model.Avatars;
        InitializeComponent();
        if (UiStrings.Current.IsRightToLeft) FlowDirection = FlowDirection.RightToLeft;
        Title = profile == null ? UiStrings.Current[LabelKey.ComposeProfileAddProfile] :
            $"{UiStrings.Current[LabelKey.ProfileEditEditTitle]} · {profile.Name}";
        PrimaryButtonText = profile == null ? UiStrings.Current[LabelKey.ProfileCreateProfile] : UiStrings.Current[LabelKey.CollectionsEditorSaveChanges];
        ProfileName.Text = profile?.Name ?? "";
        CurrentPin.Visibility = Visible(profile?.PinEnabled == true);
        Backgrounds.Visibility = Visible(profile != null);
        var actions = new List<Choice> { new(UiStrings.Current[LabelKey.ProfileEditEditTitle], Operation.Identity) };
        if (profile != null)
        {
            DeleteWarning.Text = UiStrings.Current.Format(LabelKey.ProfileDeleteConfirmMessage, profile.Name);
            AutomationProperties.SetHelpText(ConfirmDelete, DeleteWarning.Text);
            actions.Add(new(profile.PinEnabled ? UiStrings.Current[LabelKey.WindowsChangePin] : UiStrings.Current[LabelKey.ProfileSetPinLock], Operation.SetPin));
            if (profile.PinEnabled) actions.Add(new(UiStrings.Current[LabelKey.ProfileRemovePinLock], Operation.ClearPin));
            if (profile.CanDelete()) actions.Add(new(UiStrings.Current[LabelKey.ProfileDeleteTitle], Operation.Delete));
        }
        ActionPicker.ItemsSource = actions;
        ActionPicker.Visibility = Visible(profile != null);
        ActionPicker.SelectedIndex = 0;

        var pictures = new List<Picture>();
        if (profile != null && (profile.AvatarId != null || profile.AvatarUrl != null))
            pictures.Add(new("Keep current avatar", profile.AvatarUrl ?? avatars.FirstOrDefault(a => a.Id == profile.AvatarId)?.Url,
                BuiltInServer: profile.AvatarUrl == null ? server : null));
        pictures.Add(new("Initials", null, Initials: true));
        pictures.AddRange(avatars.Select(a => new Picture(a.Name, a.Url, a, BuiltInServer: server)));
        Avatars.ItemsSource = pictures;
        Avatars.SelectedIndex = 0;

        var colors = new List<Tint>
        {
            new("Blue", "#1E88E5"), new("Teal", "#26A69A"), new(UiStrings.Current[LabelKey.WindowsGreen], "#66BB6A"),
            new(UiStrings.Current[LabelKey.ThemeAmber], "#FFB300"), new("Coral", "#EF5350"),
            new(UiStrings.Current[LabelKey.ThemeViolet], "#AB70ED"), new("Pink", "#EC407A")
        };
        var selected = colors.FindIndex(c => c.Hex.Equals(profile?.AvatarColorHex, StringComparison.OrdinalIgnoreCase));
        if (selected < 0 && profile != null && new ProfileIdentity("", profile.AvatarColorHex).HasValidColor)
            colors.Insert(0, new Tint("Current color", profile.AvatarColorHex));
        Colors.ItemsSource = colors;
        Colors.SelectedIndex = Math.Max(selected, 0);
    }

    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    internal void SetBackgrounds(IReadOnlyList<ProfileBackground> catalog)
    {
        if (profile == null) return;
        var custom = profile.ProfileBackgroundUrl?.Trim();
        var builtIn = profile.ProfileBackgroundId;
        var hasSelection = !string.IsNullOrEmpty(custom) || !string.IsNullOrEmpty(builtIn);
        var choices = new List<BackdropChoice> { new(UiStrings.Current[LabelKey.ProfileBackgroundNormal], null, Reset: hasSelection) };
        var selected = 0;
        if (hasSelection)
        {
            if (!string.IsNullOrEmpty(custom)) choices.Add(new(UiStrings.Current[LabelKey.ProfileBackgroundCustom], custom));
            else
            {
                var current = catalog.FirstOrDefault(item => item.Id == builtIn);
                choices.Add(new(current?.Name ?? "Current background", current?.Url, BuiltInServer: server));
            }
            selected = 1;
        }
        foreach (var item in catalog)
        {
            if (string.IsNullOrEmpty(custom) && builtIn == item.Id) continue;
            choices.Add(new(item.Name, item.Url, item, BuiltInServer: server));
        }
        Backgrounds.ItemsSource = choices;
        Backgrounds.SelectedIndex = selected;
        Backgrounds.IsEnabled = choices.Count > 1;
    }

    private void BackgroundChanged(object sender, SelectionChangedEventArgs args)
    {
        var item = Backgrounds.SelectedItem as BackdropChoice;
        PreviewBackground?.Invoke(item?.Url, item?.BuiltInServer);
    }

    private void ActionChanged(object sender, SelectionChangedEventArgs args)
    {
        IdentityPanel.Visibility = Visible(Action == Operation.Identity);
        DeletePanel.Visibility = Visible(Action == Operation.Delete);
        PinPanel.Visibility = Visible(Action == Operation.SetPin);
        if (IsLoaded)
        {
            foreach (var panel in new[] { IdentityPanel, DeletePanel, PinPanel })
                if (panel.Visibility == Visibility.Visible) DesktopMotion.Reveal(panel);
        }
        ConfirmDelete.IsChecked = false;
        Error.Visibility = Visibility.Collapsed;
        ClearPins();
        PrimaryButtonText = Action switch
        {
            Operation.Delete => UiStrings.Current[LabelKey.ProfileDeleteTitle],
            Operation.ClearPin => UiStrings.Current[LabelKey.ProfileRemovePinLock],
            Operation.SetPin => UiStrings.Current[LabelKey.WindowsSavePin],
            _ => profile == null ? UiStrings.Current[LabelKey.ProfileCreateProfile] : UiStrings.Current[LabelKey.CollectionsEditorSaveChanges]
        };
    }

    private ProfileIdentity Identity()
    {
        var picture = (Picture)Avatars.SelectedItem;
        var backdrop = Backgrounds.SelectedItem as BackdropChoice;
        return new(ProfileName.Text, ((Tint)Colors.SelectedItem).Hex, picture.Avatar, picture.Initials,
            backdrop?.Image, backdrop?.Reset == true);
    }

    private async void Validate(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var (field, message) = Action switch
        {
            Operation.Identity when Avatars.SelectedItem == null => ((Control)Avatars, UiStrings.Current[LabelKey.ProfileChooseAvatar]),
            Operation.Identity when Colors.SelectedItem == null => (Colors, (string)Colors.Header),
            Operation.Identity when !Identity().HasValidName => (ProfileName, UiStrings.Current[LabelKey.WindowsProfileNameLimit]),
            Operation.Delete when ConfirmDelete.IsChecked != true => (ConfirmDelete, DeleteWarning.Text),
            _ when profile?.PinEnabled == true && !AccountProfile.IsPin(CurrentPin.Password) =>
                (CurrentPin, UiStrings.Current[LabelKey.ProfileEnterCurrentPin]),
            Operation.SetPin when !AccountProfile.IsPin(NewPin.Password) => (NewPin, UiStrings.Current[LabelKey.WindowsFourDigitPin]),
            Operation.SetPin when NewPin.Password != ConfirmPin.Password => (ConfirmPin, UiStrings.Current[LabelKey.WindowsPinMismatch]),
            _ => (null, "")
        };
        if (field != null)
        {
            args.Cancel = true;
            ShowError(field, message);
            return;
        }

        var deferral = args.GetDeferral();
        Error.Visibility = Visibility.Collapsed;
        DesktopMotion.EffectsChanged += RefreshSaving;
        RefreshSaving();
        Fields.IsHitTestVisible = false;
        try { await ApplyAsync(); }
        catch (AccountException rejected) when (rejected.PinRejected)
        {
            args.Cancel = true;
            ShowError(CurrentPin, rejected.Message);
        }
        finally
        {
            DesktopMotion.EffectsChanged -= RefreshSaving;
            Fields.IsHitTestVisible = true;
            Saving.IsIndeterminate = false;
            Saving.Visibility = SaveStatus.Visibility = Visibility.Collapsed;
            deferral.Complete();
        }
        if (args.Cancel && IsLoaded) CurrentPin.Focus(FocusState.Keyboard);
    }

    private void RefreshSaving()
    {
        var animate = DesktopMotion.EffectsEnabled;
        Saving.IsIndeterminate = animate;
        Saving.Visibility = Visible(animate);
        SaveStatus.Visibility = Visible(!animate);
    }

    private void ShowError(Control field, string message)
    {
        Error.Text = message;
        Error.Visibility = Visibility.Visible;
        AutomationProperties.SetHelpText(field, message);
        field.Focus(FocusState.Keyboard);
        DesktopMotion.Reveal(Error);
        Error.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
        FormFeedback.Announce(Error);
    }

    private Task ApplyAsync()
    {
        var current = CurrentPin.Password;
        var next = NewPin.Password;
        ClearPins();
        return Action switch
        {
            Operation.Delete when ConfirmDelete.IsChecked == true => model.DeleteAsync(profile!, current),
            Operation.SetPin => model.ChangePinAsync(profile!, current, next),
            Operation.ClearPin => model.ChangePinAsync(profile!, current, null),
            Operation.Identity => model.EditAsync(profile, Identity(), current),
            _ => Task.CompletedTask
        };
    }

    internal void ClearPins() => CurrentPin.Password = NewPin.Password = ConfirmPin.Password = "";
}
