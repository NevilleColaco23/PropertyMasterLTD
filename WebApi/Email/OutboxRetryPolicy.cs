using PropertyMaster.Infrastructure.Services;

namespace PropertyMaster.WebApi.Email
{
    /// <summary>What to do with an outbox row after a failed send.</summary>
    /// <param name="Status">Queued (try again at <paramref name="NextRunAtUtc"/>) or Failed (give up).</param>
    /// <param name="RefundAttempt">True when the attempt should not count (Resend was only limiting the rate).</param>
    /// <param name="PauseBatch">True when the processor should stop sending for now (rate limited).</param>
    public sealed record OutboxRetryDecision(EmailOutboxStatus Status, DateTime NextRunAtUtc, bool RefundAttempt, bool PauseBatch);

    public static class OutboxRetryPolicy
    {
        public const int MaxAttempts = 5;
        public static readonly TimeSpan BaseBackoff = TimeSpan.FromSeconds(30);
        public static readonly TimeSpan DefaultRateLimitWait = TimeSpan.FromSeconds(60);
        public static readonly TimeSpan MaxRateLimitWait = TimeSpan.FromHours(1);

        /// <param name="attempts">Attempts made so far, including the one that just failed.</param>
        public static OutboxRetryDecision Decide(int attempts, Exception error, DateTime nowUtc)
        {
            var (kind, retryAfter) = error is EmailSendException e
                ? (e.Kind, e.RetryAfter)
                : (EmailFailureKind.Transient, (TimeSpan?)null);

            switch (kind)
            {
                case EmailFailureKind.Permanent:
                    return new(EmailOutboxStatus.Failed, nowUtc, RefundAttempt: false, PauseBatch: false);

                case EmailFailureKind.RateLimited:
                    var wait = retryAfter ?? DefaultRateLimitWait;
                    if (wait < TimeSpan.FromSeconds(1)) wait = TimeSpan.FromSeconds(1);
                    if (wait > MaxRateLimitWait) wait = MaxRateLimitWait;
                    return new(EmailOutboxStatus.Queued, nowUtc + wait, RefundAttempt: true, PauseBatch: true);

                default:
                    if (attempts >= MaxAttempts)
                        return new(EmailOutboxStatus.Failed, nowUtc, RefundAttempt: false, PauseBatch: false);
                    // 30 s, 60 s, 120 s, 240 s
                    var backoff = TimeSpan.FromTicks(BaseBackoff.Ticks * (1L << Math.Max(0, attempts - 1)));
                    return new(EmailOutboxStatus.Queued, nowUtc + backoff, RefundAttempt: false, PauseBatch: false);
            }
        }
    }
}
