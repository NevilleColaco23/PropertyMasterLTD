using System.Threading;
using System.Threading.Tasks;
using PropertyMaster.Domain.UserActivity;

namespace PropertyMaster.Application.UserActivity.Services
{
    /// <summary>
    /// The one place every activity-log record is written (UserActivityService, BookingActivityLogger and through
    /// them the ActivityLoggingActionFilter). Swap the implementation here to send logs somewhere else, such as
    /// Azure Service Bus.
    /// </summary>
    public interface IActivityLogWriter
    {
        /// <summary>
        /// Writes the record, first filling in request details the caller left empty (IP address, user agent,
        /// session, selected property, client-provided message, origin). Never throws: a log that can't be written
        /// must not fail the operation being logged.
        /// </summary>
        Task WriteAsync(UserActivityLog activity, CancellationToken cancellationToken = default);
    }
}
