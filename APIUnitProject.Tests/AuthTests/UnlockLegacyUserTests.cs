using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.RefreshTokens;
using PropertyMaster.Infrastructure.Models;

namespace APIUnitProject.Tests.AuthTests
{
    /// <summary>
    /// Old accounts have no security stamp, and Identity refuses to save a user without one. Uses the real UserManager,
    /// because that check is Identity's own.
    /// </summary>
    public class UnlockLegacyUserTests
    {
        private readonly ApplicationUserIdentity _user = new() { Id = 7, UserName = "old", LockoutEnabled = true };
        private readonly Mock<IUserStore<ApplicationUserIdentity>> _store = new();
        private readonly UserAccountAdmin _admin;

        public UnlockLegacyUserTests()
        {
            _store.Setup(s => s.FindByIdAsync("7", It.IsAny<CancellationToken>())).ReturnsAsync(_user);
            _store.Setup(s => s.UpdateAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(IdentityResult.Success);

            var stamps = _store.As<IUserSecurityStampStore<ApplicationUserIdentity>>();
            stamps.Setup(s => s.GetSecurityStampAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(() => _user.SecurityStamp);

            var lockout = _store.As<IUserLockoutStore<ApplicationUserIdentity>>();
            lockout.Setup(s => s.GetLockoutEnabledAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(() => _user.LockoutEnabled);
            lockout.Setup(s => s.GetAccessFailedCountAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(() => _user.AccessFailedCount);
            lockout.Setup(s => s.SetLockoutEndDateAsync(_user, It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()))
                .Callback<ApplicationUserIdentity, DateTimeOffset?, CancellationToken>((u, end, _) => u.LockoutEnd = end)
                .Returns(Task.CompletedTask);
            lockout.Setup(s => s.ResetAccessFailedCountAsync(_user, It.IsAny<CancellationToken>()))
                .Callback(() => _user.AccessFailedCount = 0).Returns(Task.CompletedTask);

            var users = new UserManager<ApplicationUserIdentity>(_store.Object, null!, null!, null!, null!, null!, null!, null!,
                NullLogger<UserManager<ApplicationUserIdentity>>.Instance);
            _admin = new UserAccountAdmin(users, Mock.Of<IUserService>(), Mock.Of<IDeactivatedAccountCheck>(),
                NullLogger<UserAccountAdmin>.Instance, Mock.Of<IRefreshTokenService>(), Mock.Of<PropertyMaster.Infrastructure.Authentication.TwoFactor.ITwoFactorService>());
        }

        [Fact]
        public async Task Activate_UnlocksAUserWithoutASecurityStamp()
        {
            _user.SecurityStamp = null;
            _user.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);
            _user.AccessFailedCount = 3;

            await _admin.SetActiveAsync(7, true);

            Assert.Null(_user.LockoutEnd);
            Assert.Equal(0, _user.AccessFailedCount);
            Assert.False(string.IsNullOrEmpty(_user.SecurityStamp));
        }

        [Fact]
        public async Task Activate_KeepsAnExistingSecurityStamp_SoOpenSessionsGoOn()
        {
            _user.SecurityStamp = "stamp";
            _user.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);

            await _admin.SetActiveAsync(7, true);

            Assert.Null(_user.LockoutEnd);
            Assert.Equal("stamp", _user.SecurityStamp);
        }

        [Fact]
        public async Task Deactivate_WorksForAUserWithoutASecurityStamp()
        {
            _user.SecurityStamp = null;

            await _admin.SetActiveAsync(7, false);

            Assert.Equal(DateTimeOffset.MaxValue, _user.LockoutEnd);
        }
    }
}
