using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Services;
using PropertyMaster.WebApi.Email;

namespace APIUnitProject.Tests.EmailTests
{
    public class ActivationEmailTests
    {
        private const string Link = "https://app.example/activate?userId=42&token=abc_DEF-1";

        [Fact]
        public void BuildHtml_EncodesUsername()
        {
            var html = ActivationEmail.BuildHtml("<a href=\"https://evil.example\">click</a>", Link, isResend: false);

            Assert.DoesNotContain("<a href=\"https://evil.example\">", html);
            Assert.Contains("&lt;a href=&quot;https://evil.example&quot;&gt;click&lt;/a&gt;", html);
        }

        [Fact]
        public void BuildHtml_KeepsWorkingLink()
        {
            var html = ActivationEmail.BuildHtml("sam", "https://app.example/activate?userId=42&token=abc", isResend: false);

            // & is encoded in the attribute, which browsers and mail clients decode back to the same URL.
            Assert.Contains("href=\"https://app.example/activate?userId=42&amp;token=abc\"", html);
        }

        [Theory]
        [InlineData(false, "Welcome to Property Master!")]
        [InlineData(true, "Activation Link Requested")]
        public void BuildHtml_HeadingDependsOnResend(bool isResend, string heading)
        {
            Assert.Contains(heading, ActivationEmail.BuildHtml("sam", Link, isResend));
        }

        [Fact]
        public void BuildHtml_NullUsername_DoesNotThrow()
        {
            Assert.Contains("Hi <strong></strong>", ActivationEmail.BuildHtml(null, Link, isResend: true));
        }
    }

    public class EmailOutboxProcessorTests
    {
        [Fact]
        public void AbandonedFilter_MatchesOnlyExpiredProcessingRowsOnTheirLastAttempt()
        {
            var now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
            var serializer = BsonSerializer.SerializerRegistry.GetSerializer<EmailOutboxMessage>();
            var rendered = EmailOutboxProcessor.AbandonedFilter(now)
                .Render(serializer, BsonSerializer.SerializerRegistry);

            var expected = new BsonDocument
            {
                { "status", (int)EmailOutboxStatus.Processing },
                { "lockedUntilUtc", new BsonDocument("$lt", now) },
                { "attempts", new BsonDocument("$gte", OutboxRetryPolicy.MaxAttempts) }
            };
            Assert.Equal(expected, rendered);
        }

        [Theory]
        [InlineData(null, true)]
        [InlineData("", true)]
        [InlineData("  ", true)]
        [InlineData("onboarding@resend.dev", true)]
        [InlineData(" Onboarding@Resend.dev ", true)]
        [InlineData("noreply@propertymaster.example", false)]
        public void UsesTestSender_DetectsMissingOrTestAddress(string? from, bool expected)
        {
            Assert.Equal(expected, EmailOutboxProcessor.UsesTestSender(from));
        }
    }
}
