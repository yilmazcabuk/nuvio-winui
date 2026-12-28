using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Accounts;
using Nuvio.Application.Localization;
using Nuvio.Domain.Accounts;
using Windows.UI;

namespace Nuvio.Desktop.Profiles;

internal sealed class ProfileCard(AccountProfile? profile, bool managing, IReadOnlyList<ProfileAvatar> avatars, string server)
{
    public AccountProfile? Profile => profile;
    public string Name { get; } = profile == null ? UiStrings.Current[LabelKey.ComposeProfileAddProfile] :
        string.IsNullOrWhiteSpace(profile.Name) ? UiStrings.Current.Format(LabelKey.ProfileLabelNumber, profile.ProfileIndex) : profile.Name.Trim();
    public string Initial => profile == null ? "" : StringInfo.GetNextTextElement(Name).ToUpperInvariant();
    public string? Image { get; } = profile?.AvatarUrl ?? avatars.FirstOrDefault(a => a.Id == profile?.AvatarId)?.Url;
    public string? BuiltInServer => profile?.AvatarUrl == null && Image != null ? server : null;
    public string Label => managing && profile != null
        ? $"{UiStrings.Current[LabelKey.ProfileEditEditTitle]} · {Name}"
        : profile?.PinEnabled == true ? UiStrings.Current.Format(LabelKey.PinEnterFor, Name) : Name;
    public string AutomationId => profile == null ? "AddProfile" : $"Profile{profile.ProfileIndex}";
    public Visibility LockVisible => !managing && profile?.PinEnabled == true ? Visibility.Visible : Visibility.Collapsed;
    public Visibility Editing => managing && profile != null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility Adding => profile == null ? Visibility.Visible : Visibility.Collapsed;
    public SolidColorBrush Accent { get; } = new(Parse(profile?.AvatarColorHex ?? "969CA3"));
    public SolidColorBrush? LabelForeground => profile == null ? Accent : null;
    public SolidColorBrush Fill { get; } = new(profile == null ? Parse("222222", 128) : Parse(profile.AvatarColorHex, 38));
    public SolidColorBrush Outline { get; } = new(profile == null ? Parse("969CA3", 51) : Parse(profile.AvatarColorHex, 102));

