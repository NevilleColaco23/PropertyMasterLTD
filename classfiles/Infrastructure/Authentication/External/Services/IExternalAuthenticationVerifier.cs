using PropertyMaster.Infrastructure.Authentication.External.Model;
using System.Diagnostics.CodeAnalysis;

namespace PropertyMaster.Infrastructure.Authentication.External.Services;

public interface IExternalAuthenticationVerifier
{
    Task<(bool success, ExternalUserData? userData)> Verify(ExternalAuthenticationProvider provider, string idToken);
}
