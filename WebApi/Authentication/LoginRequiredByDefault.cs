using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace PropertyMaster.Infrastructure.Authentication;

/// <summary>
/// Every endpoint (controllers, hubs, minimal APIs) needs a signed-in user unless it is marked [AllowAnonymous].
/// A new controller is therefore closed until someone deliberately opens it.
/// </summary>
public static class LoginRequiredByDefault
{
    public static void AddMyLoginRequiredByDefault(this IServiceCollection services)
        => services.AddAuthorization(options =>
            options.FallbackPolicy = new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .Build());
}
