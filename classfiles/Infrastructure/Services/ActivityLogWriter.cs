using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.UserActivity;

namespace PropertyMaster.Infrastructure.Services
{
    /// <summary>
    /// Writes activity-log records to the UserActivityLogs collection through the repository, so every record gets
    /// its id from the same counter. Fills in request details the caller didn't set, which lets code without an
    /// HTTP context (MediatR handlers) still record the IP address, user agent and session.
    /// </summary>
    public class ActivityLogWriter : IActivityLogWriter
    {
        public const string SelectedPropertyHeader = "X-Selected-Property";
        public const string ActivityMessageHeader = "X-Activity-Message";

        private readonly IUserActivityRepository _repository;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly ILogger<ActivityLogWriter> _logger;

        public ActivityLogWriter(
            IUserActivityRepository repository,
            IHttpContextAccessor httpContextAccessor,
            ILogger<ActivityLogWriter> logger)
        {
            _repository = repository;
            _httpContextAccessor = httpContextAccessor;
            _logger = logger;
        }

        public async Task WriteAsync(UserActivityLog activity, CancellationToken cancellationToken = default)
        {
            try
            {
                AddRequestDetails(activity);
                if (activity.Timestamp == default) activity.Timestamp = DateTime.UtcNow;
                if (string.IsNullOrWhiteSpace(activity.Origin)) activity.Origin = "Server";

                await _repository.LogActivityAsync(activity);
            }
            catch (Exception ex)
            {
                // Logging must never break the operation being logged
                _logger.LogError(ex, "Could not write activity log '{Action}'", activity?.Action);
            }
        }

        private void AddRequestDetails(UserActivityLog activity)
        {
            var http = _httpContextAccessor.HttpContext;
            if (http == null) return;

            activity.IPAddress ??= http.Connection.RemoteIpAddress?.ToString();
            activity.UserAgent ??= http.Request.Headers["User-Agent"].FirstOrDefault();
            activity.SessionId ??= SessionId(http);

            if (http.Request.Headers.TryGetValue(SelectedPropertyHeader, out var selected) && !string.IsNullOrWhiteSpace(selected))
            {
                activity.Metadata ??= new Dictionary<string, object>();
                activity.Metadata.TryAdd("selected_PropertyId", selected.ToString());
                if (activity.PropertyId == null && int.TryParse(selected.ToString(), out var propertyId))
                    activity.PropertyId = propertyId;
            }

            // A message the client sent with the request: it is the display message when the caller has none,
            // otherwise it is kept next to the caller's own message.
            if (http.Request.Headers.TryGetValue(ActivityMessageHeader, out var clientMessage) && !string.IsNullOrWhiteSpace(clientMessage))
            {
                if (string.IsNullOrWhiteSpace(activity.DisplayMessage))
                {
                    activity.DisplayMessage = clientMessage.ToString();
                    activity.Origin = "Client";
                }
                else if (activity.DisplayMessage != clientMessage.ToString())
                {
                    activity.Metadata ??= new Dictionary<string, object>();
                    activity.Metadata.TryAdd("ClientDisplayMessage", clientMessage.ToString());
                }
            }
        }

        private static string? SessionId(HttpContext http)
        {
            try
            {
                return http.Session?.Id;
            }
            catch
            {
                // Sessions aren't enabled: the request's trace id is the next best thing, as in the action filter
                return http.TraceIdentifier;
            }
        }
    }
}
