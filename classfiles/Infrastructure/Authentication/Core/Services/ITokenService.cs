using PropertyMaster.Infrastructure.Authentication.Core.Model;

namespace PropertyMaster.Infrastructure.Authentication.Core.Services;

public interface ITokenService
{
    TokenModel CreateAuthenticationToken(string userId, string uniqueName, IEnumerable<(string claimType, string claimValue)>? customClaims = null);
}
