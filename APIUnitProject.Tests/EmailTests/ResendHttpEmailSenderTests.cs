using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PropertyMaster.Infrastructure.Services;
using PropertyMaster.WebApi.API;
using PropertyMaster.WebApi.Email;

namespace APIUnitProject.Tests.EmailTests
{
    public class ResendHttpEmailSenderTests
    {
        private sealed class FakeHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
            public HttpRequestMessage? LastRequest { get; private set; }
            public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                LastRequest = request;
                return Task.FromResult(_respond(request));
            }
        }

        private static (ResendHttpEmailSender Sender, FakeHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Resend:ApiKey"] = "re_test", ["Email:From"] = "noreply@example.com" })
                .Build();
            var handler = new FakeHandler(respond);
            return (new ResendHttpEmailSender(new HttpClient(handler), config, NullLogger<ResendHttpEmailSender>.Instance), handler);
        }

        private static Task Send(ResendHttpEmailSender sender) =>
            sender.SendHtmlAsync("guest@example.com", "Subject", "<p>Hi</p>", "emailoutbox-7-123", CancellationToken.None);

        [Fact]
        public async Task Success_SendsIdempotencyKey()
        {
            var (sender, handler) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"id\":\"x\"}") });

            await Send(sender);

            Assert.Equal("emailoutbox-7-123", handler.LastRequest!.Headers.GetValues("Idempotency-Key").Single());
            Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        }

        [Theory]
        [InlineData(HttpStatusCode.UnprocessableEntity, EmailFailureKind.Permanent)] // bad address / validation
        [InlineData(HttpStatusCode.Forbidden, EmailFailureKind.Permanent)]           // unverified sender domain
        [InlineData(HttpStatusCode.Unauthorized, EmailFailureKind.Permanent)]        // bad API key
        [InlineData(HttpStatusCode.BadRequest, EmailFailureKind.Permanent)]
        [InlineData(HttpStatusCode.TooManyRequests, EmailFailureKind.RateLimited)]
        [InlineData(HttpStatusCode.InternalServerError, EmailFailureKind.Transient)]
        [InlineData(HttpStatusCode.ServiceUnavailable, EmailFailureKind.Transient)]
        [InlineData(HttpStatusCode.RequestTimeout, EmailFailureKind.Transient)]
        public async Task ErrorStatus_IsClassified(HttpStatusCode status, EmailFailureKind expected)
        {
            var (sender, _) = Create(_ => new HttpResponseMessage(status) { Content = new StringContent("{\"message\":\"nope\"}") });

            var ex = await Assert.ThrowsAsync<EmailSendException>(() => Send(sender));

            Assert.Equal(expected, ex.Kind);
        }

        [Theory]
        [InlineData("{\"name\":\"concurrent_idempotent_requests\"}", EmailFailureKind.Transient)]
        [InlineData("{\"name\":\"invalid_idempotent_request\"}", EmailFailureKind.Permanent)]
        public void Conflict_DependsOnReason(string body, EmailFailureKind expected)
        {
            Assert.Equal(expected, ResendHttpEmailSender.Classify(HttpStatusCode.Conflict, body));
        }

        [Fact]
        public async Task RateLimited_CarriesRetryAfter()
        {
            var (sender, _) = Create(_ =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}") };
                r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(3));
                return r;
            });

            var ex = await Assert.ThrowsAsync<EmailSendException>(() => Send(sender));

            Assert.Equal(TimeSpan.FromSeconds(3), ex.RetryAfter);
        }

        [Fact]
        public async Task NetworkError_IsTransient()
        {
            var (sender, _) = Create(_ => throw new HttpRequestException("connection reset"));

            var ex = await Assert.ThrowsAsync<EmailSendException>(() => Send(sender));

            Assert.Equal(EmailFailureKind.Transient, ex.Kind);
        }

        [Fact]
        public void IdempotencyKey_IsStablePerRow_AndDiffersBetweenRows()
        {
            var created = new DateTime(2026, 12, 13, 9, 0, 0, DateTimeKind.Utc);
            var a = new EmailOutboxMessage { Id = 7, CreatedAtUtc = created };
            var b = new EmailOutboxMessage { Id = 8, CreatedAtUtc = created };

            Assert.Equal(EmailOutboxProcessor.IdempotencyKey(a), EmailOutboxProcessor.IdempotencyKey(a));
            Assert.NotEqual(EmailOutboxProcessor.IdempotencyKey(a), EmailOutboxProcessor.IdempotencyKey(b));
        }

        [Theory]
        [InlineData(null, "10.0.0.1", "10.0.0.1")]                       // no proxy header: the connection's address
        [InlineData("203.0.113.5", "10.0.0.1", "203.0.113.5")]
        [InlineData("203.0.113.5:51234", "10.0.0.1", "203.0.113.5")]     // Azure adds the port
        [InlineData("1.1.1.1, 203.0.113.5:51234", "10.0.0.1", "203.0.113.5")] // a forged first entry is ignored
        [InlineData("[2001:db8::1]:51234", "10.0.0.1", "2001:db8::1")]
        [InlineData("garbage", "10.0.0.1", "10.0.0.1")]
        public void ClientIp_UsesLastForwardedEntry(string? forwardedFor, string remote, string expected)
        {
            var http = new DefaultHttpContext();
            http.Connection.RemoteIpAddress = IPAddress.Parse(remote);
            if (forwardedFor != null) http.Request.Headers["X-Forwarded-For"] = forwardedFor;

            Assert.Equal(expected, AccountEmailRateLimit.ClientIp(http));
        }
    }
}
