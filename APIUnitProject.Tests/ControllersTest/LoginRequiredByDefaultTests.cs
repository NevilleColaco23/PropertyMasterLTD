using Microsoft.AspNetCore.Http;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using PropertyMaster.Infrastructure.Authentication;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    /// <summary>
    /// Runs the real controllers behind the real authorization middleware (no database: a refused request never
    /// reaches a controller) and checks that nothing is open except the endpoints listed here.
    /// </summary>
    public class LoginRequiredByDefaultTests : IAsyncLifetime
    {
        // Opening an endpoint to the public means adding it here on purpose
        private static readonly string[] Public =
        {
            "AccountController.Login", "AccountController.LoginForm", "AccountController.ExternalLogin",
            "AccountController.LoginTwoFactor", // needs the ticket of a correct password
            "AccountController.GuestLogin", "AccountController.SignUp", "AccountController.ConfirmEmail",
            "AccountController.ResendActivationEmail", "HealthController.Get",
            // for people who forgot their password
            "PasswordResetController.ForgotPassword", "PasswordResetController.ResetPassword",
            // identified by the refresh token cookie instead of an access token
            "AuthController.Refresh", "AuthController.Logout",
        };

        private static readonly SymmetricSecurityKey Key = new(new byte[64]);
        private WebApplication _app = null!;
        private HttpClient _client = null!;

        public async Task InitializeAsync()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddControllers().AddApplicationPart(typeof(ReportsController).Assembly);
            builder.Services.AddApiVersioning();
            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = false, ValidateAudience = false, IssuerSigningKey = Key,
                });
            builder.Services.AddMyLoginRequiredByDefault();

            _app = builder.Build();
            _app.UseRouting();
            _app.UseAuthentication();
            _app.UseAuthorization();
            _app.MapControllers();
            _app.MapGet("/probe", () => "ok");
            await _app.StartAsync();
            _client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(_app.Urls.First()) };
        }

        public async Task DisposeAsync()
        {
            _client.Dispose();
            await _app.DisposeAsync();
        }

        private static string Name(Endpoint e)
        {
            var action = e.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>();
            return action == null ? e.DisplayName ?? "" : $"{action.ControllerTypeInfo.Name}.{action.ActionName}";
        }

        private List<RouteEndpoint> Endpoints() =>
            ((IEndpointRouteBuilder)_app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().ToList();

        [Fact]
        public void OnlyTheListedControllerActions_ArePublic()
        {
            var open = Endpoints().Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() != null).Select(Name).Distinct().OrderBy(n => n);
            Assert.Equal(Public.OrderBy(n => n), open);
        }

        [Fact]
        public async Task EveryOtherEndpoint_Returns401_WithoutAToken()
        {
            var tested = 0;
            var notRefused = new List<string>();
            foreach (var e in Endpoints().Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() == null))
            {
                // Fill route values: the API version, then 1 for anything else
                var path = Regex.Replace(e.RoutePattern.RawText!, @"\{v:apiversion\}", "1.0", RegexOptions.IgnoreCase);
                path = "/" + Regex.Replace(path, @"\{[^}]+\}", "1").TrimStart('/');
                var method = e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.FirstOrDefault() ?? "GET";

                var request = new HttpRequestMessage(new HttpMethod(method), path);
                if (method is "POST" or "PUT") request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
                var response = await _client.SendAsync(request);

                tested++;
                if (response.StatusCode != HttpStatusCode.Unauthorized) notRefused.Add($"{method} {path} ({Name(e)}) -> {(int)response.StatusCode}");
            }

            Assert.Empty(notRefused);
            Assert.True(tested > 80, $"only {tested} endpoints were tried");
        }

        [Fact]
        public async Task AValidToken_GetsThrough()
        {
            var token = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
                claims: new[] { new Claim("sub", "7") }, expires: DateTime.UtcNow.AddMinutes(5),
                signingCredentials: new SigningCredentials(Key, SecurityAlgorithms.HmacSha256)));
            var request = new HttpRequestMessage(HttpMethod.Get, "/probe");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(request)).StatusCode);
        }
    }
}
