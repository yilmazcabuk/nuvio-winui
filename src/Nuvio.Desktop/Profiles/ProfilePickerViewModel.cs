using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Accounts;
using Nuvio.Domain.Accounts;
using Windows.UI;

namespace Nuvio.Desktop.Profiles;

internal sealed class ProfileCard(AccountProfile profile)
{
    public AccountProfile Profile => profile;
    public string Name { get; } = string.IsNullOrWhiteSpace(profile.Name) ? $"Profile {profile.ProfileIndex}" : profile.Name.Trim();
    public string Initial => StringInfo.GetNextTextElement(Name).ToUpperInvariant();
    public string Label => profile.PinEnabled ? $"{Name}, PIN required" : Name;
    public string AutomationId => $"Profile{profile.ProfileIndex}";
    public Visibility LockVisible => profile.PinEnabled ? Visibility.Visible : Visibility.Collapsed;
    public SolidColorBrush Accent { get; } = new(Parse(profile.AvatarColorHex));
    public SolidColorBrush Fill { get; } = new(Parse(profile.AvatarColorHex, 38));
    public SolidColorBrush Outline { get; } = new(Parse(profile.AvatarColorHex, 102));

    private static Color Parse(string hex, byte alpha = 255)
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
    private readonly Action<AccountProfile, IReadOnlyList<LibraryTitle>> selected;
    private readonly ProfileCard[] cards;
    private CancellationTokenSource? pending;
    private int columns;

    public ProfileCard[][] Rows { get; private set; } = [];
    public ProfileCard? Locked { get; private set; }
    public string Heading => Locked == null ? "Who's Watching?" : $"Enter PIN for {Locked.Name}";
    public Visibility ShowProfiles => Locked == null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ShowPin => Locked == null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility HasError => Error.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Error { get; private set; } = "";
    public bool Available => pending == null;
    public Visibility Busy => Available ? Visibility.Collapsed : Visibility.Visible;
    public IRelayCommand SignOut { get; }
    public Color DefaultColor => cards.FirstOrDefault()?.Accent.Color ?? Color.FromArgb(255, 30, 136, 229);

    public ProfilePickerViewModel(AccountService accounts, IAccountSession session, IReadOnlyList<AccountProfile> profiles,
        Action<AccountProfile, IReadOnlyList<LibraryTitle>> selected, Action signOut)
    {
        this.accounts = accounts;
        this.session = session;
        this.selected = selected;
        cards = profiles.Select(p => new ProfileCard(p)).ToArray();
        if (cards.Length == 0) Error = "No profiles are available for this account.";
        SignOut = new RelayCommand(() => { Cancel(); signOut(); });
        Arrange(6);
    }

    public void Arrange(int count)
    {
        if (columns == count) return;
        columns = count;
        Rows = cards.Chunk(columns).ToArray();
        OnPropertyChanged(nameof(Rows));
    }

    public void Cancel()
    {
        pending?.Cancel();
        pending = null;
    }

    public void Back()
    {
        Cancel();
        Error = "";
        Locked = null;
        OnPropertyChanged(string.Empty);
    }

    public async Task SelectAsync(ProfileCard card, string? pin = null)
    {
        if (pending != null) return;
        Error = "";
        if (card.Profile.PinEnabled && pin == null)
        {
            Locked = card;
            OnPropertyChanged(string.Empty);
            return;
        }

        using var operation = new CancellationTokenSource();
        pending = operation;
        OnPropertyChanged(string.Empty);
        try
        {
            var library = await accounts.LibraryAsync(session, card.Profile, pin, operation.Token);
            if (!operation.IsCancellationRequested) selected(card.Profile, library);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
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
