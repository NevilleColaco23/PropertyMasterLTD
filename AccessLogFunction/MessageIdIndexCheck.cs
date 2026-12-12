using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;

namespace AccessLogFunction
{
    /// <summary>
    /// At startup, checks (read-only) that the unique MessageId index exists. The Function never creates it: run
    /// scripts/mongo/fixes/Create-ActivityLog-MessageId-Index.js. Without it, a retried batch can save duplicates.
    /// </summary>
    public class MessageIdIndexCheck : IHostedService
    {
        private readonly IActivityLogBatchStore _store;
        private readonly ILogger<MessageIdIndexCheck> _logger;

        public MessageIdIndexCheck(IActivityLogBatchStore store, ILogger<MessageIdIndexCheck> logger)
        {
            _store = store;
            _logger = logger;
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            try
            {
                if (!await _store.HasMessageIdIndexAsync(cancellationToken))
                    _logger.LogError("UserActivityLogs has no unique MessageId index: retried messages can be saved twice. " +
                                     "Run scripts/mongo/fixes/Create-ActivityLog-MessageId-Index.js.");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not check the MessageId index on UserActivityLogs");
            }
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
