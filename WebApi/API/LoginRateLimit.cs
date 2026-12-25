using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace PropertyMaster.WebApi.API
{
    /// <summary>
    /// Per-IP limit on the endpoints that sign someone in (login, the OAuth2 token endpoint, external login, guest
    /// login), the ones that check the current password, and email confirmation. They share one count. Separate from the account-email limit, so failed sign-ins never use up sign-ups.
    /// Settings: LoginRateLimit:PermitLimit (default 30) per LoginRateLimit:WindowMinutes (default 15). The
    /// per-account lock after repeated wrong passwords is in UserService.
    /// </summary>
    public static class LoginRateLimit
    {
        public const string PolicyName = "login";
        public const int DefaultPermitLimit = 30;
        public const int DefaultWindowMinutes = 15;

        public static IServiceCollection AddMyLoginRateLimit(this IServiceCollection services, IConfiguration configuration)
        {
            var permitLimit = Positive(configuration["LoginRateLimit:PermitLimit"], DefaultPermitLimit);
            var window = TimeSpan.FromMinutes(Positive(configuration["LoginRateLimit:WindowMinutes"], DefaultWindowMinutes));

            services.AddRateLimiter(options => options.AddPolicy(PolicyName, http => RateLimitPartition.GetFixedWindowLimiter(
                AccountEmailRateLimit.ClientIp(http),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = window,
                    QueueLimit = 0
                })));
            return services;
        }

        private static int Positive(string? value, int fallback) => int.TryParse(value, out var n) && n > 0 ? n : fallback;
    }
}
