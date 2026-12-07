using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Infrastructure.Authentication.Services;
using System.Diagnostics.CodeAnalysis;

namespace PropertyMaster.Infrastructure.Authentication;

[ExcludeFromCodeCoverage]
internal static class AuthenticationStartup
{
    public static void AddMyApiAuthDeps(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
    }
}
