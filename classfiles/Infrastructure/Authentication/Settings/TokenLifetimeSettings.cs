namespace PropertyMaster.Infrastructure.Authentication.Settings;

/// <summary>How long sign-ins last. Bound from the "Jwt" configuration section.</summary>
public class TokenLifetimeSettings
{
    public const string SectionName = "Jwt";

    [Range(1, 1440)]
    public int AccessTokenMinutes { get; init; } = 15;

    /// <summary>A refresh token unused for this long expires. Each rotation starts it again.</summary>
    [Range(1, 365)]
    public int RefreshTokenDays { get; init; } = 7;

    /// <summary>Counted from the login: after this the user must log in again, however active they were.</summary>
    [Range(1, 365)]
    public int RefreshFamilyMaxDays { get; init; } = 30;

    /// <summary>The longest a read-only API token can be asked to last.</summary>
    [Range(1, 365)]
    public int ApiTokenMaxDays { get; init; } = 90;
}
