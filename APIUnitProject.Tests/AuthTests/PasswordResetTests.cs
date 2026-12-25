using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Infrastructure.Authentication.ApiTokens;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.RefreshTokens;
using PropertyMaster.Infrastructure.Models;
using PropertyMaster.Infrastructure.Services;
using PropertyMaster.WebApi.API.V1;
using System.Net;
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
            _service = new PasswordResetService(_users, db.Object, _emails.Object, _sessions.Object, _apiTokens.Object, config,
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
        public async Task AReset_ClearsAWrongPasswordLock_AndConfirmsTheEmail()
        {
            User.EmailConfirmed = false;
            User.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);
            User.AccessFailedCount = 3;

            Assert.True((await _service.ResetAsync(7, await TokenFromEmail(), NewPassword)).success);

            Assert.Null(User.LockoutEnd);
            Assert.Equal(0, User.AccessFailedCount);
            Assert.True(User.EmailConfirmed);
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
        public async Task AFailure_IsNotShownToWhoeverAsks()
        {
            _emails.Setup(e => e.CountRecentAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan>())).ThrowsAsync(new Exception("database down"));

            var answer = Assert.IsType<OkObjectResult>(await new PasswordResetController(_service).ForgotPassword(new ForgotPasswordDto { Email = Email }));

            Assert.Contains(PasswordResetController.ForgotPasswordMessage, answer.Value!.ToString());
        }

        [Fact]
        public async Task TheEndpoint_AnswersBadRequest_ForABadLink()
        {
            var answer = await new PasswordResetController(_service)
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