    internal static Color Parse(string hex, byte alpha = 255)
    {
        var rgb = hex.TrimStart('#');
        if (rgb.Length != 6 || !uint.TryParse(rgb, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            value = 0x1E88E5;
        return Color.FromArgb(alpha, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }
}

internal sealed class ProfilePickerViewModel : ObservableObject
{
    private readonly AccountService accounts;
    private readonly IAccountSession session;
    private readonly Action<AccountProfile, UnlockedProfile> selected;
    private readonly Action<IReadOnlyList<AccountProfile>>? profilesChanged;
    private IReadOnlyList<AccountProfile> profiles;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? pending;
    private int columns;

    public ProfileCard[][] Rows { get; private set; } = [];
    public ProfileCard? Locked { get; private set; }
    public bool Managing { get; private set; }
    public string Server => session.Server;
    public string ManageLabel => UiStrings.Current[Managing ? LabelKey.ActionDone : LabelKey.ProfileManageProfiles];
    public string Heading => Locked == null ? UiStrings.Current[LabelKey.ProfileWhoIsWatching] :
        UiStrings.Current.Format(LabelKey.PinEnterFor, Locked.Name);
    public string BusyLabel => Managing ? "Updating profiles…" : "Opening your profile…";
    public IReadOnlyList<ProfileAvatar> Avatars { get; private set; } = [];
    private IReadOnlyList<ProfileBackground>? backgrounds;
    public Visibility RetryVisible { get; private set; } = Visibility.Collapsed;
    public Visibility ShowProfiles => Locked == null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ManageVisible => session.IsLegacy ? Visibility.Collapsed : ShowProfiles;
    public Visibility LegacyVisible => session.IsLegacy ? ShowProfiles : Visibility.Collapsed;
    public Visibility RememberVisible => session.IsRemembered && !Managing ? ShowProfiles : Visibility.Collapsed;
    public bool RememberProfile { get; set; }
    public Visibility ShowPin => Locked == null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility HasError => Error.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Error { get; private set; } = "";
    public bool Available => pending == null;
    public Visibility Busy => Available ? Visibility.Collapsed : Visibility.Visible;
    public IRelayCommand SignOut { get; }
    public Color DefaultColor => Rows.FirstOrDefault()?.FirstOrDefault()?.Accent.Color ?? Color.FromArgb(255, 30, 136, 229);

    public ProfilePickerViewModel(AccountService accounts, IAccountSession session, IReadOnlyList<AccountProfile> profiles,
        Action<AccountProfile, UnlockedProfile> selected, Action signOut, Action<IReadOnlyList<AccountProfile>>? profilesChanged)
    {
        this.accounts = accounts;
        this.session = session;
        this.selected = selected;
        this.profiles = profiles;
        this.profilesChanged = profilesChanged;
        RememberProfile = AccountService.RemembersProfile(session);
        Managing = !session.IsLegacy && profiles.Count == 0;
        SignOut = new RelayCommand(() => { Cancel(); signOut(); });
        Arrange(6);
    }

    public ProfileCard? TakeStartupCard()
    {
        if (lifetime.IsCancellationRequested || AccountService.TakeStartupProfile(session) is not { } startup)
            return null;
        return Rows.SelectMany(row => row).SingleOrDefault(card => ReferenceEquals(card.Profile, startup));
    }

    public void Arrange(int count)
    {
        if (columns == count) return;
        columns = count;
        Rebuild();
    }

    private void Rebuild()
    {
        var cards = profiles.Select(p => new ProfileCard(p, Managing, Avatars, Server)).ToList();
        if (Managing && AccountProfile.AvailableSlot(profiles) != null && RetryVisible == Visibility.Collapsed)
            cards.Add(new ProfileCard(null, true, [], Server));
        Rows = cards.Chunk(columns).ToArray();
        OnPropertyChanged(nameof(Rows));
    }

    public async Task LoadAvatarsAsync(bool editing = false)
    {
        if (session.IsLegacy) return;
        if (Avatars.Count > 0 || !editing && profiles.All(p => p.AvatarId == null || p.AvatarUrl != null)) return;
        try
        {
            var loaded = await accounts.AvatarsAsync(session, lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            Avatars = loaded;
            Rebuild();
        }
        catch (AccountException) { /* Initials remain available while the catalog is offline. */ }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }

    public async Task<IReadOnlyList<ProfileBackground>> LoadBackgroundsAsync(CancellationToken ct)
    {
        if (backgrounds != null) return backgrounds;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, ct);
        try { return backgrounds = await accounts.BackgroundsAsync(session, request.Token); }
        catch (AccountException) { return []; }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { return []; }
    }

    public string? BackgroundFor(AccountProfile? profile) => backgrounds == null || profile == null ? null :
        profile.ProfileBackgroundUrl ?? backgrounds.FirstOrDefault(b => b.Id == profile.ProfileBackgroundId)?.Url;

    public void ToggleManagement()
    {
        if (session.IsLegacy || !Available || Locked != null) return;
        Managing = !Managing;
        Rebuild();
        OnPropertyChanged(string.Empty);
    }

    public Task RefreshAsync() => UpdateAsync(null);

    public async Task RefreshAfterRetirementAsync()
    {
        profiles = [];
        Locked = null;
        Managing = false;
        Rebuild();
        await RefreshAsync();
        if (lifetime.IsCancellationRequested || RetryVisible == Visibility.Visible) return;
        Managing = profiles.Count == 0;
        Error = "This profile changed on the server. Choose a profile to continue.";
        Rebuild();
        OnPropertyChanged(string.Empty);
        await LoadAvatarsAsync();
    }

    public Task EditAsync(AccountProfile? profile, ProfileIdentity identity, string currentPin) =>
        UpdateAsync(ct => accounts.SaveProfileAsync(session, profile, identity, currentPin, ct));

    public Task ChangePinAsync(AccountProfile profile, string currentPin, string? newPin) =>
        UpdateAsync(ct => accounts.ChangeProfilePinAsync(session, profile, currentPin, newPin, ct));

    public Task DeleteAsync(AccountProfile profile, string currentPin) =>
        UpdateAsync(ct => accounts.DeleteProfileAsync(session, profile, currentPin, ct));

    private async Task UpdateAsync(Func<CancellationToken, Task>? change)
    {
        if (pending != null || lifetime.IsCancellationRequested) return;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        pending = operation;
        Error = "";
        OnPropertyChanged(string.Empty);
        try
        {
            if (change != null)
            {
                try { await change(operation.Token); }
                // A rejected PIN precedes any write. Let the open editor retry that field in place.
                catch (AccountException e) when (!e.PinRejected) { Error = e.Message; }
            }
            // A lost response may follow a committed change. Never reuse the old PIN policy.
            try
            {
                profiles = await accounts.ProfilesAsync(session, operation.Token);
                RetryVisible = Visibility.Collapsed;
            }
            catch (AccountException)
            {
                Error = "Could not confirm your profiles. Refresh before continuing.";
                profiles = [];
                RetryVisible = Visibility.Visible;
            }
            if (operation.IsCancellationRequested) return;
            profilesChanged?.Invoke(profiles);
            Rebuild();
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        finally
        {
            pending = null;
            OnPropertyChanged(string.Empty);
        }
    }

    public void Cancel()
    {
        lifetime.Cancel();
        pending?.Cancel();
        pending = null;
    }

    public void Back()
    {
        pending?.Cancel();
        pending = null;
        Error = "";
        Locked = null;
        OnPropertyChanged(string.Empty);
    }

    public async Task SelectAsync(ProfileCard card, string? pin = null)
    {
        if (pending != null || lifetime.IsCancellationRequested || card.Profile is not { } profile) return;
        Error = "";
        if (profile.PinEnabled && pin == null)
        {
            Locked = card;
            OnPropertyChanged(string.Empty);
            return;
        }
        if (profile.PinEnabled && !AccountProfile.IsPin(pin))
        {
            Error = UiStrings.Current[LabelKey.WindowsFourDigitPin];
            OnPropertyChanged(string.Empty);
            return;
        }

        using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        pending = operation;
        OnPropertyChanged(string.Empty);
        try
        {
            var access = await accounts.UnlockAsync(session, profile, pin, operation.Token, RememberProfile);
            if (!operation.IsCancellationRequested) selected(profile, access);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (AccountException error) when (error.ProfileRetired)
        {
            if (operation.IsCancellationRequested) return;
            pending = null;
            await RefreshAfterRetirementAsync();
        }
        catch (AccountException error) { if (!operation.IsCancellationRequested) Error = error.Message; }
        finally
        {
            if (ReferenceEquals(pending, operation))
            {
                pending = null;
                OnPropertyChanged(string.Empty);
            }
        }
    }
}
