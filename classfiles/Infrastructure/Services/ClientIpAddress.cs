using System.Net;
using Microsoft.AspNetCore.Http;

namespace PropertyMaster.Infrastructure.Services
{
    /// <summary>
    /// The caller's IP, for the rate limits and the activity log. On Azure App Service (Linux) RemoteIpAddress is
    /// Azure's front end, and the real client is the last X-Forwarded-For entry, which Azure appends (earlier entries
    /// can be forged by the client). Azure may add a port ("1.2.3.4:5678", "[::1]:5678"), which is dropped.
    /// </summary>
    public static class ClientIpAddress
    {
        public static string? Of(HttpContext http)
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
            return http.Connection.RemoteIpAddress?.ToString();
        }
    }
}
