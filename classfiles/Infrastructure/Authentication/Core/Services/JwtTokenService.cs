using Microsoft.IdentityModel.Tokens;
using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.Settings;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace PropertyMaster.Infrastructure.Authentication.Core.Services;

public class JwtTokenService : ITokenService
{
    private readonly AuthenticationSettings _authSettings;

    private readonly TokenLifetimeSettings _lifetimes;

    public JwtTokenService(AuthenticationSettings authSettings, TokenLifetimeSettings lifetimes)
    {
        _authSettings = authSettings;
        _lifetimes = lifetimes;
    }

    public TokenModel CreateAuthenticationToken(string userId, string uniqueName,
        IEnumerable<(string claimType, string claimValue)>? customClaims = null)
    {
        return Create(userId, uniqueName, DateTime.UtcNow.AddMinutes(_lifetimes.AccessTokenMinutes), customClaims);
    }

    public TokenModel CreateApiToken(string userId, string uniqueName, string tokenId, DateTime expiresAt)
        => Create(userId, uniqueName, expiresAt, new[]
        {
            (JwtRegisteredClaimNames.Jti, tokenId),
            (ApiTokens.ApiTokenClaims.TokenUse, ApiTokens.ApiTokenClaims.ReadOnlyApi)
        });

    private TokenModel Create(string userId, string uniqueName, DateTime expiration,
        IEnumerable<(string claimType, string claimValue)>? customClaims)
    {
        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(new Claim[]
            {
                new Claim(JwtRegisteredClaimNames.Iss, _authSettings.JwtIssuer),
                new Claim(JwtRegisteredClaimNames.Aud, _authSettings.JwtAudience),
                new Claim(JwtRegisteredClaimNames.Sub, userId),
                new Claim(JwtRegisteredClaimNames.UniqueName, uniqueName)
            }.Concat(
                customClaims?.Select(x => new Claim(x.claimType, x.claimValue)) ?? Enumerable.Empty<Claim>())
            ),
            Expires = expiration,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(_authSettings.JwtSigningKey),
            SecurityAlgorithms.HmacSha256Signature)
        };
        var tokenHandler = new JwtSecurityTokenHandler();
        var token = tokenHandler.CreateToken(tokenDescriptor);
        var tokenString = tokenHandler.WriteToken(token);

        return new TokenModel(
            tokenType: "Bearer",
            accessToken: tokenString,
            expiresAt: expiration
        );
    }
}
