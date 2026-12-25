namespace PropertyMaster.Infrastructure.Authentication.Core.Model;

public record SignInData
{
    public TokenModel Token { get; init; } = null!;

    /// <summary>The token's "sub". Used to issue the refresh token; not sent to the client.</summary>
    public string UserId { get; init; } = null!;

    public string? SecurityStamp { get; init; }
    public string Username { get; init; } = null!;
    public string Email { get; init; } = null!;
    public bool IsExternalLogin => !string.IsNullOrWhiteSpace(ExternalAuthenticationProvider);
    public string? ExternalAuthenticationProvider { get; init; }
    public List<int>? PropertyAccessList { get; init; }

    /// <summary>Only with TwoFactorRequired. There is no token then.</summary>
    public string? TwoFactorTicket { get; init; }

}
