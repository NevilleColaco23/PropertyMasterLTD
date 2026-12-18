using System.Security.Claims;

namespace PropertyMaster.Infrastructure.Authentication.ApiTokens;

/// <summary>The claim that marks a JWT as a read-only API token instead of a normal sign-in token.</summary>
public static class ApiTokenClaims
{
    public const string TokenUse = "token_use";
    public const string ReadOnlyApi = "api_read";

    public static bool IsApiToken(ClaimsPrincipal? user) =>
        user?.Claims.Any(c => c.Type == TokenUse && c.Value == ReadOnlyApi) == true;
}
