using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using PropertyMaster.WebApi.API.V1;

namespace PropertyMaster.WebApi.API
{
    /// <summary>
    /// Per-user limit on running Query Builder queries. Everyone on the demo guest login may share one account, so
    /// there the client's IP is part of the key and one visitor cannot use up another's runs.
    /// Settings: DataQueryRateLimit:PermitLimit (default 30) per DataQueryRateLimit:WindowMinutes (default 1).
    /// </summary>
    public static class DataQueryRateLimit
    {
        public const string PolicyName = "data-query";
        public const int DefaultPermitLimit = 30;
        public const int DefaultWindowMinutes = 1;

        public static IServiceCollection AddMyDataQueryRateLimit(this IServiceCollection services, IConfiguration configuration)
        {
            var permitLimit = Positive(configuration["DataQueryRateLimit:PermitLimit"], DefaultPermitLimit);
            var window = TimeSpan.FromMinutes(Positive(configuration["DataQueryRateLimit:WindowMinutes"], DefaultWindowMinutes));

            services.AddRateLimiter(options => options.AddPolicy(PolicyName, http => RateLimitPartition.GetFixedWindowLimiter(
                PartitionKey(http),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = window,
                    QueueLimit = 0
                })));
            return services;
        }

        public static string PartitionKey(HttpContext http)
        {
            if (http.User.UserId() is not { } userId) return "ip:" + AccountEmailRateLimit.ClientIp(http);
            return http.User.IsDemoGuest() ? $"guest:{userId}:{AccountEmailRateLimit.ClientIp(http)}" : $"user:{userId}";
        }

        private static int Positive(string? value, int fallback) => int.TryParse(value, out var n) && n > 0 ? n : fallback;
    }
}
