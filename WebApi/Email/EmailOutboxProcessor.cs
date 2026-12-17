using MongoDB.Driver;
using PropertyMaster.Application;
using PropertyMaster.Infrastructure.Services;

namespace PropertyMaster.WebApi.Email
{
    /// <summary>
    /// Background service inside the API that sends rows from the MongoDB "EmailOutbox" collection
    /// (replaces the Service Bus + EmailWorker path). It runs when signalled by EmailQueueService and
    /// every <see cref="PollInterval"/> as a safety net. Sends are spaced out to stay under Resend's rate
    /// limit. What happens after a failed send is decided by <see cref="OutboxRetryPolicy"/>.
    /// On its first pass it creates the collection's indexes, including a TTL index that deletes sent rows
    /// after <see cref="SentRetention"/> (their bodies hold activation links and guest details).
    /// </summary>
    public class EmailOutboxProcessor : BackgroundService
    {
        private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(2);
        // Resend allows about 2 requests a second by default; this keeps a batch under that.
        private static readonly TimeSpan SendSpacing = TimeSpan.FromMilliseconds(600);
        private const int MaxPerCycle = 25;
        /// <summary>How long a sent row is kept (for troubleshooting and the per-address limit) before MongoDB deletes it.</summary>
        public static readonly TimeSpan SentRetention = TimeSpan.FromDays(7);
        public const string ResendTestSender = "onboarding@resend.dev";

        private readonly IServiceScopeFactory _scopes;
        private readonly IEmailOutboxSignal _signal;
        private readonly IConfiguration _config;
        private readonly IHostEnvironment _env;
        private readonly ILogger<EmailOutboxProcessor> _logger;
        private bool _warnedMissingKey;
        private bool _warnedMissingFrom;
        private bool _indexesEnsured;

