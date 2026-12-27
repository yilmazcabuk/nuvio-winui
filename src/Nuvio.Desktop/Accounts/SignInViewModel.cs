using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Nuvio.Application.Accounts;
using Nuvio.Domain.Accounts;

namespace Nuvio.Desktop.Accounts;

internal sealed class SignInViewModel : ObservableObject
{
    private readonly AccountService accounts;
    private readonly AccountEntry entry;
    private readonly Action<IAccountSession, IReadOnlyList<AccountProfile>> authenticated;
    private CancellationTokenSource? pending;
    private bool registering;
    private bool linking;
    private bool restoring;
    private TaskCompletionSource? finished;
    private string? code;

    public string Server { get; set; }
    public bool Remember { get; set; }
    public bool CanForget { get; private set; }
    public string Heading => registering ? "Create Account" : "Welcome Back";
    public string Subtitle => registering ? "Sign up to sync your data across devices" : "Sign in to access your library and progress";
    public string SubmitLabel => restoring ? "Restoring session…" :
        pending != null && !linking ? "Please wait…" : registering ? "Create Account" : "Sign In";
    public string Prompt => registering ? "Already have an account?" : "Don't have an account?";
    public string ToggleLabel => registering ? "Sign In" : "Sign Up";
    public string LinkLabel => restoring ? "Cancel" :
        linking ? (code is null ? "Cancel" : $"Code  {code}     ·     Cancel") : "Sign In with Link";
    public Visibility SigningUp => registering ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ShowLink => registering ? Visibility.Collapsed : Visibility.Visible;
    public Visibility HasError => string.IsNullOrEmpty(Error) ? Visibility.Collapsed : Visibility.Visible;
    public string Error { get; private set; } = "";
    public bool Available => pending is null;
    public bool CanLink => Available || linking || restoring;
    public IRelayCommand Guest { get; }
    public IRelayCommand ToggleMode { get; }
    public IAsyncRelayCommand Link { get; }

    public SignInViewModel(AccountService accounts, string server, Action guest,
        Action<IAccountSession, IReadOnlyList<AccountProfile>> authenticated, string warning = "")
    {
        this.accounts = accounts;
        entry = new AccountEntry(accounts);
        this.authenticated = authenticated;
        Error = warning;
        CanForget = warning.Length > 0;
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

    public Task StopAsync()
    {
        pending?.Cancel();
        return finished?.Task ?? Task.CompletedTask;
    }

    public Task RestoreAsync() => AuthenticateAsync(false, null);

    public async Task ForgetAsync()
    {
        if (!CanForget || !Available) return;
        try
        {
            await accounts.ForgetAsync();
            CanForget = false;
            Remember = false;
            Error = "";
        }
        catch (AccountException e) { Error = e.Message; }
        Refresh();
    }

    private Task LinkAsync()
    {
        if (linking || restoring)
        {
            pending?.Cancel();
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

    private async Task AuthenticateAsync(bool link, Func<CancellationToken, Task<IAccountSession>>? signIn)
    {
        if (pending != null) return;
        using var request = new CancellationTokenSource();
        pending = request;
        var done = finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        restoring = signIn == null;
        linking = link;
        Error = "";
        Refresh();
        try
        {
            var result = signIn == null
                ? await entry.RestoreAsync(request.Token)
                : await entry.SignInAsync(signIn, Remember, request.Token);
            if (result == null) return;
            if (request.IsCancellationRequested) await entry.CloseAsync(result.Session);
            else authenticated(result.Session, result.Profiles);
        }
        catch (AccountException e)
        {
            CanForget |= restoring;
            Error = e.Message;
        }
        catch (OperationCanceledException)
        {
            CanForget |= restoring;
            if (!request.IsCancellationRequested) Error = "The request timed out.";
        }
        finally
        {
            pending = null;
            finished = null;
            restoring = false;
            linking = false;
            code = null;
            Refresh();
            done.TrySetResult();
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
