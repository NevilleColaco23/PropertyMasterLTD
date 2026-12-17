using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Infrastructure.Authentication.Services;
using Microsoft.Extensions.Options;
using System.Diagnostics.CodeAnalysis;

namespace PropertyMaster.Infrastructure.Authentication;

[ExcludeFromCodeCoverage]
internal static class AuthenticationStartup
{
    public static void AddMyApiAuthDeps(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserService, CurrentUserService>();

        services.AddOptions<RefreshCookieSettings>()
            .BindConfiguration(RefreshCookieSettings.SectionName)
            .Validate(s => s.SameSite != SameSiteMode.None || s.Secure, "RefreshCookie: SameSite None requires Secure.")
            .ValidateOnStart();
        services.AddSingleton(sp => new RefreshCookie(sp.GetRequiredService<IOptions<RefreshCookieSettings>>().Value));
    }
}
