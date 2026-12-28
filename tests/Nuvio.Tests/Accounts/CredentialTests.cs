using Nuvio.Application.Accounts;
using CredentialError = Nuvio.Application.Accounts.AccountService.CredentialError;

namespace Nuvio.Tests.Accounts;

public sealed class CredentialTests
{
    [Theory]
    [InlineData("", "", false, CredentialError.Email)]
    [InlineData("   ", "12345678", true, CredentialError.Email)]
    [InlineData("a@b.example", "", false, CredentialError.Password)]
    [InlineData("a@b.example", "123456", false, CredentialError.None)]
    [InlineData("a@b.example", "123456🌙", true, CredentialError.RegistrationLength)]
    [InlineData("a@b.example", "1234567🌙", true, CredentialError.None)]
    public void FirstInvalidFieldIsIdentifiedBeforeSelectingAServer(string email, string password, bool registering,
        CredentialError expected) =>
        Assert.Equal(expected, AccountService.ValidateCredentials(email, password, registering));

    [Fact]
    public void RegistrationUsesTheSameUnicodeLimitsAsTheAccountService()
    {
        var password = new string('x', 127) + "🌙";
        Assert.Equal(CredentialError.None, AccountService.ValidateCredentials("a@b.example", password, true));
        Assert.Equal(CredentialError.RegistrationLength, AccountService.ValidateCredentials("a@b.example", password + "x", true));
        Assert.Equal(CredentialError.None, AccountService.ValidateCredentials("a@b.example", password + "x", false));
    }
}
