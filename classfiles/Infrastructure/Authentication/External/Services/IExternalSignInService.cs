using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.External.Model;

namespace PropertyMaster.Infrastructure.Authentication.External.Services;

public interface IExternalSignInService
{
    Task<(MySignInResult result, SignInData? data)> SignInExternal(ExternalAuthenticationProvider provider, string idToken);
}
