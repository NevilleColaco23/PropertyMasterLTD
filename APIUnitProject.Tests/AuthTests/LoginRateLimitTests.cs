using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PropertyMaster.Infrastructure.API.V1;
using PropertyMaster.WebApi.API;

namespace APIUnitProject.Tests.AuthTests
{
    /// <summary>The per-IP limit on the sign-in endpoints, run behind the real rate limiting middleware.</summary>
    public class LoginRateLimitTests
    {
        private static async Task WithServer(Dictionary<string, string?> settings, Func<HttpClient, Task> test)
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddMyAccountEmailRateLimit();
            builder.Services.AddMyLoginRateLimit(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

            await using var app = builder.Build();
            app.UseRateLimiter();
            app.MapGet("/login", () => "ok").RequireRateLimiting(LoginRateLimit.PolicyName);
            app.MapGet("/email", () => "ok").RequireRateLimiting(AccountEmailRateLimit.PolicyName);
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            await test(client);
        }

        private static async Task<HttpResponseMessage> Get(HttpClient client, string path, string ip = "203.0.113.1")
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-Forwarded-For", ip);
            return await client.SendAsync(request);
        }

        [Fact]
        public Task Default_Is30PerIp_AndOtherAddressesAreNotAffected() => WithServer(new(), async client =>
        {
            for (var i = 0; i < 30; i++)
                Assert.Equal(HttpStatusCode.OK, (await Get(client, "/login")).StatusCode);

            var refused = await Get(client, "/login");
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
            Assert.InRange(refused.Headers.RetryAfter!.Delta!.Value.TotalMinutes, 13, 15);

            Assert.Equal(HttpStatusCode.OK, (await Get(client, "/login", "203.0.113.2")).StatusCode);
        });

        [Fact]
        public Task LimitAndWindow_AreConfigurable() => WithServer(
            new() { ["LoginRateLimit:PermitLimit"] = "2", ["LoginRateLimit:WindowMinutes"] = "5" }, async client =>
        {
            await Get(client, "/login");
            Assert.Equal(HttpStatusCode.OK, (await Get(client, "/login")).StatusCode);

            var refused = await Get(client, "/login");
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
            Assert.InRange(refused.Headers.RetryAfter!.Delta!.Value.TotalMinutes, 3, 5);
        });

        [Fact]
        public Task RetryAfter_IsThatOfThePolicyThatRefused_AndTheCountsAreSeparate() => WithServer(
            new() { ["LoginRateLimit:PermitLimit"] = "1" }, async client =>
        {
            await Get(client, "/login");
            Assert.Equal(HttpStatusCode.TooManyRequests, (await Get(client, "/login")).StatusCode);

            // The refused sign-ins used up none of the account-email limit
            for (var i = 0; i < AccountEmailRateLimit.PermitLimit; i++)
                Assert.Equal(HttpStatusCode.OK, (await Get(client, "/email")).StatusCode);

            var refused = await Get(client, "/email");
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
            Assert.InRange(refused.Headers.RetryAfter!.Delta!.Value.TotalMinutes, 55, 60);
        });

        [Theory]
        [InlineData(nameof(AccountController.Login))]
        [InlineData(nameof(AccountController.LoginForm))]
        [InlineData(nameof(AccountController.LoginTwoFactor))]
        [InlineData(nameof(AccountController.ExternalLogin))]
        [InlineData(nameof(AccountController.GuestLogin))]
        [InlineData(nameof(AccountController.ConfirmEmail))]
        public void EverySignInEndpoint_UsesTheLoginPolicy(string action)
        {
            var limit = typeof(AccountController).GetMethod(action)!.GetCustomAttributes(typeof(EnableRateLimitingAttribute), false);
            Assert.Equal(LoginRateLimit.PolicyName, Assert.IsType<EnableRateLimitingAttribute>(Assert.Single(limit)).PolicyName);
        }
    }
}
