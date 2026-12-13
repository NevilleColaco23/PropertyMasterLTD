using PropertyMaster.Infrastructure.Services;
using PropertyMaster.WebApi.Email;

namespace APIUnitProject.Tests.EmailTests
{
    public class OutboxRetryPolicyTests
    {
        private static readonly DateTime Now = new(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);

        [Theory]
        [InlineData(1, 30)]
        [InlineData(2, 60)]
        [InlineData(3, 120)]
        [InlineData(4, 240)]
        public void Transient_BeforeLastAttempt_RequeuesWithExponentialBackoff(int attempts, int expectedSeconds)
        {
            var d = OutboxRetryPolicy.Decide(attempts, new EmailSendException("503", EmailFailureKind.Transient), Now);

            Assert.Equal(EmailOutboxStatus.Queued, d.Status);
            Assert.Equal(Now.AddSeconds(expectedSeconds), d.NextRunAtUtc);
            Assert.False(d.RefundAttempt);
            Assert.False(d.PauseBatch);
        }

        [Fact]
        public void Transient_OnLastAttempt_Fails()
        {
            var d = OutboxRetryPolicy.Decide(OutboxRetryPolicy.MaxAttempts, new EmailSendException("503", EmailFailureKind.Transient), Now);

            Assert.Equal(EmailOutboxStatus.Failed, d.Status);
        }

        [Fact]
        public void UnknownException_IsTreatedAsTransient()
        {
            var d = OutboxRetryPolicy.Decide(1, new InvalidOperationException("boom"), Now);

            Assert.Equal(EmailOutboxStatus.Queued, d.Status);
            Assert.Equal(Now.AddSeconds(30), d.NextRunAtUtc);
        }

        [Fact]
        public void Permanent_FailsOnFirstAttempt()
        {
            var d = OutboxRetryPolicy.Decide(1, new EmailSendException("422", EmailFailureKind.Permanent), Now);

            Assert.Equal(EmailOutboxStatus.Failed, d.Status);
            Assert.False(d.PauseBatch);
        }

        [Fact]
        public void RateLimited_RequeuesAfterRetryAfter_RefundsAttempt_AndPausesBatch()
        {
            var d = OutboxRetryPolicy.Decide(OutboxRetryPolicy.MaxAttempts,
                new EmailSendException("429", EmailFailureKind.RateLimited, TimeSpan.FromSeconds(5)), Now);

            Assert.Equal(EmailOutboxStatus.Queued, d.Status); // even on the last attempt: it doesn't count
            Assert.Equal(Now.AddSeconds(5), d.NextRunAtUtc);
            Assert.True(d.RefundAttempt);
            Assert.True(d.PauseBatch);
        }

        [Fact]
        public void RateLimited_WithoutRetryAfter_UsesDefaultWait()
        {
            var d = OutboxRetryPolicy.Decide(1, new EmailSendException("429", EmailFailureKind.RateLimited), Now);

            Assert.Equal(Now + OutboxRetryPolicy.DefaultRateLimitWait, d.NextRunAtUtc);
        }

        [Fact]
        public void RateLimited_HugeRetryAfter_IsCapped()
        {
            var d = OutboxRetryPolicy.Decide(1, new EmailSendException("429", EmailFailureKind.RateLimited, TimeSpan.FromDays(1)), Now);

            Assert.Equal(Now + OutboxRetryPolicy.MaxRateLimitWait, d.NextRunAtUtc);
        }
    }
}