        public EmailOutboxProcessor(
            IServiceScopeFactory scopes,
            IEmailOutboxSignal signal,
            IConfiguration config,
            IHostEnvironment env,
            ILogger<EmailOutboxProcessor> logger)
        {
            _scopes = scopes;
            _signal = signal;
            _config = config;
            _env = env;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var wait = PollInterval;
                try
                {
                    wait = await ProcessPendingAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Email outbox processing pass failed");
                }

                try
                {
                    await _signal.WaitAsync(wait, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        /// <returns>How long to wait for the next pass (shorter than usual after Resend limited the rate).</returns>
        private async Task<TimeSpan> ProcessPendingAsync(CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(_config["Resend:ApiKey"]))
            {
                // Leave rows queued; they are sent once a key is configured.
                if (!_warnedMissingKey)
                {
                    _logger.LogWarning("Resend:ApiKey is not configured; queued emails will not be sent.");
                    _warnedMissingKey = true;
                }
                return PollInterval;
            }
            _warnedMissingKey = false;

            if (UsesTestSender(_config["Email:From"]))
            {
                // Resend's test sender only delivers to the Resend account owner's own address, so outside
                // Development nearly every email would fail. Leave rows queued until a real sender is set.
                var refuse = !_env.IsDevelopment();
                if (!_warnedMissingFrom)
                {
                    if (refuse)
                        _logger.LogError("Email:From is missing or is Resend's test sender {Sender}; queued emails will not be sent until it is set to an address on a domain verified in Resend.", ResendTestSender);
                    else
                        _logger.LogWarning("Email:From is missing or is Resend's test sender; sending from {Sender}, which only delivers to the Resend account owner's address.", ResendTestSender);
                    _warnedMissingFrom = true;
                }
                if (refuse) return PollInterval;
            }
            else
            {
                _warnedMissingFrom = false;
            }

            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IMongoDatabase>();
            var sender = scope.ServiceProvider.GetRequiredService<IOutboxEmailSender>();
            var collection = db.GetCollection<EmailOutboxMessage>(MongoCollections.EmailOutboxCollection);

            if (!_indexesEnsured)
            {
                await EnsureIndexesAsync(collection, ct);
                _indexesEnsured = true;
            }

            await FailAbandonedAsync(collection, ct);

            // The master admin can pause sending (Admin Settings): rows stay queued and go out once it is back on.
            var settings = scope.ServiceProvider.GetService<PropertyMaster.Application.AdminSettings.IAppSettings>();
            if (settings != null && !await settings.IsEnabledAsync(PropertyMaster.Application.AdminSettings.AppSettingKeys.EmailSendingEnabled, ct))
                return PollInterval;

            for (var i = 0; i < MaxPerCycle && !ct.IsCancellationRequested; i++)
            {
                if (i > 0)
                {
                    await Task.Delay(SendSpacing, ct);
                }

                var message = await ClaimNextAsync(collection, ct);
                if (message == null)
                {
                    return PollInterval;
                }

                var pause = await SendAndRecordAsync(collection, sender, message, ct);
                if (pause is { } rateLimitWait)
                {
                    // Resend is limiting us: stop this batch and come back when the row is due again.
                    return rateLimitWait < PollInterval ? rateLimitWait : PollInterval;
                }
            }
            return PollInterval;
        }

        /// <summary>True when Email:From is empty (the sender then falls back to Resend's test sender) or is the test sender.</summary>
        public static bool UsesTestSender(string? from) =>
            string.IsNullOrWhiteSpace(from) || string.Equals(from.Trim(), ResendTestSender, StringComparison.OrdinalIgnoreCase);

        private async Task EnsureIndexesAsync(IMongoCollection<EmailOutboxMessage> collection, CancellationToken ct)
        {
            var keys = Builders<EmailOutboxMessage>.IndexKeys;
            var models = new[]
            {
                // What ClaimNextAsync looks for.
                new CreateIndexModel<EmailOutboxMessage>(
                    keys.Ascending(m => m.Status).Ascending(m => m.NextRunAtUtc),
                    new CreateIndexOptions { Name = "status_nextRunAtUtc" }),
                // The per-address limit on activation emails (EmailQueueService.CountRecentAsync).
                new CreateIndexModel<EmailOutboxMessage>(
                    keys.Ascending(m => m.To).Ascending(m => m.Type).Ascending(m => m.CreatedAtUtc),
                    new CreateIndexOptions { Name = "to_type_createdAtUtc" }),
                // Only sent rows have sentAtUtc, so only they expire. Failed rows stay for troubleshooting.
                new CreateIndexModel<EmailOutboxMessage>(
                    keys.Ascending(m => m.SentAtUtc),
                    new CreateIndexOptions { Name = "sentAtUtc_ttl", ExpireAfter = SentRetention }),
            };

            foreach (var model in models)
            {
                try
                {
                    await collection.Indexes.CreateOneAsync(model, cancellationToken: ct);
                }
                catch (MongoCommandException ex)
                {
                    // E.g. an index with the same name but other options already exists. Sending still works.
                    _logger.LogWarning(ex, "Could not create EmailOutbox index {Index}", model.Options?.Name);
                }
            }
        }

        /// <summary>
        /// A row whose last allowed attempt never finished (the instance crashed or was stopped mid-send) is left
        /// in Processing; ClaimNextAsync won't try it again, so mark it Failed once its lock has expired.
        /// </summary>
        private async Task FailAbandonedAsync(IMongoCollection<EmailOutboxMessage> collection, CancellationToken ct)
        {
            var now = DateTime.UtcNow;
            var result = await collection.UpdateManyAsync(
                AbandonedFilter(now),
                Builders<EmailOutboxMessage>.Update
                    .Set(m => m.Status, EmailOutboxStatus.Failed)
                    .Set(m => m.LastError, "The last attempt did not finish (the API stopped while sending); giving up.")
                    .Unset(m => m.LockedUntilUtc),
                cancellationToken: ct);

            if (result.ModifiedCount > 0)
                _logger.LogError("Marked {Count} email(s) Failed: their last attempt did not finish", result.ModifiedCount);
        }

        public static FilterDefinition<EmailOutboxMessage> AbandonedFilter(DateTime nowUtc)
        {
            var f = Builders<EmailOutboxMessage>.Filter;
            return f.And(
                f.Eq(m => m.Status, EmailOutboxStatus.Processing),
                f.Lt(m => m.LockedUntilUtc, (DateTime?)nowUtc),
                f.Gte(m => m.Attempts, OutboxRetryPolicy.MaxAttempts));
        }

        /// <summary>Atomically claims one due row so two API instances never send the same email.</summary>
        private static async Task<EmailOutboxMessage?> ClaimNextAsync(
            IMongoCollection<EmailOutboxMessage> collection, CancellationToken ct)
        {
            var now = DateTime.UtcNow;
            var f = Builders<EmailOutboxMessage>.Filter;

            var due = f.And(
                f.In(m => m.Status, new[] { EmailOutboxStatus.Pending, EmailOutboxStatus.Queued }),
                f.Lte(m => m.NextRunAtUtc, now),
                f.Lt(m => m.Attempts, OutboxRetryPolicy.MaxAttempts));

            // Recover rows left in Processing by a crashed instance once their lock expires.
            var stuck = f.And(
                f.Eq(m => m.Status, EmailOutboxStatus.Processing),
                f.Lt(m => m.LockedUntilUtc, (DateTime?)now),
                f.Lt(m => m.Attempts, OutboxRetryPolicy.MaxAttempts));

            var update = Builders<EmailOutboxMessage>.Update
                .Set(m => m.Status, EmailOutboxStatus.Processing)
                .Set(m => m.LockedUntilUtc, now + LockDuration)
                .Inc(m => m.Attempts, 1);

            return await collection.FindOneAndUpdateAsync(
                f.Or(due, stuck),
                update,
                new FindOneAndUpdateOptions<EmailOutboxMessage> { ReturnDocument = ReturnDocument.After },
                ct);
        }

        /// <summary>Idempotency key for a row: the same on every attempt, different for every row.</summary>
        public static string IdempotencyKey(EmailOutboxMessage message) =>
            $"emailoutbox-{message.Id}-{message.CreatedAtUtc.Ticks}";

        /// <returns>How long to pause when Resend limited the rate; null otherwise.</returns>
        private async Task<TimeSpan?> SendAndRecordAsync(
            IMongoCollection<EmailOutboxMessage> collection,
            IOutboxEmailSender sender,
            EmailOutboxMessage message,
            CancellationToken ct)
        {
            var u = Builders<EmailOutboxMessage>.Update;
            try
            {
                await sender.SendHtmlAsync(message.To, message.Subject, message.BodyHtml, IdempotencyKey(message), ct);

                await collection.UpdateOneAsync(
                    m => m.Id == message.Id,
                    u.Set(m => m.Status, EmailOutboxStatus.Sent)
                     .Set(m => m.SentAtUtc, DateTime.UtcNow)
                     .Unset(m => m.LockedUntilUtc)
                     .Unset(m => m.LastError),
                    cancellationToken: CancellationToken.None);
                return null;
            }
            catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
            {
                var now = DateTime.UtcNow;
                var decision = OutboxRetryPolicy.Decide(message.Attempts, ex, now);

                if (decision.PauseBatch)
                    _logger.LogWarning("Resend rate-limited email {Id}; retrying at {NextRun:u}", message.Id, decision.NextRunAtUtc);
                else
                    _logger.LogError(ex, "Sending email {Id} failed (attempt {Attempt}/{Max}); {Outcome}",
                        message.Id, message.Attempts, OutboxRetryPolicy.MaxAttempts,
                        decision.Status == EmailOutboxStatus.Failed ? "giving up" : $"retrying at {decision.NextRunAtUtc:u}");

                var update = u.Set(m => m.Status, decision.Status)
                              .Set(m => m.NextRunAtUtc, decision.NextRunAtUtc)
                              .Set(m => m.LastError, ex.Message)
                              .Unset(m => m.LockedUntilUtc);
                if (decision.RefundAttempt)
                    update = update.Inc(m => m.Attempts, -1);

                await collection.UpdateOneAsync(m => m.Id == message.Id, update, cancellationToken: CancellationToken.None);

                return decision.PauseBatch ? decision.NextRunAtUtc - now : null;
            }
        }
    }
}
