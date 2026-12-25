using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Application.UserActivity.Attributes;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Infrastructure.Authentication.ApiTokens;
using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.RefreshTokens;
using PropertyMaster.Infrastructure.Authentication.TwoFactor;
using PropertyMaster.Infrastructure.Models;
using PropertyMaster.WebApi.API;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.AuthTests
{
    /// <summary>Switching two-step login on and off: the user's own Profile page, and a system admin for someone else.</summary>
    public class TwoFactorManagementTests
    {
        private const string Email = "owner@example.test";

        private readonly TwoFactorHarness _h = new();
        private readonly Mock<IUserService> _signIn = new();
        private readonly Mock<UserManager<ApplicationUserIdentity>> _users = new(Mock.Of<IUserStore<ApplicationUserIdentity>>(),
            null!, null!, null!, null!, null!, null!, null!, null!);
        private readonly ActivityDetails _activity = new();

        public TwoFactorManagementTests()
        {
            _users.Setup(m => m.FindByIdAsync("7")).ReturnsAsync(_h.User);
            _signIn.Setup(s => s.CheckPasswordAsync(Email, It.IsAny<string>())).ReturnsAsync((MySignInResult.Failed, null));
            _signIn.Setup(s => s.CheckPasswordAsync(Email, "right")).ReturnsAsync((MySignInResult.Success, 7));
        }

        private TwoFactorController As(string sub = "7", ITwoFactorService? service = null) => new(service ?? _h.Service, _signIn.Object, _users.Object, _activity)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", sub), new Claim("unique_name", Email) }, "test"))
                }
            }
        };

        private static JsonElement Body(IActionResult answer, int status = 200)
        {
            var result = Assert.IsAssignableFrom<ObjectResult>(answer);
            Assert.Equal(status, result.StatusCode);
            return JsonSerializer.SerializeToElement(result.Value, JsonSerializerOptions.Web);
        }

        private static string Message(IActionResult answer, int status = 400) => Body(answer, status).GetProperty("message").GetString()!;
        private static TwoFactorPasswordAndCodeDto Both(string password, string code) => new() { Password = password, Code = code };

        [Fact]
        public async Task SwitchingItOn_TakesThePassword_ThenACode_AndShowsTheRecoveryCodesOnce()
        {
            var controller = As();
            Assert.Equal(PasswordResetService.WrongPasswordMessage, Message(await controller.Setup(new() { Password = "wrong" })));
            Assert.Empty(_h.Store.Logins);

            var setup = Body(await controller.Setup(new() { Password = "right" }));
            Assert.Contains("secret=" + setup.GetProperty("key").GetString(), setup.GetProperty("uri").GetString());
            Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
            Assert.Contains("not right", Message(await controller.Enable(new() { Code = _h.WrongCode() })));

            controller = As();
            var codes = Body(await controller.Enable(new() { Code = _h.Code() })).GetProperty("recoveryCodes");
            Assert.Equal(10, codes.GetArrayLength());
            Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
            Assert.Equal("switched on two-step login", _activity.Sentence(true));

            // The status never holds the key, a code or a hash
            Assert.Equal("{\"enabled\":true,\"available\":true,\"recoveryCodesLeft\":10}", Body(await As().Status()).GetRawText());
            Assert.Equal("Two-step login is on already.", Message(await As().Setup(new() { Password = "right" })));
        }

        [Fact]
        public async Task SwitchingItOff_TakesThePasswordAndACode()
        {
            var codes = await _h.SwitchOn();
            Assert.Equal(PasswordResetService.WrongPasswordMessage, Message(await As().Disable(Both("wrong", _h.Code()))));
            Assert.Contains("not right", Message(await As().Disable(Both("right", _h.WrongCode()))));
            Assert.True(await _h.Service.IsEnabledAsync(7));

            Body(await As().Disable(Both("right", codes[0])));

            Assert.False(await _h.Service.IsEnabledAsync(7));
            Assert.Equal("switched off two-step login", _activity.Sentence(true));
            Assert.Equal("Two-step login is not on.", Message(await As().Disable(Both("right", "123456"))));
        }

        [Fact]
        public async Task NewRecoveryCodes_TakeThePasswordAndACode_AndEndTheOldOnes()
        {
            var old = await _h.SwitchOn();
            Message(await As().NewRecoveryCodes(Both("wrong", _h.Code())));
            Message(await As().NewRecoveryCodes(Both("right", _h.WrongCode())));

            var codes = Body(await As().NewRecoveryCodes(Both("right", _h.Code()))).GetProperty("recoveryCodes").EnumerateArray().Select(c => c.GetString()!).ToList();

            Assert.Equal(TwoFactorCheck.Wrong, await _h.Service.CheckAsync(_h.User, old[0]));
            Assert.Equal(TwoFactorCheck.Accepted, await _h.Service.CheckAsync(_h.User, codes[0]));
            Assert.Equal(9, Body(await As().Status()).GetProperty("recoveryCodesLeft").GetInt32());
        }

        [Fact]
        public async Task ALockedAccount_IsToldSo()
        {
            await _h.SwitchOn();
            _signIn.Setup(s => s.CheckPasswordAsync(Email, "locked")).ReturnsAsync((MySignInResult.LockedOut, null));
            Assert.Contains("locked", Message(await As().Disable(Both("locked", _h.Code()))));
            for (var i = 0; i < 4; i++) await As().Disable(Both("right", _h.WrongCode()));
            Assert.Contains("locked", Message(await As().Disable(Both("right", _h.WrongCode()))));
        }

        [Fact]
        public async Task SomeoneElsesPassword_IsRefused() =>
            Assert.Equal(PasswordResetService.WrongPasswordMessage, Message(await As("8").Setup(new() { Password = "right" })));

        [Fact]
        public async Task AGoogleSignIn_HasNoTwoStepLogin()
        {
            Assert.Equal("{\"enabled\":false,\"available\":false,\"recoveryCodesLeft\":0}", Body(await As("ext:Google:" + Email).Status()).GetRawText());
            Message(await As("ext:Google:" + Email).Setup(new() { Password = "right" }), 403);
        }

        [Fact]
        public async Task WithoutTheSecret_ItCantBeSwitchedOn()
        {
            var service = _h.With(null);
            Assert.False(Body(await As(service: service).Status()).GetProperty("available").GetBoolean());
            Assert.Equal(TwoFactorController.NotAvailableMessage, Message(await As(service: service).Setup(new() { Password = "right" })));
        }

        [Fact]
        public void EveryAction_IsLimitedPerIp_AndRefusesTheDemoGuest()
        {
            var posts = typeof(TwoFactorController).GetMethods().Where(m => m.GetCustomAttribute<HttpPostAttribute>() != null).ToList();
            Assert.Equal(4, posts.Count);
            Assert.All(posts, m => Assert.Equal(LoginRateLimit.PolicyName, m.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName));
            Assert.NotNull(typeof(TwoFactorController).GetCustomAttribute<NotForDemoGuestAttribute>());
        }

        // ----- A system admin, for a user who lost their phone -----

        private readonly Mock<IRefreshTokenService> _sessions = new();
        private UserAccountAdmin Admin() => new(_users.Object, _signIn.Object, Mock.Of<IDeactivatedAccountCheck>(), new ListLogger<UserAccountAdmin>(),
            _sessions.Object, _h.Service, _activity);

        [Fact]
        public async Task AnAdmin_SwitchesItOffForAnotherUser_AndEndsTheirSessions()
        {
            await _h.SwitchOn();
            var handlers = new UserAccountHandlers(Mock.Of<IMongoDatabase>(), Mock.Of<ISystemAdminStore>(), Admin());

            Assert.Equal(UserAccountOutcome.Refused, (await handlers.Handle(new TurnOffTwoFactorCommand(7, 7), default)).Outcome); // not their own
            Assert.True(await _h.Service.IsEnabledAsync(7));
            Assert.Equal(new[] { 7 }, await Admin().TwoFactorUserIdsAsync());

            Assert.Equal(UserAccountOutcome.Ok, (await handlers.Handle(new TurnOffTwoFactorCommand(19, 7), default)).Outcome);

            Assert.False(await _h.Service.IsEnabledAsync(7));
            _sessions.Verify(s => s.RevokeAllForUserAsync("7"), Times.Once);
            Assert.Equal("switched off two-step login of owner (user 7)", _activity.Sentence(true));
            Assert.Equal(UserAccountOutcome.Refused, (await Admin().TurnOffTwoFactorAsync(7)).Outcome);
            Assert.Equal(UserAccountOutcome.NotFound, (await Admin().TurnOffTwoFactorAsync(8)).Outcome);
        }

        [Fact]
        public void TheAdminSwitch_CantReachApiTokens() => // they stay
            Assert.DoesNotContain(typeof(UserAccountAdmin).GetConstructors().Single().GetParameters(), p => p.ParameterType == typeof(IApiTokenService));

        [Fact]
        public void APasswordReset_CantReachTwoStepLogin() => // it stays on
            Assert.DoesNotContain(typeof(PasswordResetService).GetConstructors().Single().GetParameters(),
                p => p.ParameterType == typeof(ITwoFactorService) || p.ParameterType == typeof(ITwoFactorStore));

        [Fact]
        public void TheUserList_SaysOnlyWhetherItIsOn() =>
            Assert.Equal(typeof(bool), Assert.Single(typeof(UserAccountDto).GetProperties(),
                p => p.Name.Contains("Factor") || p.Name.Contains("Recovery") || p.Name.Contains("Key")).PropertyType);

        [Fact]
        public async Task SessionsThatCantBeEnded_AreReported()
        {
            await _h.SwitchOn();
            _sessions.Setup(s => s.RevokeAllForUserAsync("7")).ThrowsAsync(new TimeoutException());
            Assert.Contains("could not be ended", (await Admin().TurnOffTwoFactorAsync(7)).Message);
        }

        [Theory]
        [InlineData(true, 200)]
        [InlineData(false, 403)]
        public async Task TheAdminEndpoint_IsForSystemAdminsOnly_AndLogged(bool admin, int status)
        {
            var admins = new Mock<ISystemAdminStore>();
            admins.Setup(a => a.IsSystemAdminAsync(19, It.IsAny<CancellationToken>())).ReturnsAsync(admin);
            var mediator = new Mock<IMediator>();
            mediator.Setup(m => m.Send(new TurnOffTwoFactorCommand(19, 7), It.IsAny<CancellationToken>())).ReturnsAsync(UserAccountResult.Ok("off"));
            var controller = new UserAccountsController(mediator.Object, admins.Object)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", "19"), new Claim(ClaimTypes.NameIdentifier, "19") }, "test")) }
                }
            };

            Assert.Equal(status, ((ObjectResult)await controller.TurnOffTwoFactor(7, default)).StatusCode);
            mediator.Verify(m => m.Send(It.IsAny<TurnOffTwoFactorCommand>(), It.IsAny<CancellationToken>()), Times.Exactly(admin ? 1 : 0));
            Assert.NotNull(typeof(UserAccountsController).GetMethod(nameof(UserAccountsController.TurnOffTwoFactor))!.GetCustomAttribute<LogUpdateAttribute>());
        }
    }
}
