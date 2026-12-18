using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace PropertyMaster.Infrastructure.Authentication.ApiTokens;

public static class ApiTokenValidation
{
    /// <summary>
    /// Why a presented token must be refused, or null when it may go on. Only read-only API tokens are checked here:
    /// a valid signature is not enough, the stored record must still be active (known, the user's own, not revoked,
    /// not expired). That is what makes revoking a token take effect on its very next request.
    /// </summary>
    public static async Task<string?> RejectionAsync(ClaimsPrincipal? principal, IApiTokenService tokens)
    {
        if (!ApiTokenClaims.IsApiToken(principal)) return null;

        var tokenId = principal!.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
        var userId = principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;

        return !string.IsNullOrEmpty(tokenId) && !string.IsNullOrEmpty(userId) && await tokens.IsActiveAsync(tokenId, userId)
            ? null
            : "This API token was revoked or is not valid.";
    }
}
