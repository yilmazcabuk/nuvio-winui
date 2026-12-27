using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Nuvio.Application.Accounts;
using Nuvio.Domain.Accounts;
using Nuvio.Application.Localization;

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
    private SignInServer? selection;
    private bool retryRestore;

    public string Server { get; private set; }
    public bool Remember { get; private set; }
    public string ServerLabel => selection?.IsLegacy == true ? $"Legacy · {Server}" : Server;
    public Visibility ShowServer => Server.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ShowRetry => retryRestore && Available ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ShowRegistration => selection?.SignupEnabled == false ? Visibility.Collapsed : Visibility.Visible;
    public bool CanSubmit => Available && selection?.PasswordEnabled != false;
    public bool CanForget { get; private set; }
    public string Heading => UiStrings.Current[registering ? LabelKey.ComposeAuthCreateAccount : LabelKey.ComposeAuthWelcomeBack];
    public string Subtitle => UiStrings.Current[registering ? LabelKey.ComposeAuthSignUpSubtitle : LabelKey.ComposeAuthSignInSubtitle];
    public string SubmitLabel => restoring ? "Restoring session…" :
        pending != null && !linking ? "Please wait…" :
        UiStrings.Current[registering ? LabelKey.ComposeAuthCreateAccount : LabelKey.ComposeAuthSignIn];
    public string Prompt => UiStrings.Current[registering ? LabelKey.ComposeAuthAlreadyHaveAccount : LabelKey.ComposeAuthDontHaveAccount];
    public string ToggleLabel => UiStrings.Current[registering ? LabelKey.ComposeAuthSignIn : LabelKey.ComposeAuthSignUp];
    public string LinkLabel => restoring || linking && code is null ? UiStrings.Current[LabelKey.ActionCancel] :
        linking ? $"Code  {code}     ·     {UiStrings.Current[LabelKey.ActionCancel]}" : UiStrings.Current[LabelKey.ComposeAuthLinkSignIn];
    public Visibility SigningUp => registering ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ShowLink => registering || selection?.LinkEnabled == false ? Visibility.Collapsed : Visibility.Visible;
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

    public async Task SelectServerAsync(string address, bool remember)
    {
        if (!Available) throw new AccountException("Finish the current sign-in first.");
        using var request = new CancellationTokenSource();
        pending = request;
        var done = finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Refresh();
        try
        {
            var choice = await accounts.SelectServerAsync(address, remember, CanForget, request.Token);
            selection = choice;
            Server = choice.Address;
            Remember = remember;
            CanForget = retryRestore = false;
            if (!choice.SignupEnabled) registering = false;
            Error = choice.PasswordEnabled ? "" : "Use Sign In with Link on this server.";
        }
        finally
        {
            pending = null;
            finished = null;
            Refresh();
            done.TrySetResult();
        }
    }

    public async Task ForgetAsync()
    {
        if (!CanForget || !Available) return;
        try
        {
            await accounts.ForgetAsync();
            CanForget = retryRestore = false;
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
            }), token, selection));
    }

    public Task SubmitAsync(string email, string password) =>
        AuthenticateAsync(false, token => accounts.LoginAsync(Server, email, password, registering, token, selection));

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
            if (result == null)
            {
                CanForget = retryRestore = false;
                return;
            }
            if (request.IsCancellationRequested) await entry.CloseAsync(result.Session);
            else authenticated(result.Session, result.Profiles);
        }
        catch (AccountException e)
        {
            CanForget |= restoring;
            retryRestore |= restoring;
            Error = e.Message;
        }
        catch (OperationCanceledException)
        {
            CanForget |= restoring;
            retryRestore |= restoring;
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
