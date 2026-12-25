using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Infrastructure.Authentication;
using PropertyMaster.Infrastructure.Authentication.ApiTokens;
using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.RefreshTokens;
using PropertyMaster.Infrastructure.Models;
using PropertyMaster.Infrastructure.Services;
using PropertyMaster.WebApi.API;
using PropertyMaster.WebApi.API.V1;
using PropertyMaster.WebApi.Email;
using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;

namespace APIUnitProject.Tests.AuthTests
{
    /// <summary>Forgot password, with the real Identity user manager and tokens over one user held in memory.</summary>
    public class PasswordResetTests
    {
        private const string Email = "owner@example.test";
        private const string NewPassword = "new-passw0rd";

        private readonly OneUserStore _store = new();
        private readonly Mock<IEmailQueueService> _emails = new();
        private readonly Mock<IRefreshTokenService> _sessions = new();
        private readonly Mock<IApiTokenService> _apiTokens = new();
        private readonly Mock<IUserService> _signIn = new();
        private readonly Mock<IMongoCollection<BsonDocument>> _documents = new();
        private readonly UserManager<ApplicationUserIdentity> _users;
        private readonly PasswordResetService _service;
        private readonly PasswordResetTokenOptions _tokenOptions;
        private string? _emailBody;

        private ApplicationUserIdentity User => _store.User;

        public PasswordResetTests()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
            services.AddSingleton<IUserStore<ApplicationUserIdentity>>(_store);
            services.AddIdentityCore<ApplicationUserIdentity>(o =>
            {
                o.Password.RequireNonAlphanumeric = o.Password.RequireUppercase = o.Password.RequireLowercase = false;
                o.Password.RequiredLength = 8;
            }).AddPasswordResetTokens();
            var provider = services.BuildServiceProvider();
            _users = provider.GetRequiredService<UserManager<ApplicationUserIdentity>>();
            _tokenOptions = provider.GetRequiredService<IOptions<PasswordResetTokenOptions>>().Value;

            User.PasswordHash = new PasswordHasher<ApplicationUserIdentity>().HashPassword(User, "old-passw0rd");

