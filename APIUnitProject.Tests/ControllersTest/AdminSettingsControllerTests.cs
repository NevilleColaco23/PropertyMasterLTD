using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.AdminSettings;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.WebApi.API.V1;
using System.Security.Claims;
using Xunit;

namespace APIUnitProject.Tests.ControllersTest
{
    public class AdminSettingsControllerTests
    {
        private const int Admin = 19;
        private const int Other = 42;

        private readonly Mock<IMediator> _mediator = new();
        private readonly Mock<ISystemAdminStore> _admins = new();

        private AdminSettingsController ControllerFor(int userId)
        {
            var controller = new AdminSettingsController(_mediator.Object, _admins.Object);
            var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) }, "test");
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            };
            return controller;
        }

        [Fact]
        public async Task List_NotMasterAdmin_Is403_AndReadsNothing()
        {
            var result = await ControllerFor(Other).List(default);

            Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
            _mediator.Verify(m => m.Send(It.IsAny<GetAppSettingsQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Set_NotMasterAdmin_Is403_AndChangesNothing()
        {
            var result = await ControllerFor(Other).Set(AppSettingKeys.SignUpEnabled, new AdminSettingsController.SettingBody(false), default);

            Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
            _mediator.Verify(m => m.Send(It.IsAny<SetAppSettingCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Set_MasterAdmin_SendsCommandWithActingUser()
        {
            _admins.Setup(a => a.IsSystemAdminAsync(Admin, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _mediator.Setup(m => m.Send(It.IsAny<SetAppSettingCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

            var result = await ControllerFor(Admin).Set(AppSettingKeys.SignUpEnabled, new AdminSettingsController.SettingBody(false), default);

            Assert.IsType<OkObjectResult>(result);
            _mediator.Verify(m => m.Send(
                It.Is<SetAppSettingCommand>(c => c.ActingUserId == Admin && c.Key == AppSettingKeys.SignUpEnabled && !c.Value),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Set_UnknownKey_Is404()
        {
            _admins.Setup(a => a.IsSystemAdminAsync(Admin, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _mediator.Setup(m => m.Send(It.IsAny<SetAppSettingCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

            var result = await ControllerFor(Admin).Set("nope", new AdminSettingsController.SettingBody(true), default);

            Assert.IsType<NotFoundObjectResult>(result);
        }

        [Fact]
        public void Catalog_KeysAreUnique_AndFindIsCaseInsensitive()
        {
            Assert.Equal(AppSettingKeys.All.Count, AppSettingKeys.All.Select(d => d.Key.ToLowerInvariant()).Distinct().Count());
            Assert.NotNull(AppSettingKeys.Find(AppSettingKeys.EmailSendingEnabled.ToUpperInvariant()));
            Assert.Null(AppSettingKeys.Find("nope"));
        }

        [Theory]
        [InlineData("/propertyLanding/admin-settings", true)]
        [InlineData("propertyLanding/admin-settings", true)]
        public void AdminSettingsMenu_IsAdminOnly(string path, bool adminOnly) =>
            Assert.Equal(adminOnly, SystemAdminMenus.IsAdminOnly(path));
    }
}
