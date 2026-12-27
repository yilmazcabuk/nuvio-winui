using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Nuvio.Application.Accounts;
using Nuvio.Domain.Accounts;

namespace Nuvio.Desktop.Accounts;

internal sealed class SignInViewModel : ObservableObject
{
    private readonly AccountService accounts;
    private readonly Action<IAccountSession, IReadOnlyList<AccountProfile>> authenticated;
    private CancellationTokenSource? pending;
    private bool registering;
    private bool linking;
    private string? code;

    public string Server { get; set; }
    public string Heading => registering ? "Create Account" : "Welcome Back";
    public string Subtitle => registering ? "Sign up to sync your data across devices" : "Sign in to access your library and progress";
    public string SubmitLabel => pending != null && !linking ? "Please wait…" : registering ? "Create Account" : "Sign In";
    public string Prompt => registering ? "Already have an account?" : "Don't have an account?";
    public string ToggleLabel => registering ? "Sign In" : "Sign Up";
    public string LinkLabel => linking ? (code is null ? "Cancel" : $"Code  {code}     ·     Cancel") : "Sign In with Link";
    public Visibility SigningUp => registering ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ShowLink => registering ? Visibility.Collapsed : Visibility.Visible;
    public Visibility HasError => string.IsNullOrEmpty(Error) ? Visibility.Collapsed : Visibility.Visible;
    public string Error { get; private set; } = "";
    public bool Available => pending is null;
    public bool CanLink => Available || linking;
    public IRelayCommand Guest { get; }
    public IRelayCommand ToggleMode { get; }
    public IAsyncRelayCommand Link { get; }

    public SignInViewModel(AccountService accounts, string server, Action guest,
        Action<IAccountSession, IReadOnlyList<AccountProfile>> authenticated)
    {
        this.accounts = accounts;
        this.authenticated = authenticated;
        Server = server;
        Guest = new RelayCommand(guest, () => Available);
        ToggleMode = new RelayCommand(() =>
        {
            registering = !registering;
            Error = "";
            Refresh();
        }, () => Available);
        Link = new AsyncRelayCommand(LinkAsync, () => CanLink, AsyncRelayCommandOptions.AllowConcurrentExecutions);
    }

    public void Cancel() => pending?.Cancel();

    private Task LinkAsync()
    {
        if (linking)
        {
            Cancel();
            return Task.CompletedTask;
        }
        return AuthenticateAsync(true, token => accounts.LinkAsync(Server,
            new Progress<string>(value =>
            {
                if (pending?.Token != token) return;
                code = value;
                OnPropertyChanged(nameof(LinkLabel));
            }), token));
    }

    public Task SubmitAsync(string email, string password) =>
        AuthenticateAsync(false, token => accounts.LoginAsync(Server, email, password, registering, token));

    private async Task AuthenticateAsync(bool link, Func<CancellationToken, Task<IAccountSession>> signIn)
    {
        if (pending != null) return;
        using var request = new CancellationTokenSource();
        pending = request;
        linking = link;
        Error = "";
        Refresh();
        IAccountSession? session = null;
        try
        {
            session = await signIn(request.Token);
            var profiles = await accounts.ProfilesAsync(session, request.Token);
            request.Token.ThrowIfCancellationRequested();
            authenticated(session, profiles);
            session = null;
        }
        catch (AccountException e) { Error = e.Message; }
        catch (OperationCanceledException) { if (!request.IsCancellationRequested) Error = "The request timed out."; }
        catch (HttpRequestException) { Error = "Cannot connect. Check the server address in the top-left menu."; }
        finally
        {
            if (session != null)
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { await accounts.LogoutAsync(session, cleanup.Token); }
                catch (Exception e) when (e is AccountException or OperationCanceledException or HttpRequestException) { }
            }
            pending = null;
            linking = false;
            code = null;
            Refresh();
        }
    }

    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
        Guest.NotifyCanExecuteChanged();
        ToggleMode.NotifyCanExecuteChanged();
        Link.NotifyCanExecuteChanged();
    }
}
