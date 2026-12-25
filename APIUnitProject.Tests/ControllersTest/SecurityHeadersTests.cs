using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PropertyMaster.WebApi.API;

namespace APIUnitProject.Tests.ControllersTest
{
    /// <summary>The headers of every API answer, behind a real server.</summary>
    public class SecurityHeadersTests
    {
        private static async Task<HttpResponseMessage> Get(string environment, string path)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            await using var app = builder.Build();
            app.UseMySecurityHeaders(app.Environment);
            app.UseExceptionHandler(error => error.Run(context => context.Response.WriteAsync("error")));
            app.UseSwaggerUI();
            app.MapGet("/ok", () => "ok");
            app.MapGet("/fails", string () => throw new InvalidOperationException());
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            return await client.GetAsync(path);
        }

        private static string? Header(HttpResponseMessage response, string name) =>
            response.Headers.TryGetValues(name, out var values) ? Assert.Single(values) : null;

        [Theory]
        [InlineData("/ok", 200)]
        [InlineData("/unknown", 404)]
        [InlineData("/fails", 500)]
        public async Task EveryAnswer_HasThem(string path, int status)
        {
            var response = await Get(Environments.Production, path);

            Assert.Equal(status, (int)response.StatusCode);
            Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
            Assert.Equal("DENY", Header(response, "X-Frame-Options"));
            Assert.Equal("no-referrer", Header(response, "Referrer-Policy"));
            Assert.Equal(SecurityHeaders.Hsts, Header(response, "Strict-Transport-Security"));
        }

        [Theory]
        [InlineData("/swagger/index.html", "text/html")]
        [InlineData("/swagger/swagger-ui-bundle.js", "javascript")]   // nosniff: a browser only runs it with this type
        [InlineData("/swagger/swagger-ui.css", "text/css")]
        public async Task Swagger_StillWorks(string path, string type)
        {
            var response = await Get(Environments.Development, path);

            Assert.Equal(200, (int)response.StatusCode);
            Assert.Contains(type, response.Content.Headers.ContentType!.MediaType);
            Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        }

        [Fact]
        public async Task Hsts_IsForProductionOnly()
        {
            var response = await Get(Environments.Development, "/ok");

            Assert.Null(Header(response, "Strict-Transport-Security"));
            Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        }
    }
}
