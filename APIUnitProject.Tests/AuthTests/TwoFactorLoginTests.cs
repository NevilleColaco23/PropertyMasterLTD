using System.Security.Claims;
using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application.DatabaseBackups;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Infrastructure.API.V1;
using PropertyMaster.Infrastructure.Authentication;
using PropertyMaster.Infrastructure.Authentication.ApiTokens;
using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.External.Services;
using PropertyMaster.Infrastructure.Authentication.Models.Dtos;
using PropertyMaster.Infrastructure.Authentication.RefreshTokens;
using PropertyMaster.Infrastructure.Authentication.TwoFactor;
using PropertyMaster.Infrastructure.Models;
using PropertyMaster.Infrastructure.Services;
using PropertyMaster.WebApi.API.V1;
using PropertyMaster.WebApi.Authentication.Dtos;

namespace APIUnitProject.Tests.AuthTests
{
    /// <summary>
    /// Password logins of a user with two-step login on: the real UserService and two-step service over one user. Every
    /// rule must hold for accounts Identity finds and for old ones it doesn't.
    /// </summary>
    public class TwoFactorLoginTests
    {
        private const string Email = "owner@example.test";
        private const string Password = "right-passw0rd";

        private readonly TwoFactorHarness _h = new();
        private readonly Mock<UserManager<ApplicationUserIdentity>> _users;
        private readonly Mock<ITokenService> _tokens = new();
        private readonly Mock<IRefreshTokenService> _sessions = new();
        private readonly ActivityDetails _activity = new();
        private readonly ListLogger<UserService> _log = new();
        private readonly UserService _service;
        private ApplicationUserIdentity User => _h.User;

        public TwoFactorLoginTests()
        {
            var options = new IdentityOptions();
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            _users = new Mock<UserManager<ApplicationUserIdentity>>(Mock.Of<IUserStore<ApplicationUserIdentity>>(), Options.Create(options),
                new PasswordHasher<ApplicationUserIdentity>(), null!, null!, null!, null!, null!, null!);
            User.PasswordHash = new PasswordHasher<ApplicationUserIdentity>().HashPassword(User, Password);
            _users.Setup(m => m.FindByIdAsync("7")).ReturnsAsync(User);
            _users.Setup(m => m.CheckPasswordAsync(User, It.IsAny<string>())).ReturnsAsync((ApplicationUserIdentity _, string p) => p == Password);
            _tokens.Setup(t => t.CreateAuthenticationToken("7", Email, It.IsAny<IEnumerable<(string, string)>>()))
                .Returns(new TokenModel("Bearer", "the-access-token", DateTime.UtcNow.AddMinutes(15)));
            _sessions.Setup(s => s.IssueAsync(It.IsAny<SignInData>(), It.IsAny<string?>()))
                .ReturnsAsync(new IssuedRefreshToken("the-refresh-token", DateTime.UtcNow.AddDays(7)));

            var signIn = new Mock<SignInManager<ApplicationUserIdentity>>(_users.Object, Mock.Of<IHttpContextAccessor>(),
                Mock.Of<IUserClaimsPrincipalFactory<ApplicationUserIdentity>>(), null!, null!, null!, null!);
            // Identity clears the count for a right password
            signIn.Setup(s => s.CheckPasswordSignInAsync(User, Password, true)).Callback(() => User.AccessFailedCount = 0)
                .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Success);

            var db = new Mock<IMongoDatabase>();
            db.Setup(d => d.GetCollection<ApplicationUserIdentity>("Users", null)).Returns(UsersCollection());
            _service = new UserService(_users.Object, signIn.Object, _tokens.Object, Mock.Of<IMediator>(), _log, Mock.Of<IEmailQueueService>(),
                db.Object, Mock.Of<IDemoPropertyService>(), new ConfigurationBuilder().Build(), _h.Service);
        }

