using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.AdminSettings;
using PropertyMaster.Application.Assistant;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.AssistantTests
{
    /// <summary>The admin side: number settings on Admin Settings, and per-user assistant access in User Account Master.</summary>
    public class AssistantAdminTests
    {
        private const int Admin = 19;
        private readonly Mock<IMediator> _mediator = new();
        private readonly Mock<ISystemAdminStore> _admins = new();

        private AdminSettingsController Settings(int userId)
        {
            _admins.Setup(a => a.IsSystemAdminAsync(Admin, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            return new AdminSettingsController(_mediator.Object, _admins.Object)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Principal(userId) } }
            };
        }

        private UserAccountsController Accounts(int userId)
        {
            _admins.Setup(a => a.IsSystemAdminAsync(Admin, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            return new UserAccountsController(_mediator.Object, _admins.Object)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Principal(userId) } }
            };
        }

        private static ClaimsPrincipal Principal(int id) =>
            new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString()) }, "test"));

        [Fact]
        public async Task The_catalog_lists_the_four_assistant_settings_with_the_agreed_defaults()
        {
            Assert.False(AppSettingKeys.Find("assistant.enabled")!.DefaultValue);
            Assert.False(AppSettingKeys.Find("assistant.guestEnabled")!.DefaultValue);
            var guest = AppSettingKeys.Find("assistant.guestDailyLimit")!;
            var user = AppSettingKeys.Find("assistant.userDailyLimit")!;
            Assert.Equal((AppSettingKinds.Int, 5), (guest.Kind, guest.IntDefault));
            Assert.Equal((AppSettingKinds.Int, 20), (user.Kind, user.IntDefault));
            await Task.CompletedTask;
        }

        [Fact]
        public async Task A_number_setting_is_saved_through_the_int_command()
        {
            _mediator.Setup(m => m.Send(It.IsAny<SetAppIntSettingCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

            var result = await Settings(Admin).Set("assistant.guestDailyLimit", new AdminSettingsController.SettingBody(false, 8), default);

            Assert.IsType<OkObjectResult>(result);
            _mediator.Verify(m => m.Send(It.Is<SetAppIntSettingCommand>(c => c.Key == "assistant.guestDailyLimit" && c.Value == 8 && c.ActingUserId == Admin), It.IsAny<CancellationToken>()), Times.Once);
            _mediator.Verify(m => m.Send(It.IsAny<SetAppSettingCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(-1)]
        [InlineData(1001)]
        public async Task A_number_setting_without_a_number_or_out_of_range_is_a_400(int? value)
        {
            var result = await Settings(Admin).Set("assistant.guestDailyLimit", new AdminSettingsController.SettingBody(false, value), default);

            Assert.IsType<BadRequestObjectResult>(result);
            _mediator.Verify(m => m.Send(It.IsAny<SetAppIntSettingCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Only_the_master_admin_can_change_the_assistant_settings()
        {
            var result = await Settings(42).Set("assistant.enabled", new AdminSettingsController.SettingBody(true), default);

            Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
            _mediator.Verify(m => m.Send(It.IsAny<IRequest<bool>>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task The_master_switch_still_saves_as_an_on_off_setting()
        {
            _mediator.Setup(m => m.Send(It.IsAny<SetAppSettingCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

            await Settings(Admin).Set("assistant.enabled", new AdminSettingsController.SettingBody(true), default);

            _mediator.Verify(m => m.Send(It.Is<SetAppSettingCommand>(c => c.Key == "assistant.enabled" && c.Value), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Only_a_system_admin_can_set_a_users_assistant_access()
        {
            var result = await Accounts(42).SetAssistant(7, new UserAccountsController.AssistantBody(true, null, null), default);

            Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
            _mediator.Verify(m => m.Send(It.IsAny<SetUserAssistantAccessCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task A_system_admin_sets_the_flag_end_date_and_limit()
        {
            _mediator.Setup(m => m.Send(It.IsAny<SetUserAssistantAccessCommand>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(UserAccountResult.Ok("done"));

            var until = new DateTime(2027, 1, 31);
            var result = await Accounts(Admin).SetAssistant(7, new UserAccountsController.AssistantBody(true, until, 10), default);

            Assert.IsType<OkObjectResult>(result);
            _mediator.Verify(m => m.Send(It.Is<SetUserAssistantAccessCommand>(c =>
                c.UserId == 7 && c.Enabled && c.EnabledUntil == until && c.DailyLimit == 10 && c.ActingUserId == Admin), It.IsAny<CancellationToken>()), Times.Once);
        }

        private static SetUserAssistantAccessHandler Handler(FakeAccessStore store, bool userExists = true)
        {
            var accounts = new Mock<IUserAccountAdmin>();
            accounts.Setup(a => a.ExistsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(userExists);
            return new SetUserAssistantAccessHandler(store, accounts.Object);
        }

        [Fact]
        public async Task The_handler_stores_the_access_and_keeps_only_the_date()
        {
            var store = new FakeAccessStore();
            var result = await Handler(store).Handle(new SetUserAssistantAccessCommand(Admin, 7, true, new DateTime(2027, 1, 31, 15, 30, 0), 10), default);

            Assert.Equal(UserAccountOutcome.Ok, result.Outcome);
            Assert.Equal(new AssistantUserAccess(7, true, new DateTime(2027, 1, 31), 10), store.Items[7]);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(10001)]
        public async Task The_handler_refuses_a_limit_out_of_range(int limit)
        {
            var store = new FakeAccessStore();
            var result = await Handler(store).Handle(new SetUserAssistantAccessCommand(Admin, 7, true, null, limit), default);

            Assert.Equal(UserAccountOutcome.Refused, result.Outcome);
            Assert.Empty(store.Items);
        }

        [Fact]
        public async Task The_handler_says_not_found_for_an_unknown_user()
        {
            var store = new FakeAccessStore();
            var result = await Handler(store, userExists: false).Handle(new SetUserAssistantAccessCommand(Admin, 7, true, null, null), default);

            Assert.Equal(UserAccountOutcome.NotFound, result.Outcome);
            Assert.Empty(store.Items);
        }
    }
}
