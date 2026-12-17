using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.External.Exceptions;
using PropertyMaster.Infrastructure.Authentication.External.Model;

namespace PropertyMaster.Infrastructure.Authentication.External.Services;

public class ExternalSignInService : IExternalSignInService
{
    private readonly IExternalAuthenticationVerifier _verifier;
    private readonly ITokenService _tokenService;

    public ExternalSignInService(IExternalAuthenticationVerifier verifier, ITokenService tokenService)
    {
        _verifier = verifier;
        _tokenService = tokenService;
    }

    public async Task<(MySignInResult result, SignInData? data)> SignInExternal(ExternalAuthenticationProvider provider, string idToken)
    {
        var (success, userData) = await _verifier.Verify(provider, idToken);

        if (!success)
        {
            return (MySignInResult.Failed, null);
        }

        if (string.IsNullOrWhiteSpace(userData!.Email) || string.IsNullOrWhiteSpace(userData.FullName))
        {
            var missingFields = new List<string>();
            if (string.IsNullOrWhiteSpace(userData.Email)) missingFields.Add(nameof(ExternalUserData.Email));
            if (string.IsNullOrWhiteSpace(userData.FullName)) missingFields.Add(nameof(ExternalUserData.FullName));

            throw new ExternalAuthenticationInfoException(
                missingFields: missingFields,
                receivedData: userData
            );
        }

        // Currently, in this sample app, we're not creating new local users for externally authenticated users.
        // Partically because that might involve privacy concerns.
        // TODO: Consider if user creation is needed, or if external logins should be registered in Identity tables.

        return (MySignInResult.Success, CreateSignInData(provider.ToString(), userData.Email, userData.FullName));
    }

    public SignInData? ResumeSession(string userId, string username)
    {
        var parts = userId.Split(':', 3);
        return parts is ["ext", var provider, var email] ? CreateSignInData(provider, email, username) : null;
    }

    private SignInData CreateSignInData(string provider, string email, string fullName)
    {
        var userId = $"ext:{provider}:{email}";

        return new SignInData()
        {
            ExternalAuthenticationProvider = provider,
            Username = fullName,
            Email = email,
            UserId = userId,
            Token = _tokenService.CreateAuthenticationToken(userId: userId, uniqueName: $"{fullName} ({provider})")
        };
    }
}
