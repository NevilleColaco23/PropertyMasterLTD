using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Models;
using PropertyMaster.Infrastructure.Services;
using System.Text;

namespace APIUnitProject.Tests.AuthTests
{
    /// <summary>The activation link: a link that doesn't work gets one message, whether or not the account exists.</summary>
    public class ConfirmEmailTests
    {
        private const string GoodToken = "good token";

        private readonly Mock<UserManager<ApplicationUserIdentity>> _users;
        private readonly ApplicationUserIdentity _user = new() { Id = 7, Email = "new@example.test" };
        private readonly UserService _service;

        public ConfirmEmailTests()
        {
            _users = new Mock<UserManager<ApplicationUserIdentity>>(Mock.Of<IUserStore<ApplicationUserIdentity>>(),
                Options.Create(new IdentityOptions()), null!, null!, null!, null!, null!, null!, null!);
            _users.Setup(u => u.FindByIdAsync("7")).ReturnsAsync(_user);
            _users.Setup(u => u.ConfirmEmailAsync(_user, It.IsAny<string>())).ReturnsAsync((ApplicationUserIdentity _, string token) =>
                token == GoodToken ? IdentityResult.Success : IdentityResult.Failed(new IdentityError { Description = "Invalid token." }));
            _users.Setup(u => u.VerifyUserTokenAsync(_user, It.IsAny<string>(), "EmailConfirmation", It.IsAny<string>()))
                .ReturnsAsync((ApplicationUserIdentity _, string _, string _, string token) => token == GoodToken);
            var signIn = new Mock<SignInManager<ApplicationUserIdentity>>(_users.Object, Mock.Of<IHttpContextAccessor>(),
                Mock.Of<IUserClaimsPrincipalFactory<ApplicationUserIdentity>>(), null!, null!, null!, null!);
            _service = new UserService(_users.Object, signIn.Object, Mock.Of<ITokenService>(), Mock.Of<IMediator>(), NullLogger<UserService>.Instance,
                Mock.Of<IEmailQueueService>(), Mock.Of<IMongoDatabase>(), Mock.Of<IDemoPropertyService>(), new ConfigurationBuilder().Build(), Mock.Of<PropertyMaster.Infrastructure.Authentication.TwoFactor.ITwoFactorService>());
        }

        private static string InLink(string token) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(token)).Replace("+", "-").Replace("/", "_").TrimEnd('=');

        [Theory]
        [InlineData(false)]
        [InlineData(true)]   // the link was opened twice
        public async Task AValidLink_Works(bool alreadyConfirmed)
        {
            _user.EmailConfirmed = alreadyConfirmed;
            Assert.True((await _service.ConfirmEmail(7, InLink(GoodToken))).success);
        }

        [Fact]
        public async Task EveryLinkThatDoesNotWork_GetsTheSameAnswer()
        {
            var answers = new List<(bool, string)>
            {
                await _service.ConfirmEmail(99, InLink("x")),       // no such user
                await _service.ConfirmEmail(7, InLink("x")),        // wrong or expired
                await _service.ConfirmEmail(7, "%%% not base64")
            };
            _user.EmailConfirmed = true;
            answers.Add(await _service.ConfirmEmail(7, InLink("x")));

            Assert.Equal((false, UserService.InvalidActivationLinkMessage), Assert.Single(answers.Distinct()));
        }
    }
}
