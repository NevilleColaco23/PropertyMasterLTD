using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PropertyMaster.Domain.UserActivity;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories
{
    /// <summary>What happened to one record of a batch insert.</summary>
    public enum BatchInsertOutcome
    {
        /// <summary>Saved now.</summary>
        Stored,
        /// <summary>A record with the same MessageId was already saved (a retried message): nothing was added.</summary>
        Duplicate,
        /// <summary>Not saved; it can be tried again.</summary>
        Failed
    }

    /// <summary>
    /// Saves many activity-log records at once (AccessLogFunction). Each record must have a MessageId; the unique
    /// MessageId index makes saving the same record twice a no-op.
    /// </summary>
    public interface IActivityLogBatchStore
    {
        /// <summary>
        /// Inserts the records in one bulk write and reports an outcome per record, in the same order. Records are
        /// given ids from the UserActivityLogs counter. Does not throw for per-record or connection errors: those
        /// records come back as <see cref="BatchInsertOutcome.Failed"/>.
        /// </summary>
        Task<IReadOnlyList<BatchInsertOutcome>> InsertAsync(IReadOnlyList<UserActivityLog> logs, CancellationToken cancellationToken = default);

        /// <summary>
        /// Whether the unique MessageId index exists. Without it a retried batch can store duplicates. Only reads;
        /// the index is created by a script, never by the application.
        /// </summary>
        Task<bool> HasMessageIdIndexAsync(CancellationToken cancellationToken = default);
    }
}
