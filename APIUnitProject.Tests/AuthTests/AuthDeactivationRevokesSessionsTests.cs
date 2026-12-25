using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.RefreshTokens;
using PropertyMaster.Infrastructure.Models;

namespace APIUnitProject.Tests.AuthTests
{
    public class AuthDeactivationRevokesSessionsTests
    {
        [Theory]
        [InlineData(false, 1)]
        [InlineData(true, 0)]
        public async Task SetActive_RevokesRefreshTokens_OnlyWhenDeactivating(bool active, int expected)
        {
            var users = new Mock<UserManager<ApplicationUserIdentity>>(
                Mock.Of<IUserStore<ApplicationUserIdentity>>(), null!, null!, null!, null!, null!, null!, null!, null!);
            var user = new ApplicationUserIdentity { Id = 7, UserName = "owner" };
            users.Setup(m => m.FindByIdAsync("7")).ReturnsAsync(user);
            users.Setup(m => m.SetLockoutEnabledAsync(user, true)).ReturnsAsync(IdentityResult.Success);
            users.Setup(m => m.SetLockoutEndDateAsync(user, It.IsAny<DateTimeOffset?>())).ReturnsAsync(IdentityResult.Success);
            users.Setup(m => m.ResetAccessFailedCountAsync(user)).ReturnsAsync(IdentityResult.Success);
            var tokens = new Mock<IRefreshTokenService>();
            var admin = new UserAccountAdmin(users.Object, Mock.Of<IUserService>(), Mock.Of<IDeactivatedAccountCheck>(),
                NullLogger<UserAccountAdmin>.Instance, tokens.Object, Mock.Of<PropertyMaster.Infrastructure.Authentication.TwoFactor.ITwoFactorService>());

            await admin.SetActiveAsync(7, active);

            tokens.Verify(t => t.RevokeAllForUserAsync("7"), Times.Exactly(expected));
        }
    }
}