        private IMongoCollection<ApplicationUserIdentity> UsersCollection()
        {
            var users = new Mock<IMongoCollection<ApplicationUserIdentity>>();
            users.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<ApplicationUserIdentity>>(),
                It.IsAny<FindOptions<ApplicationUserIdentity, ApplicationUserIdentity>>(), It.IsAny<CancellationToken>())).ReturnsAsync(() =>
                {
                    var cursor = new Mock<IAsyncCursor<ApplicationUserIdentity>>();
                    cursor.SetupSequence(c => c.MoveNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);
                    cursor.Setup(c => c.Current).Returns(new[] { User });
                    return cursor.Object;
                });
            users.Setup(c => c.UpdateOneAsync(It.IsAny<FilterDefinition<ApplicationUserIdentity>>(), It.IsAny<UpdateDefinition<ApplicationUserIdentity>>(),
                    It.IsAny<UpdateOptions>(), It.IsAny<CancellationToken>()))
                .Callback<FilterDefinition<ApplicationUserIdentity>, UpdateDefinition<ApplicationUserIdentity>, UpdateOptions, CancellationToken>((_, u, _, _) => Apply(u))
                .ReturnsAsync(new UpdateResult.Acknowledged(1, 1, null));
            users.Setup(c => c.FindOneAndUpdateAsync(It.IsAny<FilterDefinition<ApplicationUserIdentity>>(), It.IsAny<UpdateDefinition<ApplicationUserIdentity>>(),
                    It.IsAny<FindOneAndUpdateOptions<ApplicationUserIdentity, ApplicationUserIdentity>>(), It.IsAny<CancellationToken>()))
                .Callback<FilterDefinition<ApplicationUserIdentity>, UpdateDefinition<ApplicationUserIdentity>,
                    FindOneAndUpdateOptions<ApplicationUserIdentity, ApplicationUserIdentity>, CancellationToken>((_, u, _, _) => Apply(u))
                .ReturnsAsync(() => User);
            return users.Object;
        }

        private void Apply(UpdateDefinition<ApplicationUserIdentity> update)
        {
            var change = update.Render(BsonSerializer.LookupSerializer<ApplicationUserIdentity>(), BsonSerializer.SerializerRegistry).AsBsonDocument;
            if (change.TryGetValue("$inc", out var inc)) User.AccessFailedCount += inc["AccessFailedCount"].ToInt32();
            if (!change.TryGetValue("$set", out var set)) return;
            if (set.AsBsonDocument.TryGetValue("AccessFailedCount", out var count)) User.AccessFailedCount = count.ToInt32();
            if (set.AsBsonDocument.TryGetValue("LockoutEnd", out var end)) User.LockoutEnd = new DateTimeOffset(end.AsBsonArray[0].ToInt64(), TimeSpan.Zero);
        }

        /// <summary>Old accounts are not found by Identity, and can miss the security stamp.</summary>
        private void Account(bool old)
        {
            if (old) User.SecurityStamp = null;
            else _users.Setup(m => m.FindByEmailAsync(Email)).ReturnsAsync(User);
        }

        private async Task<string> Ticket()
        {
            var (result, data) = await _service.SignIn(Email, Password);
            Assert.Equal(MySignInResult.TwoFactorRequired, result);
            Assert.Null(data!.Token);
            return data.TwoFactorTicket!;
        }

        private AccountController Controller() => new(_service, Mock.Of<IExternalSignInService>(), new ConfigurationBuilder().Build(), _sessions.Object,
            new RefreshCookie(new RefreshCookieSettings()), activity: _activity)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        private static LoginDto Login => new() { Username = Email, Password = Password };

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task TheRightPassword_GivesNoTokenAndNoCookie_UntilTheCode(bool old)
        {
            Account(old);
            await _h.SwitchOn();
            var controller = Controller();

            var first = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>((await controller.Login(Login)).Result).Value);

            Assert.Contains("\"TwoFactorRequired\":true", first);
            Assert.DoesNotContain("token", first, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(controller.Response.Headers.SetCookie.ToString());
            _tokens.VerifyNoOtherCalls();
            _sessions.VerifyNoOtherCalls();
            Assert.Equal("passed the password step of their login; the two-step code comes next", _activity.Sentence(true)); // not "logged in"

            var ticket = JsonDocument.Parse(first).RootElement.GetProperty("Ticket").GetString()!;
            var second = await controller.LoginTwoFactor(new TwoFactorLoginDto { Ticket = ticket, Code = _h.Code() });

            Assert.Equal("the-access-token", Assert.IsType<LoginResponseDto>(Assert.IsType<OkObjectResult>(second.Result).Value).AccessToken);
            Assert.StartsWith("pm_refresh=the-refresh-token;", controller.Response.Headers.SetCookie.ToString());
            Assert.Equal("owner", _activity.ActingUser);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task WithoutTwoStepLogin_NothingChanges(bool old)
        {
            Account(old);
            Assert.Equal(MySignInResult.Success, (await _service.SignIn(Email, Password)).result);
            await _h.Service.StartSetupAsync(User); // a setup that was not finished doesn't count
            Assert.Equal(MySignInResult.Success, (await _service.SignIn(Email, Password)).result);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task WrongPasswordsAndCodes_ShareOneCount_WhichTheRightPasswordDoesNotClear(bool old)
        {
            Account(old);
            await _h.SwitchOn();

            Assert.Equal(MySignInResult.Failed, (await _service.SignIn(Email, "wrong")).result);
            Assert.Equal(MySignInResult.Failed, (await _service.SignIn(Email, "wrong")).result);
            for (var i = 0; i < 2; i++)
                Assert.Equal(MySignInResult.TwoFactorWrongCode, (await _service.SignInWithCodeAsync(await Ticket(), _h.WrongCode())).result);
            Assert.Equal(4, User.AccessFailedCount);
            Assert.Equal(MySignInResult.LockedOut, (await _service.SignInWithCodeAsync(await Ticket(), _h.WrongCode())).result);

            Assert.Equal(MySignInResult.LockedOut, (await _service.SignIn(Email, Password)).result);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task WrongPasswords_StillLock(bool old)
        {
            Account(old);
            await _h.SwitchOn();
            for (var i = 0; i < 4; i++) Assert.Equal(MySignInResult.Failed, (await _service.SignIn(Email, "wrong")).result);
            Assert.Equal(MySignInResult.LockedOut, (await _service.SignIn(Email, "wrong")).result);
        }

        [Fact]
        public async Task ATicket_WorksForOneLogin()
        {
            Account(false);
            var codes = await _h.SwitchOn();
            var ticket = await Ticket();
            Assert.Equal(MySignInResult.TwoFactorWrongCode, (await _service.SignInWithCodeAsync(ticket, _h.WrongCode())).result);
            Assert.Equal(MySignInResult.Success, (await _service.SignInWithCodeAsync(ticket, codes[0])).result);
            Assert.Equal(MySignInResult.TwoFactorExpired, (await _service.SignInWithCodeAsync(ticket, codes[1])).result);
        }

        [Theory]
        [InlineData("locked", MySignInResult.LockedOut)]
        [InlineData("deactivated", MySignInResult.LockedOut)]
        [InlineData("not activated", MySignInResult.NotAllowed)]
        [InlineData("password changed", MySignInResult.TwoFactorExpired)]
        [InlineData("switched off", MySignInResult.TwoFactorExpired)]
        [InlineData("too late", MySignInResult.TwoFactorExpired)]
        [InlineData("deleted", MySignInResult.TwoFactorExpired)]
        public async Task TheCodeStep_ChecksTheAccountAgain(string change, MySignInResult expected)
        {
            Account(false);
            await _h.SwitchOn();
            var ticket = await Ticket();
            var code = _h.Code();
            if (change == "locked") User.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(5);
            if (change == "deactivated") User.LockoutEnd = DateTimeOffset.MaxValue;
            if (change == "not activated") User.EmailConfirmed = false;
            if (change == "password changed") User.SecurityStamp = "new";
            if (change == "switched off") await _h.Service.TurnOffAsync(7);
            if (change == "too late") _h.Clock.Advance(TimeSpan.FromMinutes(5));
            if (change == "deleted") _users.Setup(m => m.FindByIdAsync("7")).ReturnsAsync((ApplicationUserIdentity?)null);

            Assert.Equal((expected, null), await _service.SignInWithCodeAsync(ticket, code));
            _tokens.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task WithoutTheSecret_TheCodeIsStillAskedFor_AndARecoveryCodeWorks()
        {
            Account(false);
            var codes = await _h.SwitchOn();
            var other = _h.With(null);
            var service = new UserService(_users.Object, null!, _tokens.Object, Mock.Of<IMediator>(), _log, Mock.Of<IEmailQueueService>(),
                Mock.Of<IMongoDatabase>(), Mock.Of<IDemoPropertyService>(), new ConfigurationBuilder().Build(), other);

            var (result, data) = await service.SignIn(Email, Password);

            Assert.Equal(MySignInResult.TwoFactorRequired, result);
            Assert.Equal(MySignInResult.TwoFactorAppCodesUnavailable, (await service.SignInWithCodeAsync(data!.TwoFactorTicket, _h.Code())).result);
            Assert.Equal(MySignInResult.Success, (await service.SignInWithCodeAsync(data.TwoFactorTicket, codes[0])).result);
        }

        [Fact]
        public async Task TheOAuth2Endpoint_NeedsTheCodeToo()
        {
            Account(false);
            await _h.SwitchOn();
            var controller = Controller();

            var refused = Assert.IsType<UnauthorizedObjectResult>((await controller.LoginForm(Login)).Result);
            Assert.Contains("two_factor_required", JsonSerializer.Serialize(refused.Value));
            Assert.IsType<UnauthorizedResult>((await controller.LoginForm(Login, _h.WrongCode())).Result);
            _tokens.VerifyNoOtherCalls();

            var accepted = Assert.IsType<OkObjectResult>((await controller.LoginForm(Login, _h.Code())).Result);
            Assert.Equal("the-access-token", Assert.IsType<OAuth2TokenResponseDto>(accepted.Value).AccessToken);
        }

        [Theory]
        [InlineData(MySignInResult.TwoFactorWrongCode, 400)]
        [InlineData(MySignInResult.TwoFactorExpired, 400)]
        [InlineData(MySignInResult.TwoFactorAppCodesUnavailable, 400)]
        [InlineData(MySignInResult.LockedOut, 403)]
        public async Task AFailedCodeStep_SaysWhy_AndSignsNobodyIn(MySignInResult result, int status)
        {
            var users = new Mock<IUserService>();
            users.Setup(u => u.SignInWithCodeAsync("t", "c")).ReturnsAsync((result, null));
            var controller = new AccountController(users.Object, Mock.Of<IExternalSignInService>(), new ConfigurationBuilder().Build(), _sessions.Object,
                new RefreshCookie(new RefreshCookieSettings())) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

            var answer = (ObjectResult)(await controller.LoginTwoFactor(new TwoFactorLoginDto { Ticket = "t", Code = "c" })).Result!;

            Assert.Equal(status, answer.StatusCode);
            Assert.Contains("message", answer.Value!.ToString());
            _sessions.VerifyNoOtherCalls();
        }

        // ----- Actions that ask a signed-in user for the password: the password alone is right there -----

        private ControllerContext SignedIn() => new()
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim("sub", "7"), new Claim(ClaimTypes.NameIdentifier, "7"), new Claim("unique_name", Email)
                }, "test"))
            }
        };

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AnApiToken_NeedsOnlyThePassword(bool old)
        {
            Account(old);
            await _h.SwitchOn();
            var tokens = new Mock<IApiTokenService>();
            tokens.Setup(t => t.IssueAsync(7, Email, "Tool", 30, It.IsAny<string?>())).ReturnsAsync(new IssuedApiToken("id", "Tool", "jwt", DateTime.UtcNow));
            var controller = new ApiTokensController(tokens.Object, _service, Mock.Of<ISystemAdminStore>()) { ControllerContext = SignedIn() };

            Assert.IsType<OkObjectResult>(await controller.Create(new CreateApiTokenRequest { Name = "Tool", ExpiresInDays = 30, Password = Password }));
            Assert.Equal(403, ((ObjectResult)await controller.Create(new CreateApiTokenRequest { Name = "Tool", Password = "wrong" })).StatusCode);
        }

        [Fact]
        public async Task ADatabaseBackup_NeedsOnlyThePassword()
        {
            Account(false);
            await _h.SwitchOn();
            var admins = new Mock<ISystemAdminStore>();
            admins.Setup(a => a.IsSystemAdminAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            var mediator = new Mock<IMediator>();
            mediator.Setup(m => m.Send(It.IsAny<CreateDatabaseBackupCommand>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new DatabaseBackupFile(new MemoryStream(), "x.pmbackup"));
            var controller = new DatabaseBackupController(mediator.Object, admins.Object, _service, Mock.Of<IDatabaseBackup>(b => b.IsConfigured),
                new BackupSettings("key", null)) { ControllerContext = SignedIn() };

            Assert.IsType<FileStreamResult>(await controller.Create(new DatabaseBackupController.BackupBody(Password), default));
            Assert.Equal(403, ((ObjectResult)await controller.Create(new DatabaseBackupController.BackupBody("wrong"), default)).StatusCode);
        }

        [Fact]
        public async Task ChangingThePassword_NeedsOnlyThePassword_AndLeavesTwoStepLoginOn()
        {
            Account(false);
            await _h.SwitchOn();
            _users.Setup(m => m.ChangePasswordAsync(User, Password, "new-passw0rd")).ReturnsAsync(IdentityResult.Success);
            var documents = new Mock<IMongoCollection<BsonDocument>>();
            documents.Setup(c => c.UpdateOneAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<UpdateDefinition<BsonDocument>>(),
                It.IsAny<UpdateOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UpdateResult.Acknowledged(0, 0, null));
            var db = new Mock<IMongoDatabase>();
            db.Setup(d => d.GetCollection<BsonDocument>("Users", null)).Returns(documents.Object);
            var passwords = new PasswordResetService(_users.Object, db.Object, Mock.Of<IEmailQueueService>(), _sessions.Object, Mock.Of<IApiTokenService>(),
                _service, new ConfigurationBuilder().Build(), new ListLogger<PasswordResetService>());

            Assert.False((await passwords.ChangeAsync(7, Email, "wrong", "new-passw0rd")).success);
            Assert.True((await passwords.ChangeAsync(7, Email, Password, "new-passw0rd")).success);
            Assert.True(await _h.Service.IsEnabledAsync(7));
        }

        [Fact]
        public async Task ARefreshedSession_IsNotAskedForACode()
        {
            var before = (await RefreshStamp(), 0);
            await _h.SwitchOn();
            Assert.Equal(before.Item1, await RefreshStamp()); // the same stamp, so open sessions go on

            async Task<string?> RefreshStamp() => (await _service.RefreshSignInAsync(7))!.SecurityStamp;
        }

        [Fact]
        public async Task TheLog_HoldsNoCodeAndNoTicket()
        {
            Account(false);
            var codes = await _h.SwitchOn();
            var ticket = await Ticket();
            var wrong = _h.WrongCode();
            await _service.SignInWithCodeAsync(ticket, wrong);
            await _service.SignInWithCodeAsync(ticket, codes[0]);

            var log = string.Join("\n", _log.Lines.Concat(_h.Log.Lines));
            Assert.All(new[] { ticket, wrong, codes[0] }, s => Assert.DoesNotContain(s, log));
        }
    }
}
