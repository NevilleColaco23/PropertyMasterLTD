namespace PropertyMaster.Infrastructure.Authentication;

/// <summary>
/// The "RefreshCookie" configuration section. The defaults suit a frontend and API on the same site
/// (e.g. www.example.com and api.example.com). A cross-site setup needs SameSite "None".
/// </summary>
public class RefreshCookieSettings
{
    public const string SectionName = "RefreshCookie";

    public SameSiteMode SameSite { get; init; } = SameSiteMode.Strict;
    public bool Secure { get; init; } = true;

    /// <summary>Empty (the default) keeps the cookie on the API's own host.</summary>
    public string? Domain { get; init; }
}

/// <summary>Writes and reads the refresh token cookie. Always httpOnly, so scripts can't read it.</summary>
public sealed class RefreshCookie
{
    public const string Name = "pm_refresh";

    /// <summary>Covers refresh and logout, and nothing else.</summary>
    public const string Path = "/api/v1/auth";

    private readonly RefreshCookieSettings _settings;

    public RefreshCookie(RefreshCookieSettings settings) => _settings = settings;

    public static string? Read(HttpRequest request) => request.Cookies[Name];

    public void Set(HttpResponse response, string value, DateTime expiresAt)
        => response.Cookies.Append(Name, value, Options(new DateTimeOffset(expiresAt, TimeSpan.Zero)));

    public void Clear(HttpResponse response) => response.Cookies.Delete(Name, Options(null));

    private CookieOptions Options(DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = _settings.Secure,
        SameSite = _settings.SameSite,
        Domain = string.IsNullOrWhiteSpace(_settings.Domain) ? null : _settings.Domain,
        Path = Path,
        Expires = expires,
        IsEssential = true
    };
}
