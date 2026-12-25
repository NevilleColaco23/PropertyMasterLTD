using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Models;
using PropertyMaster.Infrastructure.Services;

namespace APIUnitProject.Tests.EmailTests
{
    /// <summary>Sign-up with an address that already has an account must answer like a new sign-up and tell the owner by email.</summary>
    public class SignUpExistingAccountTests
    {
        private const string Email = "owner@example.com";

        private readonly Mock<UserManager<ApplicationUserIdentity>> _userManager;
        private readonly Mock<IEmailQueueService> _emails = new();
        private readonly UserService _service;

        public SignUpExistingAccountTests()
        {
            _userManager = new Mock<UserManager<ApplicationUserIdentity>>(
                Mock.Of<IUserStore<ApplicationUserIdentity>>(), null!, new PasswordHasher<ApplicationUserIdentity>(),
                null!, null!, null!, null!, null!, null!);

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["FrontendSettings:BaseUrl"] = "https://app.example" })
                .Build();

            _service = new UserService(
                _userManager.Object,
                null!, // SignInManager: not used by SignUp
                Mock.Of<ITokenService>(),
                Mock.Of<IMediator>(),
                NullLogger<UserService>.Instance,
                _emails.Object,
                Mock.Of<IMongoDatabase>(),
                Mock.Of<IDemoPropertyService>(),
                config, Mock.Of<PropertyMaster.Infrastructure.Authentication.TwoFactor.ITwoFactorService>());
        }

        private void ExistingUser(bool confirmed) =>
            _userManager.Setup(m => m.FindByEmailAsync(It.IsAny<string>()))
                .ReturnsAsync(new ApplicationUserIdentity { Id = 7, UserName = "owner", Email = Email, EmailConfirmed = confirmed });

        [Fact]
        public async Task ConfirmedAccount_AnswersSuccess_AndEmailsTheOwner()
        {
            ExistingUser(confirmed: true);

            var (result, data) = await _service.SignUp("someone", "OWNER@example.com", "Passw0rd!", "123");

            Assert.Equal(SignUpResult.Success, result);
            Assert.NotNull(data);
            Assert.Equal("OWNER@example.com", data!.Email); // echoes what was typed, like a new sign-up
            Assert.Equal(0, data.UserId);
            _userManager.Verify(m => m.CreateAsync(It.IsAny<ApplicationUserIdentity>(), It.IsAny<string>()), Times.Never);
            _emails.Verify(e => e.QueueEmailAsync(Email, AccountExistsEmail.Subject,
                It.Is<string>(html => html.Contains("https://app.example")), AccountExistsEmail.Type), Times.Once);
        }

        [Fact]
        public async Task ConfirmedAccount_OverTheLimit_StillAnswersSuccess_ButSendsNothing()
        {
            ExistingUser(confirmed: true);
            _emails.Setup(e => e.CountRecentAsync(Email, AccountExistsEmail.Type, It.IsAny<TimeSpan>())).ReturnsAsync(3);

            var (result, _) = await _service.SignUp("someone", Email, "Passw0rd!", "123");

            Assert.Equal(SignUpResult.Success, result);
            _emails.Verify(e => e.QueueEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task UnactivatedAccount_SendsAFreshActivationLink()
        {
            ExistingUser(confirmed: false);
            _userManager.Setup(m => m.GenerateEmailConfirmationTokenAsync(It.IsAny<ApplicationUserIdentity>())).ReturnsAsync("token");

            var (result, _) = await _service.SignUp("someone", Email, "Passw0rd!", "123");

            Assert.Equal(SignUpResult.Success, result);
            _userManager.Verify(m => m.CreateAsync(It.IsAny<ApplicationUserIdentity>(), It.IsAny<string>()), Times.Never);
            _emails.Verify(e => e.QueueEmailAsync(Email, ActivationEmail.Subject, It.IsAny<string>(), "activation"), Times.Once);
        }

        [Fact]
        public async Task EmailFailure_DoesNotChangeTheAnswer()
        {
            ExistingUser(confirmed: true);
            _emails.Setup(e => e.QueueEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .ThrowsAsync(new MongoException("down"));

            var (result, _) = await _service.SignUp("someone", Email, "Passw0rd!", "123");

            Assert.Equal(SignUpResult.Success, result);
        }

        [Fact]
        public void AccountExistsEmail_EncodesUsername()
        {
            var html = AccountExistsEmail.BuildHtml("<b>x</b>", "https://app.example");

            Assert.DoesNotContain("<b>x</b>", html);
            Assert.Contains("&lt;b&gt;x&lt;/b&gt;", html);
        }
    }
}
