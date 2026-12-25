using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application.AdminSettings;
using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Models;
using PropertyMaster.Infrastructure.Services;

namespace APIUnitProject.Tests.AuthTests
{
    /// <summary>Lock-out of legacy users (not found through Identity), and the demo guest account, which has its own way in.</summary>
    public class SignInLockoutTests
    {
        private const string Email = "old@example.test";
        private const string Password = "right-password";

        private readonly Mock<UserManager<ApplicationUserIdentity>> _userManager;
        private readonly Mock<SignInManager<ApplicationUserIdentity>> _signInManager;
        private readonly Mock<IMongoCollection<ApplicationUserIdentity>> _users = new();
        private readonly Mock<IAppSettings> _settings = new();
        private readonly UserService _service;
        private readonly ApplicationUserIdentity _user;

        public SignInLockoutTests()
        {
            var options = new IdentityOptions();
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            _userManager = new Mock<UserManager<ApplicationUserIdentity>>(
                Mock.Of<IUserStore<ApplicationUserIdentity>>(), Options.Create(options), new PasswordHasher<ApplicationUserIdentity>(),
                null!, null!, null!, null!, null!, null!);
            _signInManager = new Mock<SignInManager<ApplicationUserIdentity>>(
                _userManager.Object, Mock.Of<IHttpContextAccessor>(), Mock.Of<IUserClaimsPrincipalFactory<ApplicationUserIdentity>>(),
                null!, null!, null!, null!);

            _user = new ApplicationUserIdentity { Id = 7, UserName = "old", Email = Email, EmailConfirmed = true };
            _user.PasswordHash = new PasswordHasher<ApplicationUserIdentity>().HashPassword(_user, Password);

            // One stored user: reads return it, and updates are applied to it
            _users.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<ApplicationUserIdentity>>(),
                    It.IsAny<FindOptions<ApplicationUserIdentity, ApplicationUserIdentity>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() =>
                {
                    var cursor = new Mock<IAsyncCursor<ApplicationUserIdentity>>();
                    cursor.SetupSequence(c => c.MoveNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);
                    cursor.Setup(c => c.Current).Returns(new[] { _user });
                    return cursor.Object;
                });
            _users.Setup(c => c.UpdateOneAsync(It.IsAny<FilterDefinition<ApplicationUserIdentity>>(),
                    It.IsAny<UpdateDefinition<ApplicationUserIdentity>>(), It.IsAny<UpdateOptions>(), It.IsAny<CancellationToken>()))
                .Callback<FilterDefinition<ApplicationUserIdentity>, UpdateDefinition<ApplicationUserIdentity>, UpdateOptions, CancellationToken>(
                    (_, update, _, _) => Apply(update))
                .ReturnsAsync(new UpdateResult.Acknowledged(1, 1, null));
            _users.Setup(c => c.FindOneAndUpdateAsync(It.IsAny<FilterDefinition<ApplicationUserIdentity>>(),
                    It.IsAny<UpdateDefinition<ApplicationUserIdentity>>(),
                    It.IsAny<FindOneAndUpdateOptions<ApplicationUserIdentity, ApplicationUserIdentity>>(), It.IsAny<CancellationToken>()))
                .Callback<FilterDefinition<ApplicationUserIdentity>, UpdateDefinition<ApplicationUserIdentity>,
                    FindOneAndUpdateOptions<ApplicationUserIdentity, ApplicationUserIdentity>, CancellationToken>((_, update, _, _) => Apply(update))
                .ReturnsAsync(() => _user);

