using PropertyMaster.Infrastructure.Authentication.Core.Model;

namespace PropertyMaster.Infrastructure.Authentication.Core.Services;

public interface ITokenService
{
    TokenModel CreateAuthenticationToken(string userId, string uniqueName, IEnumerable<(string claimType, string claimValue)>? customClaims = null);

    /// <summary>
    /// A read-only API token: same signing key, issuer and audience as a sign-in token, but marked with
    /// token_use=api_read and a jti that is checked against the stored record (so it can be revoked).
    /// </summary>
    TokenModel CreateApiToken(string userId, string uniqueName, string tokenId, DateTime expiresAt);
}
