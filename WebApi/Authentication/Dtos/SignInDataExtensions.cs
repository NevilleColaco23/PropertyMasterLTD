using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.Models.Dtos;

namespace PropertyMaster.Infrastructure.Authentication;

public static class SignInDataExtensions
{
    /// <summary>What login and refresh both answer with. The refresh token is deliberately not part of it.</summary>
    public static LoginResponseDto ToLoginResponse(this SignInData data) => new()
    {
        AccessToken = data.Token.AccessToken,
        TokenType = data.Token.TokenType,
        ExpiresIn = data.Token.GetRemainingLifetimeSeconds(),
        Username = data.Username,
        Email = data.Email,
        IsExternalLogin = data.IsExternalLogin,
        ExternalAuthenticationProvider = data.ExternalAuthenticationProvider,
        PropertyAccessList = data.PropertyAccessList?.ToList()
    };
}
