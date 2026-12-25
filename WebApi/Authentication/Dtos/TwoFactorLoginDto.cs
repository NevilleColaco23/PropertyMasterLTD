namespace PropertyMaster.Infrastructure.Authentication.Models.Dtos;

/// <summary>What login answers when the password is right and a code is still needed.</summary>
public record TwoFactorRequiredDto
{
    public bool TwoFactorRequired => true;

    /// <summary>To send back with the code, within five minutes.</summary>
    public string Ticket { get; init; } = null!;
}

public record TwoFactorLoginDto
{
    [Required, MaxLength(4000)]
    public string Ticket { get; init; } = null!;

    /// <summary>A code of the authenticator app, or a recovery code.</summary>
    [Required, MaxLength(50)]
    public string Code { get; init; } = null!;
}