            var db = new Mock<IMongoDatabase>();
            db.Setup(d => d.GetCollection<ApplicationUserIdentity>("Users", null)).Returns(_users.Object);

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["GuestSettings:Username"] = "guest@example.test" }).Build();
            _service = new UserService(_userManager.Object, _signInManager.Object, Mock.Of<ITokenService>(), Mock.Of<IMediator>(),
                NullLogger<UserService>.Instance, Mock.Of<IEmailQueueService>(), db.Object, Mock.Of<IDemoPropertyService>(), config,
                Mock.Of<PropertyMaster.Infrastructure.Authentication.TwoFactor.ITwoFactorService>(), _settings.Object);
        }

        private void Apply(UpdateDefinition<ApplicationUserIdentity> update)
        {
            var rendered = update.Render(BsonSerializer.LookupSerializer<ApplicationUserIdentity>(), BsonSerializer.SerializerRegistry).AsBsonDocument;
            if (rendered.TryGetValue("$inc", out var inc)) _user.AccessFailedCount += inc["AccessFailedCount"].ToInt32();
            if (!rendered.TryGetValue("$set", out var set)) return;
            foreach (var field in set.AsBsonDocument)
            {
                if (field.Name == "AccessFailedCount") _user.AccessFailedCount = field.Value.ToInt32();
                else if (field.Name == "LockoutEnabled") _user.LockoutEnabled = field.Value.AsBoolean;
                else if (field.Name == "LockoutEnd") _user.LockoutEnd = field.Value.IsBsonNull ? null : new DateTimeOffset(field.Value.AsBsonArray[0].ToInt64(), TimeSpan.Zero);
                else Assert.Fail($"unexpected change of {field.Name}");
            }
        }

        private async Task<MySignInResult> SignIn(string password) => (await _service.SignIn(Email, password)).result;

        [Fact]
        public async Task LegacyUser_IsLockedForFifteenMinutes_AfterFiveWrongPasswords()
        {
            for (var i = 0; i < 4; i++) Assert.Equal(MySignInResult.Failed, await SignIn("wrong"));
            Assert.Equal(MySignInResult.LockedOut, await SignIn("wrong"));

            Assert.True(_user.LockoutEnabled);
            Assert.InRange(_user.LockoutEnd!.Value - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(15));
            Assert.Equal(MySignInResult.LockedOut, await SignIn(Password)); // the right password does not help while locked
        }

        [Fact]
        public async Task LegacyUser_CanSignInAgain_WhenTheLockHasEnded()
        {
            _user.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(-1);
            Assert.Equal(MySignInResult.Success, await SignIn(Password));
        }

        [Fact]
        public async Task LegacyUser_TheRightPassword_ClearsTheCount()
        {
            for (var i = 0; i < 4; i++) await SignIn("wrong");
            Assert.Equal(MySignInResult.Success, await SignIn(Password));
            Assert.Equal(0, _user.AccessFailedCount);
            Assert.Equal(MySignInResult.Failed, await SignIn("wrong"));
        }

        [Fact]
        public async Task LegacyUser_Deactivated_CannotSignIn()
        {
            _user.LockoutEnd = DateTimeOffset.MaxValue; // what UserAccountAdmin.SetActiveAsync stores
            Assert.Equal(MySignInResult.LockedOut, await SignIn(Password));
            Assert.Equal(0, _user.AccessFailedCount);
        }

        private void GuestIsStored(bool identityUser = true, bool guestLoginOn = true)
        {
            _settings.Setup(s => s.IsEnabledAsync(AppSettingKeys.GuestLoginEnabled, It.IsAny<CancellationToken>())).ReturnsAsync(guestLoginOn);
            _user.Email = "Guest@example.test";
            if (identityUser) _userManager.Setup(m => m.FindByEmailAsync(It.IsAny<string>())).ReturnsAsync(_user);
        }

        [Theory]
        [InlineData(true, Password)]
        [InlineData(true, "wrong")]
        [InlineData(false, Password)]
        [InlineData(false, "wrong")]
        public async Task Guest_IsRefusedBeforeThePasswordCheck_AndNeverLocked(bool identityUser, string password)
        {
            GuestIsStored(identityUser);

            for (var i = 0; i < 6; i++)
                Assert.Equal(MySignInResult.Failed, (await _service.SignIn("guest@example.test", password)).result);

            Assert.Equal(0, _user.AccessFailedCount);
            Assert.Null(_user.LockoutEnd);
            _signInManager.Verify(s => s.CheckPasswordSignInAsync(It.IsAny<ApplicationUserIdentity>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task GuestButton_SignsIn_AlsoWhenTheAccountIsLocked(bool locked)
        {
            GuestIsStored();
            if (locked) _user.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);

            var (result, data) = await _service.SignInGuestAsync("guest@example.test");

            Assert.Equal(MySignInResult.Success, result);
            Assert.Equal("7", data!.UserId);
            Assert.Null(_user.LockoutEnd); // or the session could not be refreshed
        }

        [Fact]
        public async Task GuestButton_IsRefused_WhenDeactivated_SwitchedOff_OrForAnotherAccount()
        {
            GuestIsStored();
            _user.LockoutEnd = DateTimeOffset.MaxValue;
            Assert.Equal(MySignInResult.LockedOut, (await _service.SignInGuestAsync("guest@example.test")).result);

            _user.LockoutEnd = null;
            GuestIsStored(guestLoginOn: false);
            Assert.Equal(MySignInResult.Failed, (await _service.SignInGuestAsync("guest@example.test")).result);

            GuestIsStored();
            _user.Email = Email;
            Assert.Equal(MySignInResult.Failed, (await _service.SignInGuestAsync(Email)).result);
        }

        [Fact]
        public async Task OtherAccounts_AreNotAffected_WhenTheGuestLoginIsOff()
        {
            Assert.Equal(MySignInResult.Success, await SignIn(Password)); // the settings mock answers "off"
        }
    }
}