            _emails.Setup(e => e.QueueEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Callback<string, string, string, string>((_, _, body, _) => _emailBody = body).Returns(Task.CompletedTask);
            _apiTokens.Setup(t => t.ListAsync(7)).ReturnsAsync(new[]
            {
                new ApiTokenInfo("live", "Tool", DateTime.UtcNow, DateTime.UtcNow.AddDays(1), null, true),
                new ApiTokenInfo("old", "Old tool", DateTime.UtcNow, DateTime.UtcNow, null, false)
            });

            _documents.Setup(c => c.UpdateOneAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<UpdateDefinition<BsonDocument>>(),
                It.IsAny<UpdateOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UpdateResult.Acknowledged(0, 0, null));
            DocumentsFound();
            var db = new Mock<IMongoDatabase>();
            db.Setup(d => d.GetCollection<BsonDocument>("Users", null)).Returns(_documents.Object);

            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FrontendSettings:BaseUrl"] = "https://app.example/", ["GuestSettings:Username"] = "guest@example.test"
            }).Build();
            _service = new PasswordResetService(_users, db.Object, _emails.Object, _sessions.Object, _apiTokens.Object, _signIn.Object, config,
                NullLogger<PasswordResetService>.Instance);
        }

        private void DocumentsFound(params BsonDocument[] found) =>
            _documents.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(),
                It.IsAny<CancellationToken>())).ReturnsAsync(() =>
                {
                    var cursor = new Mock<IAsyncCursor<BsonDocument>>();
                    cursor.SetupSequence(c => c.MoveNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);
                    cursor.Setup(c => c.Current).Returns(found);
                    return cursor.Object;
                });

        /// <summary>Asks for a link and returns the token in the email.</summary>
        private async Task<string> TokenFromEmail()
        {
            _emailBody = null;
            await _service.RequestAsync(Email);
            var match = Regex.Match(WebUtility.HtmlDecode(_emailBody ?? ""), @"https://app\.example/reset-password\?userId=7&token=([A-Za-z0-9_-]+)");
            Assert.True(match.Success, "no reset link in the email");
            return match.Groups[1].Value;
        }

        private Task<bool> PasswordIs(string password) => _users.CheckPasswordAsync(User, password);

        [Fact]
        public async Task TheEmailedLink_SetsTheNewPassword_AndEndsTheOldAccess()
        {
            var stamp = User.SecurityStamp;
            var (success, _) = await _service.ResetAsync(7, await TokenFromEmail(), NewPassword);

            Assert.True(success);
            Assert.True(await PasswordIs(NewPassword));
            Assert.NotEqual(stamp, User.SecurityStamp);
            _emails.Verify(e => e.QueueEmailAsync(Email, PasswordResetEmail.Subject, It.IsAny<string>(), PasswordResetEmail.Type), Times.Once);
            _sessions.Verify(s => s.RevokeAllForUserAsync("7"), Times.Once);
            _apiTokens.Verify(t => t.RevokeAsync(7, "owner", "live"), Times.Once);
            _apiTokens.Verify(t => t.RevokeAsync(7, It.IsAny<string>(), "old"), Times.Never);
        }

        [Fact]
        public async Task ALink_WorksOnce_AndEndsOtherLinks()
        {
            var first = await TokenFromEmail();
            var second = await TokenFromEmail();
            Assert.True((await _service.ResetAsync(7, first, NewPassword)).success);

            Assert.Equal((false, PasswordResetService.InvalidLinkMessage), await _service.ResetAsync(7, first, "another-passw0rd"));
            Assert.Equal((false, PasswordResetService.InvalidLinkMessage), await _service.ResetAsync(7, second, "another-passw0rd"));
            Assert.True(await PasswordIs(NewPassword));
        }

        [Fact]
        public async Task ALink_LivesOneHour()
        {
            Assert.Equal(TimeSpan.FromHours(1), _tokenOptions.TokenLifespan);
            var token = await TokenFromEmail();

            _tokenOptions.TokenLifespan = TimeSpan.FromSeconds(-1);

            Assert.False((await _service.ResetAsync(7, token, NewPassword)).success);
            Assert.True(await PasswordIs("old-passw0rd"));
        }

        [Theory]
        [InlineData("not base64 !")]
        [InlineData("YWJj")]
        [InlineData("")]
        public async Task AWrongToken_ChangesNothing(string token)
        {
            User.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);
            var saves = _store.Saves;

            Assert.Equal((false, PasswordResetService.InvalidLinkMessage), await _service.ResetAsync(7, token, NewPassword));

            Assert.Equal(saves, _store.Saves);
            _sessions.Verify(s => s.RevokeAllForUserAsync(It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task AWeakPassword_IsRefusedWithTheReason_AndTheLinkStillWorks()
        {
            var token = await TokenFromEmail();

            var (success, message) = await _service.ResetAsync(7, token, "short");

            Assert.False(success);
            Assert.Contains("at least 8 characters", message);
            Assert.True((await _service.ResetAsync(7, token, NewPassword)).success);
        }

        [Fact]
        public async Task AReset_ClearsAWrongPasswordLock()
        {
            User.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);
            User.AccessFailedCount = 3;

            Assert.True((await _service.ResetAsync(7, await TokenFromEmail(), NewPassword)).success);

            Assert.Null(User.LockoutEnd);
            Assert.Equal(0, User.AccessFailedCount);
        }

        [Fact]
        public async Task AnAccountThatWasNeverActivated_GetsNoEmail_AndIsNotActivatedByAReset()
        {
            var token = await TokenFromEmail();
            User.EmailConfirmed = false;
            _emailBody = null;

            await _service.RequestAsync(Email);

            Assert.Null(_emailBody);
            Assert.Equal((false, PasswordResetService.InvalidLinkMessage), await _service.ResetAsync(7, token, NewPassword));
            Assert.False(User.EmailConfirmed);
            Assert.True(await PasswordIs("old-passw0rd"));
        }

        [Fact]
        public async Task AnAccountWithoutAPassword_CanSetOne() // it only signed in with Google so far
        {
            User.PasswordHash = null;

            Assert.True((await _service.ResetAsync(7, await TokenFromEmail(), NewPassword)).success);

            Assert.True(await PasswordIs(NewPassword));
        }

        // ----- Change password -----

        private void SignInAnswers(string password, MySignInResult result, string userId = "7") =>
            _signIn.Setup(s => s.SignIn(Email, password)).ReturnsAsync((result, result == MySignInResult.Success ? new SignInData { UserId = userId } : null));

        /// <summary>A password hash as ASP.NET Identity version 2 stored it.</summary>
        private static string OldFormatHash(string password)
        {
            var hasher = new PasswordHasher<ApplicationUserIdentity>(Options.Create(new PasswordHasherOptions
            {
                CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2
            }));
            return hasher.HashPassword(new ApplicationUserIdentity(), password);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ChangingThePassword_EndsTheOldAccess(bool oldFormat)
        {
            if (oldFormat) User.PasswordHash = OldFormatHash("old-passw0rd");
            SignInAnswers("old-passw0rd", MySignInResult.Success);

            Assert.True((await _service.ChangeAsync(7, Email, "old-passw0rd", NewPassword)).success);

            Assert.True(await PasswordIs(NewPassword));
            Assert.NotEqual("stamp", User.SecurityStamp);
            _sessions.Verify(s => s.RevokeAllForUserAsync("7"), Times.Once);
            _apiTokens.Verify(t => t.RevokeAsync(7, "owner", "live"), Times.Once);
        }

        [Fact]
        public async Task ChangingThePassword_WorksForAnOldAccountWithoutASecurityStamp()
        {
            User.SecurityStamp = null;
            _documents.Setup(c => c.UpdateOneAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<UpdateDefinition<BsonDocument>>(),
                    It.IsAny<UpdateOptions>(), It.IsAny<CancellationToken>()))
                .Callback(() => User.SecurityStamp ??= "added")
                .ReturnsAsync(new UpdateResult.Acknowledged(1, 1, null));
            SignInAnswers("old-passw0rd", MySignInResult.Success);

            Assert.True((await _service.ChangeAsync(7, Email, "old-passw0rd", NewPassword)).success);

            Assert.True(await PasswordIs(NewPassword));
        }

        [Theory]
        [InlineData(MySignInResult.Failed, "7", PasswordResetService.WrongPasswordMessage)]
        [InlineData(MySignInResult.LockedOut, "7", PasswordResetService.LockedMessage)]
        [InlineData(MySignInResult.Success, "8", PasswordResetService.WrongPasswordMessage)] // someone else's password
        public async Task AWrongCurrentPassword_ChangesNothing(MySignInResult signIn, string userId, string message)
        {
            SignInAnswers("typed", signIn, userId);

            Assert.Equal((false, message), await _service.ChangeAsync(7, Email, "typed", NewPassword));

            _signIn.Verify(s => s.SignIn(Email, "typed"), Times.Once); // the sign-in check is what counts towards the lock-out
            Assert.True(await PasswordIs("old-passw0rd"));
            _sessions.Verify(s => s.RevokeAllForUserAsync(It.IsAny<string>()), Times.Never);
        }

        [Theory]
        [InlineData("sh0rt", "at least 8 characters")]
        [InlineData("no-numbers", "digit")]
        public async Task AWeakNewPassword_IsRefused_WithoutTryingTheCurrentOne(string password, string reason)
        {
            var (success, message) = await _service.ChangeAsync(7, Email, "old-passw0rd", password);

            Assert.False(success);
            Assert.Contains(reason, message);
            _signIn.Verify(s => s.SignIn(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task TheDemoGuest_CannotChangeItsPassword()
        {
            User.Email = "guest@example.test";
            _signIn.Setup(s => s.SignIn(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync((MySignInResult.Success, new SignInData { UserId = "7" }));

            Assert.False((await _service.ChangeAsync(7, "guest@example.test", "old-passw0rd", NewPassword)).success);

            Assert.True(await PasswordIs("old-passw0rd"));
            Assert.Single(typeof(PasswordController).GetMethod(nameof(PasswordController.ChangePassword))!
                .GetCustomAttributes(typeof(NotForDemoGuestAttribute), false));
        }

        [Theory]
        [InlineData("7", true, 200)]
        [InlineData("7", false, 400)]                      // never 401, which the app takes as an expired session
        [InlineData("ext:Google:owner@example.test", true, 403)]
        public async Task TheChangeEndpoint_ClearsTheRefreshCookie_OnlyWhenTheUserMustLogInAgain(string sub, bool accepted, int status)
        {
            var passwords = new Mock<IPasswordResetService>();
            passwords.Setup(p => p.ChangeAsync(7, Email, "old", "new")).ReturnsAsync((accepted, "message"));
            var http = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", sub), new Claim("unique_name", Email) }, "test"))
            };
            var controller = new PasswordController(passwords.Object, new RefreshCookie(new RefreshCookieSettings()))
            {
                ControllerContext = new ControllerContext { HttpContext = http }
            };

            var answer = await controller.ChangePassword(new ChangePasswordDto { CurrentPassword = "old", NewPassword = "new" });

            Assert.Equal(status, ((ObjectResult)answer).StatusCode);
            Assert.Equal(status == 200, http.Response.Headers.SetCookie.ToString().Contains(RefreshCookie.Name));
        }

        [Theory]
        [InlineData(typeof(PasswordController), nameof(PasswordController.ChangePassword), LoginRateLimit.PolicyName)]
        [InlineData(typeof(PasswordResetController), nameof(PasswordResetController.ResetPassword), LoginRateLimit.PolicyName)]
        [InlineData(typeof(PasswordResetController), nameof(PasswordResetController.ForgotPassword), AccountEmailRateLimit.PolicyName)]
        public void EveryPasswordEndpoint_IsLimitedPerIp(Type controller, string action, string policy)
        {
            var limit = controller.GetMethod(action)!.GetCustomAttributes(typeof(EnableRateLimitingAttribute), false);
            Assert.Equal(policy, Assert.IsType<EnableRateLimitingAttribute>(Assert.Single(limit)).PolicyName);
        }

        [Fact]
        public async Task ADeactivatedLogin_StaysDeactivated()
        {
            var token = await TokenFromEmail();
            User.LockoutEnd = DateTimeOffset.MaxValue; // what UserAccountAdmin.SetActiveAsync stores
            _emailBody = null;

            await _service.RequestAsync(Email);

            Assert.Null(_emailBody);
            Assert.Equal((false, PasswordResetService.InvalidLinkMessage), await _service.ResetAsync(7, token, NewPassword));
            Assert.Equal(DateTimeOffset.MaxValue, User.LockoutEnd);
        }

        [Fact]
        public async Task TheDemoGuest_AnUnknownAddress_AndAFourthEmail_SendNothing()
        {
            await _service.RequestAsync("nobody@example.test");
            _emails.Setup(e => e.CountRecentAsync(Email, PasswordResetEmail.Type, It.IsAny<TimeSpan>())).ReturnsAsync(3);
            await _service.RequestAsync(Email);
            _emails.Setup(e => e.CountRecentAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan>())).ReturnsAsync(0);
            User.Email = "guest@example.test";
            User.NormalizedEmail = "GUEST@EXAMPLE.TEST";
            await _service.RequestAsync("guest@example.test");

            Assert.Null(_emailBody);
        }

        [Fact]
        public async Task AnOldAccount_WithoutNormalizedEmailOrStamps_CanBeReset()
        {
            User.NormalizedEmail = null;
            User.SecurityStamp = null;
            DocumentsFound(new BsonDocument("_id", 7));
            _documents.Setup(c => c.UpdateOneAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<UpdateDefinition<BsonDocument>>(),
                    It.IsAny<UpdateOptions>(), It.IsAny<CancellationToken>()))
                .Callback(() => User.SecurityStamp ??= "added")
                .ReturnsAsync(new UpdateResult.Acknowledged(1, 1, null));

            Assert.True((await _service.ResetAsync(7, await TokenFromEmail(), NewPassword)).success);

            Assert.True(await PasswordIs(NewPassword));
            Assert.Equal(Email.ToUpperInvariant(), User.NormalizedEmail); // Identity finds the account by itself from now on
        }

        [Fact]
        public async Task ForgotPassword_AnswersBeforeTheAddressIsLookedUp_AndTheSameForEveryAddress()
        {
            var lookedUp = new List<string>();
            var hold = new TaskCompletionSource();
            var both = new TaskCompletionSource();
            var passwords = new Mock<IPasswordResetService>();
            passwords.Setup(p => p.RequestAsync(It.IsAny<string>())).Returns(async (string email) =>
            {
                await hold.Task;
                lookedUp.Add(email);
                if (lookedUp.Count == 2) both.SetResult();
                throw new Exception("a failure must not stop the next request");
            });
            await using var provider = new ServiceCollection().AddScoped(_ => passwords.Object).BuildServiceProvider();
            using var requests = new PasswordResetRequests(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<PasswordResetRequests>.Instance);
            await requests.StartAsync(default);
            var controller = new PasswordResetController(passwords.Object, requests);

            var known = Assert.IsType<OkObjectResult>(controller.ForgotPassword(new ForgotPasswordDto { Email = Email }));
            var unknown = Assert.IsType<OkObjectResult>(controller.ForgotPassword(new ForgotPasswordDto { Email = "nobody@example.test" }));

            Assert.Empty(lookedUp);
            Assert.Equal(known.Value!.ToString(), unknown.Value!.ToString());
            hold.SetResult();
            await both.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(new[] { Email, "nobody@example.test" }, lookedUp);
            await requests.StopAsync(default);
        }

        [Fact]
        public async Task TheEndpoint_AnswersBadRequest_ForABadLink()
        {
            var answer = await new PasswordResetController(_service, Mock.Of<IPasswordResetRequests>())
                .ResetPassword(new ResetPasswordDto { UserId = 8, Token = "YWJj", NewPassword = NewPassword });

            Assert.Contains(PasswordResetService.InvalidLinkMessage, Assert.IsType<BadRequestObjectResult>(answer).Value!.ToString());
        }

        [Fact]
        public void TheUsername_IsEncodedInTheEmail() =>
            Assert.DoesNotContain("<script>", PasswordResetEmail.BuildHtml("<script>", "https://app.example"));

        /// <summary>Holds one user. Every read gives the same object, so what a test sees is what was last set on it.</summary>
        private sealed class OneUserStore : IUserPasswordStore<ApplicationUserIdentity>, IUserEmailStore<ApplicationUserIdentity>,
            IUserSecurityStampStore<ApplicationUserIdentity>
        {
            public ApplicationUserIdentity User { get; } = new()
            {
                Id = 7, UserName = "owner", NormalizedUserName = "OWNER", Email = Email, NormalizedEmail = Email.ToUpperInvariant(),
                EmailConfirmed = true, SecurityStamp = "stamp"
            };
            public int Saves { get; private set; }

            private static Task Do(Action change) { change(); return Task.CompletedTask; }
            private Task<ApplicationUserIdentity?> If(bool match) => Task.FromResult(match ? User : null);

            public Task<IdentityResult> UpdateAsync(ApplicationUserIdentity user, CancellationToken ct) { Saves++; return Task.FromResult(IdentityResult.Success); }
            public Task<ApplicationUserIdentity?> FindByIdAsync(string id, CancellationToken ct) => If(id == "7");
            public Task<ApplicationUserIdentity?> FindByNameAsync(string name, CancellationToken ct) => If(name == User.NormalizedUserName);
            public Task<ApplicationUserIdentity?> FindByEmailAsync(string email, CancellationToken ct) => If(email == User.NormalizedEmail);
            public Task<string> GetUserIdAsync(ApplicationUserIdentity user, CancellationToken ct) => Task.FromResult(user.Id.ToString());
            public Task<string?> GetUserNameAsync(ApplicationUserIdentity user, CancellationToken ct) => Task.FromResult(user.UserName);
            public Task SetUserNameAsync(ApplicationUserIdentity user, string? v, CancellationToken ct) => Do(() => user.UserName = v);
            public Task<string?> GetNormalizedUserNameAsync(ApplicationUserIdentity user, CancellationToken ct) => Task.FromResult(user.NormalizedUserName);
            public Task SetNormalizedUserNameAsync(ApplicationUserIdentity user, string? v, CancellationToken ct) => Do(() => user.NormalizedUserName = v);
            public Task<string?> GetPasswordHashAsync(ApplicationUserIdentity user, CancellationToken ct) => Task.FromResult(user.PasswordHash);
            public Task SetPasswordHashAsync(ApplicationUserIdentity user, string? v, CancellationToken ct) => Do(() => user.PasswordHash = v);
            public Task<bool> HasPasswordAsync(ApplicationUserIdentity user, CancellationToken ct) => Task.FromResult(user.PasswordHash != null);
            public Task<string?> GetEmailAsync(ApplicationUserIdentity user, CancellationToken ct) => Task.FromResult(user.Email);
            public Task SetEmailAsync(ApplicationUserIdentity user, string? v, CancellationToken ct) => Do(() => user.Email = v);
            public Task<bool> GetEmailConfirmedAsync(ApplicationUserIdentity user, CancellationToken ct) => Task.FromResult(user.EmailConfirmed);
            public Task SetEmailConfirmedAsync(ApplicationUserIdentity user, bool v, CancellationToken ct) => Do(() => user.EmailConfirmed = v);
            public Task<string?> GetNormalizedEmailAsync(ApplicationUserIdentity user, CancellationToken ct) => Task.FromResult(user.NormalizedEmail);
            public Task SetNormalizedEmailAsync(ApplicationUserIdentity user, string? v, CancellationToken ct) => Do(() => user.NormalizedEmail = v);
            public Task<string?> GetSecurityStampAsync(ApplicationUserIdentity user, CancellationToken ct) => Task.FromResult(user.SecurityStamp);
            public Task SetSecurityStampAsync(ApplicationUserIdentity user, string v, CancellationToken ct) => Do(() => user.SecurityStamp = v);
            public Task<IdentityResult> CreateAsync(ApplicationUserIdentity user, CancellationToken ct) => throw new NotSupportedException();
            public Task<IdentityResult> DeleteAsync(ApplicationUserIdentity user, CancellationToken ct) => throw new NotSupportedException();
            public void Dispose() { }
        }
    }
}
