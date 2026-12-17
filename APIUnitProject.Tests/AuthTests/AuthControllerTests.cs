using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Infrastructure.API.V1;
using PropertyMaster.Infrastructure.Authentication;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.External.Services;
using PropertyMaster.Infrastructure.Authentication.Models.Dtos;
using PropertyMaster.Infrastructure.CORS;

namespace APIUnitProject.Tests.AuthTests
{
    public class AuthControllerTests
    {
        private readonly RefreshTokenHarness _h = new();
        private readonly Mock<IUserService> _users = new();
        private readonly Mock<IDeactivatedAccountCheck> _deactivated = new();

        public AuthControllerTests()
            => _users.Setup(u => u.RefreshSignInAsync(7)).ReturnsAsync(RefreshTokenHarness.User());

        /// <summary>A controller for one request carrying the given cookie.</summary>
        private AuthController Request(string? refreshToken, string? origin = null)
        {
            var http = new DefaultHttpContext();
            if (refreshToken != null) http.Request.Headers.Cookie = $"{RefreshCookie.Name}={refreshToken}";
            if (origin != null) http.Request.Headers.Origin = origin;

            return new AuthController(_h.Service, _users.Object, Mock.Of<IExternalSignInService>(), _deactivated.Object,
                new RefreshCookie(new RefreshCookieSettings()), new CorsOriginValidator(new[] { "https://app.example" }, null))
            {
                ControllerContext = new ControllerContext { HttpContext = http }
            };
        }

        private static string SetCookie(ControllerBase c) => c.Response.Headers.SetCookie.ToString();

        [Fact]
        public async Task Refresh_ReturnsANewAccessToken_AndSetsANewCookie()
        {
            var first = await _h.LogIn();
            var controller = Request(first.Value, "https://app.example");

            var result = await controller.Refresh();

            var body = Assert.IsType<LoginResponseDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
            Assert.Equal("access", body.AccessToken);
            var cookie = SetCookie(controller);
            Assert.StartsWith($"{RefreshCookie.Name}=", cookie);
            Assert.DoesNotContain(first.Value, cookie);
            Assert.Contains("httponly", cookie);
            Assert.NotNull(_h.Record(first.Value).RevokedAt);
        }

        [Fact]
        public async Task Refresh_WithAnAlreadyUsedToken_Returns401_ClearsTheCookie_AndRevokesTheFamily()
        {
            var first = await _h.LogIn();
            await Request(first.Value).Refresh();
            var controller = Request(first.Value);

            var result = await controller.Refresh();

            Assert.IsType<UnauthorizedResult>(result.Result);
            Assert.Contains("expires=Thu, 01 Jan 1970", SetCookie(controller));
            Assert.All(_h.Store.Tokens, t => Assert.NotNull(t.RevokedAt));
        }

        [Fact]
        public async Task Refresh_WithAnExpiredToken_Returns401()
        {
            var first = await _h.LogIn();
            _h.Clock.Advance(TimeSpan.FromDays(8));

            Assert.IsType<UnauthorizedResult>((await Request(first.Value).Refresh()).Result);
        }

        [Fact]
        public async Task Refresh_WithoutACookie_Returns401()
        {
            Assert.IsType<UnauthorizedResult>((await Request(null).Refresh()).Result);
        }

        [Fact]
        public async Task Refresh_ForADeactivatedUser_Returns401()
        {
            var first = await _h.LogIn();
            _deactivated.Setup(d => d.IsDeactivatedAsync(7)).ReturnsAsync(true);

            Assert.IsType<UnauthorizedResult>((await Request(first.Value).Refresh()).Result);
            _users.Verify(u => u.RefreshSignInAsync(It.IsAny<int>()), Times.Never);
        }

        [Fact]
        public async Task Refresh_FromAnOriginThatIsNotAllowed_IsRefused_WithoutUsingTheToken()
        {
            var first = await _h.LogIn();

            var result = await Request(first.Value, "https://evil.example").Refresh();

            Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<StatusCodeResult>(result.Result).StatusCode);
            Assert.Null(_h.Record(first.Value).RevokedAt);
        }

        [Fact]
        public async Task Logout_RevokesTheSession_AndClearsTheCookie()
        {
            var first = await _h.LogIn();
            var controller = Request(first.Value);

            Assert.IsType<NoContentResult>(await controller.Logout());

            Assert.NotNull(_h.Record(first.Value).RevokedAt);
            var cookie = SetCookie(controller);
            Assert.Contains("expires=Thu, 01 Jan 1970", cookie);
            Assert.Contains("path=/api/v1/auth", cookie);
        }
    }
}
