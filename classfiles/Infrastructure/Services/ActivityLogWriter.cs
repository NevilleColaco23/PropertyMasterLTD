using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Messaging.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Infrastructure.ActivityLogging;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.UserActivity;

namespace PropertyMaster.Infrastructure.Services
{
    /// <summary>
    /// The one place activity-log records are stored. Fills in request details the caller didn't set (so code
    /// without an HTTP context, like MediatR handlers, still records the IP address, user agent and session) and
    /// gives the record a unique MessageId. Then:
    /// - Service Bus configured: sends it to the queue; AccessLogFunction saves it.
    /// - otherwise, or when the send fails or takes longer than ServiceBus:SendTimeoutSeconds: saves it directly
    ///   through the repository (ids from the UserActivityLogs counter).
    /// Both paths carry the same MessageId, so a send that in fact succeeded plus its fallback is still one record.
    /// </summary>
    public class ActivityLogWriter : IActivityLogWriter
    {
        public const string SelectedPropertyHeader = "X-Selected-Property";
        public const string ActivityMessageHeader = "X-Activity-Message";

        private readonly IUserActivityRepository _repository;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IServiceBusPublisher _publisher;
        private readonly ServiceBusOptions _serviceBus;
        private readonly ILogger<ActivityLogWriter> _logger;

        public ActivityLogWriter(
            IUserActivityRepository repository,
            IHttpContextAccessor httpContextAccessor,
            IServiceBusPublisher publisher,
            IOptions<ServiceBusOptions> serviceBus,
            ILogger<ActivityLogWriter> logger)
        {
            _repository = repository;
            _httpContextAccessor = httpContextAccessor;
            _publisher = publisher;
            _serviceBus = serviceBus.Value;
            _logger = logger;
        }

        public async Task WriteAsync(UserActivityLog activity, CancellationToken cancellationToken = default)
        {
            try
            {
                AddRequestDetails(activity);
                if (activity.Timestamp == default) activity.Timestamp = DateTime.UtcNow;
                if (string.IsNullOrWhiteSpace(activity.Origin)) activity.Origin = "Server";
                if (string.IsNullOrWhiteSpace(activity.MessageId)) activity.MessageId = Guid.NewGuid().ToString("N");

                if (_publisher.IsConfigured && await TrySendAsync(activity, cancellationToken))
                    return;   // AccessLogFunction saves it, with Source "ServiceBus"

                activity.Source = _publisher.IsConfigured ? ActivityLogSource.DirectFallback : ActivityLogSource.Direct;
                await _repository.LogActivityAsync(activity);
            }
            catch (Exception ex)
            {
                // Logging must never break the operation being logged
                _logger.LogError(ex, "Could not write activity log {MessageId} '{Action}'", activity?.MessageId, activity?.Action);
            }
        }

        /// <summary>True when Service Bus accepted the record; false means "store it directly instead".</summary>
        private async Task<bool> TrySendAsync(UserActivityLog activity, CancellationToken cancellationToken)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(_serviceBus.SendTimeoutSeconds > 0 ? _serviceBus.SendTimeoutSeconds : 3));

                await _publisher.SendAsync(ActivityLogMessage.ToEvent(activity), _serviceBus.AccessLogQueueName, activity.MessageId!, timeout.Token);
                return true;
            }
            catch (Exception ex)
            {
                // Includes the timeout. The record isn't lost: it is written to MongoDB with the same MessageId.
                _logger.LogWarning(ex, "Could not send activity log {MessageId} to Service Bus; writing it to MongoDB instead", activity.MessageId);
                return false;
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
