using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Models;
using PropertyMaster.Infrastructure.Services;

namespace APIUnitProject.Tests.AuthTests
{
    /// <summary>Creating an API token asks for the password again: it must be the right one, for the right user.</summary>
    public class ConfirmPasswordTests
    {
        private const string Email = "owner@example.test";

        private readonly Mock<UserManager<ApplicationUserIdentity>> _userManager;
        private readonly Mock<SignInManager<ApplicationUserIdentity>> _signInManager;
        private readonly UserService _service;

        public ConfirmPasswordTests()
        {
            _userManager = new Mock<UserManager<ApplicationUserIdentity>>(
                Mock.Of<IUserStore<ApplicationUserIdentity>>(), null!, new PasswordHasher<ApplicationUserIdentity>(),
                null!, null!, null!, null!, null!, null!);
            _signInManager = new Mock<SignInManager<ApplicationUserIdentity>>(
                _userManager.Object, Mock.Of<IHttpContextAccessor>(), Mock.Of<IUserClaimsPrincipalFactory<ApplicationUserIdentity>>(),
                null!, null!, null!, null!);

            _service = new UserService(_userManager.Object, _signInManager.Object, Mock.Of<ITokenService>(), Mock.Of<IMediator>(),
                NullLogger<UserService>.Instance, Mock.Of<IEmailQueueService>(), Mock.Of<IMongoDatabase>(),
                Mock.Of<IDemoPropertyService>(), new ConfigurationBuilder().Build(), Mock.Of<PropertyMaster.Infrastructure.Authentication.TwoFactor.ITwoFactorService>());
        }

        private void UserWithPasswordResult(Microsoft.AspNetCore.Identity.SignInResult result)
        {
            var user = new ApplicationUserIdentity { Id = 7, UserName = "owner", Email = Email, EmailConfirmed = true };
            _userManager.Setup(m => m.FindByEmailAsync(Email)).ReturnsAsync(user);
            _signInManager.Setup(s => s.CheckPasswordSignInAsync(user, "right-password", true)).ReturnsAsync(result);
            _signInManager.Setup(s => s.CheckPasswordSignInAsync(user, It.Is<string>(p => p != "right-password"), true))
                          .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);
        }

        [Fact]
        public async Task TheRightPasswordForThatUser_IsAccepted()
        {
            UserWithPasswordResult(Microsoft.AspNetCore.Identity.SignInResult.Success);

            Assert.True(await _service.ConfirmPasswordAsync(7, Email, "right-password"));
        }

        [Fact]
        public async Task AWrongPassword_IsRefused_AndCountsTowardsTheLockOut()
        {
            UserWithPasswordResult(Microsoft.AspNetCore.Identity.SignInResult.Success);

            Assert.False(await _service.ConfirmPasswordAsync(7, Email, "wrong"));
            _signInManager.Verify(s => s.CheckPasswordSignInAsync(It.IsAny<ApplicationUserIdentity>(), "wrong", true), Times.Once);
        }

        [Fact]
        public async Task ALockedOutAccount_IsRefused_EvenWithTheRightPassword()
        {
            UserWithPasswordResult(Microsoft.AspNetCore.Identity.SignInResult.LockedOut);

            Assert.False(await _service.ConfirmPasswordAsync(7, Email, "right-password"));
        }

        [Fact]
        public async Task ARightPasswordForAnotherUser_IsRefused()
        {
            UserWithPasswordResult(Microsoft.AspNetCore.Identity.SignInResult.Success);

            // The credentials are user 7's; the caller claims to be user 8
            Assert.False(await _service.ConfirmPasswordAsync(8, Email, "right-password"));
        }

        [Theory]
        [InlineData("", "right-password")]
        [InlineData(Email, "")]
        public async Task AnEmptyNameOrPassword_IsRefused_WithoutLookingAnyoneUp(string username, string password)
        {
            Assert.False(await _service.ConfirmPasswordAsync(7, username, password));
            _userManager.Verify(m => m.FindByEmailAsync(It.IsAny<string>()), Times.Never);
        }
    }
}
