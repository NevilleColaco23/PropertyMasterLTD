using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace PropertyMaster.WebApi.API
{
    /// <summary>
    /// Per-IP limit on the anonymous endpoints that send email (sign-up, resend activation), so they can't be
    /// scripted to flood inboxes or use up the Resend quota. The per-address limit is in UserService.
    /// </summary>
    public static class AccountEmailRateLimit
    {
        public const string PolicyName = "account-email";
        public const int PermitLimit = 10;
        public static readonly TimeSpan Window = TimeSpan.FromHours(1);

        public static IServiceCollection AddMyAccountEmailRateLimit(this IServiceCollection services)
        {
            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.OnRejected = async (context, ct) =>
                {
                    // For every policy: the limiter that refused the request says when to try again
                    if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                        context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
                    await context.HttpContext.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        message = "Too many requests from your network. Please wait a while and try again."
                    }, ct);
                };

                options.AddPolicy(PolicyName, http => RateLimitPartition.GetFixedWindowLimiter(
                    ClientIp(http),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = PermitLimit,
                        Window = Window,
                        QueueLimit = 0
                    }));
            });
            return services;
        }

        /// <summary>
        /// The caller's IP. On Azure App Service (Linux) RemoteIpAddress is Azure's front end, and the real client
        /// is the last X-Forwarded-For entry, which Azure appends (earlier entries can be forged by the client).
        /// Azure may add a port ("1.2.3.4:5678", "[::1]:5678"), which is dropped.
        /// </summary>
        public static string ClientIp(HttpContext http)
        {
            var forwarded = http.Request.Headers["X-Forwarded-For"].ToString();
            if (!string.IsNullOrWhiteSpace(forwarded))
            {
                var last = forwarded.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
                if (!string.IsNullOrEmpty(last))
                {
                    if (IPAddress.TryParse(last, out var ip)) return ip.ToString();
                    if (IPEndPoint.TryParse(last, out var endPoint)) return endPoint.Address.ToString();
                }
            }
            return http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        }
    }
}
