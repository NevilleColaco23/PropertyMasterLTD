using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.External.Model;

namespace PropertyMaster.Infrastructure.Authentication.External.Services;

public interface IExternalSignInService
{
    Task<(MySignInResult result, SignInData? data)> SignInExternal(ExternalAuthenticationProvider provider, string idToken);

    /// <summary>A new access token for an external login being refreshed. Null when the id is not an external one.</summary>
    SignInData? ResumeSession(string userId, string username);
}
