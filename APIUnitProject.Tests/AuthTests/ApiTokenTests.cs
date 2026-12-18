using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using Moq;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.UserActivity;
using PropertyMaster.Infrastructure.Authentication.ApiTokens;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.Settings;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.AuthTests
{
    internal sealed class InMemoryApiTokenStore : IApiTokenStore
    {
        public List<ApiToken> Tokens { get; } = new();

        public Task InsertAsync(ApiToken token) { Tokens.Add(token); return Task.CompletedTask; }

        public Task<ApiToken?> FindByTokenIdAsync(string tokenId) => Task.FromResult(Tokens.SingleOrDefault(t => t.TokenId == tokenId));

        public Task<IReadOnlyList<ApiToken>> ListForUserAsync(string userId)
            => Task.FromResult<IReadOnlyList<ApiToken>>(Tokens.Where(t => t.UserId == userId).OrderByDescending(t => t.CreatedAt).ToList());

        public Task<int> CountActiveAsync(string userId, DateTime now)
            => Task.FromResult(Tokens.Count(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now));

        public Task<bool> TryRevokeAsync(string userId, string id, DateTime revokedAt)
        {
            var token = ObjectId.TryParse(id, out var oid)
                ? Tokens.SingleOrDefault(t => t.Id == oid && t.UserId == userId && t.RevokedAt == null)
                : null;
            if (token == null) return Task.FromResult(false);
            token.RevokedAt = revokedAt;
            return Task.FromResult(true);
        }
    }

    internal sealed class ApiTokenHarness
    {
        // A throwaway key for tests only
        public static readonly byte[] Key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        public static readonly AuthenticationSettings Auth = new()
        {
            JwtIssuer = "test-issuer-name",
            JwtAudience = "test-audience",
            JwtSigningKeyBase64 = Convert.ToBase64String(Key)
        };

        public InMemoryApiTokenStore Store { get; } = new();
        public FakeClock Clock { get; } = new();
        public Mock<IActivityLogWriter> ActivityLog { get; } = new();
        public ApiTokenService Service { get; }

        public ApiTokenHarness(TokenLifetimeSettings? lifetimes = null)
        {
            lifetimes ??= new TokenLifetimeSettings();
            Service = new ApiTokenService(Store, new JwtTokenService(Auth, lifetimes), lifetimes,
                new UserActivityService(ActivityLog.Object), NullLogger<ApiTokenService>.Instance, Clock);
        }

        public Task<IssuedApiToken> Issue(int userId = 7, string name = "Claude Desktop", int? days = null)
            => Service.IssueAsync(userId, "demo@example.test", name, days, "1.2.3.4");

        public static ClaimsPrincipal Principal(IssuedApiToken issued)
            => new JwtSecurityTokenHandler().ReadJwtToken(issued.AccessToken) is var jwt
                ? new ClaimsPrincipal(new ClaimsIdentity(jwt.Claims, "test"))
                : throw new InvalidOperationException();
    }

    public class ApiTokenServiceTests
    {
        private readonly ApiTokenHarness _h = new();

        [Fact]
        public async Task Issue_ReturnsAJwtMarkedReadOnly_ThatExpiresInThirtyDaysByDefault()
        {
            var issued = await _h.Issue();

            var jwt = new JwtSecurityTokenHandler().ReadJwtToken(issued.AccessToken);
            Assert.Equal("7", jwt.Subject);
            Assert.Equal("api_read", jwt.Claims.Single(c => c.Type == "token_use").Value);
            Assert.Equal(_h.Store.Tokens.Single().TokenId, jwt.Id);
            Assert.Equal(_h.Clock.Time.UtcDateTime.AddDays(30), issued.ExpiresAt);
            Assert.Equal(issued.ExpiresAt, jwt.ValidTo, TimeSpan.FromSeconds(1));
            Assert.Equal("Claude Desktop", issued.Name);
        }

        [Fact]
        public async Task Issue_TokenIsSignedWithTheApiKey_SoItPassesTheSameValidationAsASignInToken()
        {
            var issued = await _h.Issue();

            var principal = new JwtSecurityTokenHandler().ValidateToken(issued.AccessToken, new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = ApiTokenHarness.Auth.JwtIssuer,
                ValidateAudience = true, ValidAudience = ApiTokenHarness.Auth.JwtAudience,
                ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(ApiTokenHarness.Key),
                ValidateLifetime = false
            }, out _);

            Assert.True(ApiTokenClaims.IsApiToken(principal));
        }

        [Fact]
        public async Task Issue_StoresNoTokenValue()
        {
            var issued = await _h.Issue();

            var stored = JsonSerializer.Serialize(_h.Store.Tokens);
            Assert.DoesNotContain(issued.AccessToken, stored);
            Assert.DoesNotContain(issued.AccessToken.Split('.')[2], stored); // not even the signature
        }

        [Fact]
        public async Task Issue_AuditEntryNamesTheTokenButNeverContainsIt()
        {
            var issued = await _h.Issue();

            var logged = JsonSerializer.Serialize(_h.ActivityLog.Invocations.SelectMany(i => i.Arguments).Where(a => a is not CancellationToken));
            Assert.Contains("Created a read-only API token", logged);
            Assert.DoesNotContain(issued.AccessToken, logged);
            Assert.DoesNotContain(issued.AccessToken.Split('.')[2], logged);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task Issue_RequiresAName(string? name)
            => await Assert.ThrowsAsync<ApiTokenRefusedException>(() => _h.Issue(name: name!));

        [Fact]
        public async Task Issue_RejectsALongNameOrControlCharacters()
        {
            await Assert.ThrowsAsync<ApiTokenRefusedException>(() => _h.Issue(name: new string('a', 61)));
            await Assert.ThrowsAsync<ApiTokenRefusedException>(() => _h.Issue(name: "bad\nname"));
            await _h.Issue(name: new string('a', 60));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(91)]
        public async Task Issue_RejectsALifetimeOutsideOneToNinetyDays(int days)
        {
            await Assert.ThrowsAsync<ApiTokenRefusedException>(() => _h.Issue(days: days));
            Assert.Empty(_h.Store.Tokens);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(90)]
        public async Task Issue_AcceptsTheLimitsOfTheLifetime(int days)
            => Assert.Equal(_h.Clock.Time.UtcDateTime.AddDays(days), (await _h.Issue(days: days)).ExpiresAt);

        [Fact]
        public async Task Issue_TheLongestLifetimeFollowsTheSetting()
        {
            var h = new ApiTokenHarness(new TokenLifetimeSettings { ApiTokenMaxDays = 10 });

            await h.Issue(days: 10);
            await Assert.ThrowsAsync<ApiTokenRefusedException>(() => h.Issue(days: 11));
        }

        [Fact]
        public async Task Issue_AUserCanHaveTenActiveTokens_RevokedOrExpiredOnesDoNotCount()
        {
            var first = await _h.Issue();
            for (var i = 1; i < ApiTokenService.MaxActivePerUser; i++) await _h.Issue();

            await Assert.ThrowsAsync<ApiTokenRefusedException>(() => _h.Issue());
            await _h.Issue(userId: 8); // another user is not affected

            await _h.Service.RevokeAsync(7, "demo", first.Id);
            await _h.Issue(); // a revoked one freed a slot

            await Assert.ThrowsAsync<ApiTokenRefusedException>(() => _h.Issue());
            _h.Clock.Advance(TimeSpan.FromDays(31)); // all expired
            await _h.Issue();
        }

        [Fact]
        public async Task List_ShowsOnlyTheUsersOwnTokens_WithTheirState()
        {
            var revoked = await _h.Issue(name: "old");
            _h.Clock.Advance(TimeSpan.FromSeconds(1));
            var expired = await _h.Issue(name: "short", days: 1);
            await _h.Issue(userId: 8, name: "someone else");
            _h.Clock.Advance(TimeSpan.FromSeconds(1));
            await _h.Service.RevokeAsync(7, "demo", revoked.Id);
            _h.Clock.Advance(TimeSpan.FromDays(2));
            await _h.Issue(name: "current");

            var list = await _h.Service.ListAsync(7);

            Assert.Equal(new[] { "current", "short", "old" }, list.Select(t => t.Name).ToArray());
            Assert.Equal(new[] { true, false, false }, list.Select(t => t.Active).ToArray());
            Assert.NotNull(list.Single(t => t.Id == revoked.Id).RevokedAt);
            Assert.False(list.Single(t => t.Id == expired.Id).Active);
            Assert.DoesNotContain("accessToken", JsonSerializer.Serialize(list), StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task Revoke_OnlyTheOwnersActiveToken()
        {
            var issued = await _h.Issue();

            Assert.False(await _h.Service.RevokeAsync(8, "other", issued.Id));       // someone else's
            Assert.False(await _h.Service.RevokeAsync(7, "demo", "not-an-object-id"));
            Assert.False(await _h.Service.RevokeAsync(7, "demo", ObjectId.GenerateNewId().ToString()));
            Assert.True(await _h.Service.RevokeAsync(7, "demo", issued.Id));
            Assert.False(await _h.Service.RevokeAsync(7, "demo", issued.Id));         // already revoked
        }

        [Fact]
        public async Task IsActive_IsTrueOnlyForAKnownUnrevokedUnexpiredTokenOfThatUser()
        {
            var issued = await _h.Issue();
            var tokenId = _h.Store.Tokens.Single().TokenId;

            Assert.True(await _h.Service.IsActiveAsync(tokenId, "7"));
            Assert.False(await _h.Service.IsActiveAsync(tokenId, "8"));          // a token carrying another user's id
            Assert.False(await _h.Service.IsActiveAsync("unknown", "7"));

            _h.Clock.Advance(TimeSpan.FromDays(31));
            Assert.False(await _h.Service.IsActiveAsync(tokenId, "7"));          // expired in the store too

            var h2 = new ApiTokenHarness();
            var second = await h2.Issue();
            await h2.Service.RevokeAsync(7, "demo", second.Id);
            Assert.False(await h2.Service.IsActiveAsync(h2.Store.Tokens.Single().TokenId, "7"));
        }
    }

    public class ApiTokenValidationTests
    {
        private readonly ApiTokenHarness _h = new();

        [Fact]
        public async Task AnActiveApiToken_PassesTheCheck()
            => Assert.Null(await ApiTokenValidation.RejectionAsync(ApiTokenHarness.Principal(await _h.Issue()), _h.Service));

        [Fact]
        public async Task ARevokedApiToken_IsRejectedOnItsNextRequest()
        {
            var issued = await _h.Issue();
            var principal = ApiTokenHarness.Principal(issued);
            Assert.Null(await ApiTokenValidation.RejectionAsync(principal, _h.Service));

            await _h.Service.RevokeAsync(7, "demo", issued.Id);

            Assert.NotNull(await ApiTokenValidation.RejectionAsync(principal, _h.Service));
        }

        [Fact]
        public async Task AnApiTokenWithNoStoredRecord_IsRejected()
        {
            var principal = ApiTokenHarness.Principal(await _h.Issue());
            _h.Store.Tokens.Clear();

            Assert.NotNull(await ApiTokenValidation.RejectionAsync(principal, _h.Service));
        }

        [Fact]
        public async Task AnApiTokenMissingItsJtiOrSub_IsRejected()
        {
            var service = new Mock<IApiTokenService>();
            service.Setup(s => s.IsActiveAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);

            var noJti = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("token_use", "api_read"), new Claim("sub", "7") }, "t"));
            var noSub = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("token_use", "api_read"), new Claim("jti", "x") }, "t"));

            Assert.NotNull(await ApiTokenValidation.RejectionAsync(noJti, service.Object));
            Assert.NotNull(await ApiTokenValidation.RejectionAsync(noSub, service.Object));
            service.Verify(s => s.IsActiveAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ANormalSignInToken_IsNotAffected_AndNeverTouchesTheStore()
        {
            var service = new Mock<IApiTokenService>();
            var signIn = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", "7") }, "t"));

            Assert.Null(await ApiTokenValidation.RejectionAsync(signIn, service.Object));
            Assert.Null(await ApiTokenValidation.RejectionAsync(null, service.Object));
            service.VerifyNoOtherCalls();
        }
    }

    public class ReadOnlyApiTokenMiddlewareTests
    {
        private static ClaimsPrincipal ApiToken() =>
            new(new ClaimsIdentity(new[] { new Claim("sub", "7"), new Claim("token_use", "api_read") }, "t"));

        private static ClaimsPrincipal SignIn() => new(new ClaimsIdentity(new[] { new Claim("sub", "7") }, "t"));

        private static async Task<(bool reachedEndpoint, int status)> Send(string method, ClaimsPrincipal? user)
        {
            var reached = false;
            var middleware = new ReadOnlyApiTokenMiddleware(_ => { reached = true; return Task.CompletedTask; });
            var context = new DefaultHttpContext { User = user ?? new ClaimsPrincipal(new ClaimsIdentity()) };
            context.Request.Method = method;
            context.Response.Body = new MemoryStream();

            await middleware.InvokeAsync(context);

            return (reached, context.Response.StatusCode);
        }

        [Theory]
        [InlineData("GET")]
        [InlineData("HEAD")]
        [InlineData("OPTIONS")]
        public async Task ApiToken_CanRead(string method)
            => Assert.True((await Send(method, ApiToken())).reachedEndpoint);

        [Theory]
        [InlineData("POST")]
        [InlineData("PUT")]
        [InlineData("PATCH")]
        [InlineData("DELETE")]
        [InlineData("TRACE")]
        [InlineData("anything-else")]
        public async Task ApiToken_CannotWrite_AndNeverReachesTheEndpoint(string method)
        {
            var (reached, status) = await Send(method, ApiToken());

            Assert.False(reached);
            Assert.Equal(StatusCodes.Status403Forbidden, status);
        }

        [Theory]
        [InlineData("GET")]
        [InlineData("POST")]
        [InlineData("PUT")]
        [InlineData("DELETE")]
        public async Task NormalSignIn_IsUnaffected(string method)
            => Assert.True((await Send(method, SignIn())).reachedEndpoint);

        [Fact]
        public async Task Anonymous_IsLeftToTheAuthorizationStep()
            => Assert.True((await Send("POST", null)).reachedEndpoint);
    }

    public class ApiTokensControllerTests
    {
        private readonly Mock<IApiTokenService> _service = new();
        private readonly ApiTokensController _controller;

        private readonly Mock<IUserService> _users = new();
        private readonly Mock<ISystemAdminStore> _admins = new();

        public ApiTokensControllerTests()
        {
            _controller = new ApiTokensController(_service.Object, _users.Object, _admins.Object);
            // By default: not an admin, and the password "right-password" is the right one for user 7
            _users.Setup(u => u.ConfirmPasswordAsync(7, "demo@example.test", "right-password")).ReturnsAsync(true);
        }

        private ApiTokensController As(params Claim[] claims)
        {
            _controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) }
            };
            return _controller;
        }

        private ApiTokensController SignedInAs7() => As(new Claim("sub", "7"), new Claim("unique_name", "demo@example.test"));

        private void ServiceNeverCalled() { _service.VerifyNoOtherCalls(); _users.VerifyNoOtherCalls(); _admins.VerifyNoOtherCalls(); }

        [Fact]
        public async Task Create_ReturnsTheTokenOnce_AndForbidsCaching()
        {
            var expires = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            _service.Setup(s => s.IssueAsync(7, "demo@example.test", "Claude Desktop", 30, It.IsAny<string?>()))
                    .ReturnsAsync(new IssuedApiToken("abc", "Claude Desktop", "the.jwt.value", expires));
            var controller = SignedInAs7();

            var result = await controller.Create(new CreateApiTokenRequest { Name = "Claude Desktop", ExpiresInDays = 30, Password = "right-password" });

            var json = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(result).Value);
            Assert.Contains("\"accessToken\":\"the.jwt.value\"", json);
            Assert.Contains("\"readOnly\":true", json);
            Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
        }

        [Fact]
        public async Task Create_RefusedRequest_Is400WithTheMessage()
        {
            _service.Setup(s => s.IssueAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<string?>()))
                    .ThrowsAsync(new ApiTokenRefusedException("Give the token a name."));

            var result = await SignedInAs7().Create(new CreateApiTokenRequest { Password = "right-password" });

            var bad = Assert.IsType<BadRequestObjectResult>(result);
            Assert.Contains("Give the token a name.", JsonSerializer.Serialize(bad.Value));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public async Task Create_WithoutAPassword_Is400_AndNothingIsIssued(string? password)
        {
            var result = await SignedInAs7().Create(new CreateApiTokenRequest { Name = "x", Password = password });

            Assert.IsType<BadRequestObjectResult>(result);
            _service.VerifyNoOtherCalls();
            _users.Verify(u => u.ConfirmPasswordAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task Create_WithAWrongPassword_Is403_AndNothingIsIssued()
        {
            var result = await SignedInAs7().Create(new CreateApiTokenRequest { Name = "x", Password = "wrong" });

            Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
            _service.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task Create_ChecksThePasswordAgainstTheSignedInUser_NotWhoeverTheRequestNames()
        {
            // The password is right for user 7; this caller is user 8 with the same name claim
            var result = await As(new Claim("sub", "8"), new Claim("unique_name", "demo@example.test"))
                .Create(new CreateApiTokenRequest { Name = "x", Password = "right-password" });

            Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
            _users.Verify(u => u.ConfirmPasswordAsync(8, "demo@example.test", "right-password"), Times.Once);
            _service.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task Create_IsRefusedForSystemAdmins_WithoutCheckingThePasswordOrIssuing()
        {
            _admins.Setup(a => a.IsSystemAdminAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(true);

            var result = await SignedInAs7().Create(new CreateApiTokenRequest { Name = "x", Password = "right-password" });

            var refused = Assert.IsType<ObjectResult>(result);
            Assert.Equal(403, refused.StatusCode);
            Assert.Contains("admin", JsonSerializer.Serialize(refused.Value), StringComparison.OrdinalIgnoreCase);
            _users.Verify(u => u.ConfirmPasswordAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _service.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task AnAdmin_CanStillListAndRevoke_SoTheyCanCleanUpTokensTheyHad()
        {
            _admins.Setup(a => a.IsSystemAdminAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _service.Setup(s => s.ListAsync(7)).ReturnsAsync(Array.Empty<ApiTokenInfo>());
            _service.Setup(s => s.RevokeAsync(7, "demo@example.test", "abc")).ReturnsAsync(true);
            var controller = SignedInAs7();

            Assert.IsType<OkObjectResult>(await controller.List());
            Assert.IsType<NoContentResult>(await controller.Revoke("abc"));
        }

        [Fact]
        public void Create_IsRateLimited()
            => Assert.NotEmpty(typeof(ApiTokensController).GetMethod(nameof(ApiTokensController.Create))!
                .GetCustomAttributes(typeof(Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute), inherit: true));

        public static IEnumerable<object[]> Refused()
        {
            yield return new object[] { new[] { new Claim("sub", "7"), new Claim("token_use", "api_read") } };               // an API token
            yield return new object[] { new[] { new Claim("sub", "7"), new Claim("role", "Guest") } };                       // the shared guest demo
            yield return new object[] { new[] { new Claim("sub", "ext:google:someone@example.test") } };                     // an external sign-in
            yield return new object[] { new Claim[0] };                                                                      // no identity at all
        }

        [Theory]
        [MemberData(nameof(Refused))]
        public async Task EveryAction_RefusesCallersThatMayNotManageTokens_WithoutTouchingTheService(Claim[] claims)
        {
            var controller = As(claims);

            Assert.Equal(403, Assert.IsType<ObjectResult>(await controller.Create(new CreateApiTokenRequest { Name = "x" })).StatusCode);
            Assert.Equal(403, Assert.IsType<ObjectResult>(await controller.List()).StatusCode);
            Assert.Equal(403, Assert.IsType<ObjectResult>(await controller.Revoke("abc")).StatusCode);
            ServiceNeverCalled();
        }

        [Fact]
        public async Task List_ReturnsTheCallersTokens()
        {
            _service.Setup(s => s.ListAsync(7)).ReturnsAsync(new[]
            {
                new ApiTokenInfo("abc", "Claude Desktop", DateTime.UtcNow, DateTime.UtcNow.AddDays(30), null, true)
            });

            var result = await SignedInAs7().List();

            Assert.Contains("Claude Desktop", JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(result).Value));
        }

        [Fact]
        public async Task Revoke_Is204WhenRevoked_And404WhenThereIsNothingToRevoke()
        {
            _service.Setup(s => s.RevokeAsync(7, "demo@example.test", "abc")).ReturnsAsync(true);
            _service.Setup(s => s.RevokeAsync(7, "demo@example.test", "missing")).ReturnsAsync(false);
            var controller = SignedInAs7();

            Assert.IsType<NoContentResult>(await controller.Revoke("abc"));
            Assert.IsType<NotFoundObjectResult>(await controller.Revoke("missing"));
        }
    }
}
