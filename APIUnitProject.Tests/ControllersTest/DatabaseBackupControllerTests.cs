using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.DatabaseBackups;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    public class DatabaseBackupControllerTests
    {
        private const int Admin = 19;
        private const int Other = 42;

        private readonly Mock<IMediator> _mediator = new();
        private readonly Mock<ISystemAdminStore> _admins = new();
        private readonly Mock<IUserService> _users = new();
        private readonly Mock<IDatabaseBackup> _backup = new();

        public DatabaseBackupControllerTests()
        {
            _admins.Setup(a => a.IsSystemAdminAsync(Admin, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _users.Setup(u => u.ConfirmPasswordAsync(Admin, "admin", "right")).ReturnsAsync(true);
            _backup.SetupGet(b => b.IsConfigured).Returns(true);
            _mediator.Setup(m => m.Send(It.IsAny<CreateDatabaseBackupCommand>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new DatabaseBackupFile(new MemoryStream(new byte[] { 1 }), "ListingDB.pmbackup"));
        }

        private DatabaseBackupController ControllerFor(int userId) =>
            new(_mediator.Object, _admins.Object, _users.Object, _backup.Object, new BackupSettings("key", "client"))
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                        {
                            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                            new Claim(JwtRegisteredClaimNames.UniqueName, "admin")
                        }, "test"))
                    }
                }
            };

        private async Task AssertRefused(int userId, string? password, int status)
        {
            var result = await ControllerFor(userId).Create(new DatabaseBackupController.BackupBody(password), default);
            Assert.Equal(status, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
            _mediator.Verify(m => m.Send(It.IsAny<CreateDatabaseBackupCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public Task NotMasterAdmin_Is403() => AssertRefused(Other, "right", 403);

        [Fact]
        public Task WrongPassword_Is403() => AssertRefused(Admin, "wrong", 403);

        [Fact]
        public Task NoPassword_Is400() => AssertRefused(Admin, null, 400);

        [Fact]
        public Task NoKey_Is503_NeverAnUnencryptedBackup()
        {
            _backup.SetupGet(b => b.IsConfigured).Returns(false);
            return AssertRefused(Admin, "right", 503);
        }

        [Fact]
        public async Task Status_NotMasterAdmin_Is403() =>
            Assert.Equal(403, Assert.IsType<ObjectResult>(await ControllerFor(Other).Status(default)).StatusCode);

        [Fact]
        public async Task MasterAdminWithPassword_GetsTheFile_NotCached()
        {
            var controller = ControllerFor(Admin);
            var file = Assert.IsType<FileStreamResult>(await controller.Create(new DatabaseBackupController.BackupBody("right"), default));
            Assert.Equal("ListingDB.pmbackup", file.FileDownloadName);
            Assert.Equal("no-store", controller.Response.Headers.CacheControl);
        }

        [Fact]
        public async Task AnotherBackupRunning_Is409()
        {
            _mediator.Setup(m => m.Send(It.IsAny<CreateDatabaseBackupCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync((DatabaseBackupFile?)null);
            Assert.IsType<ConflictObjectResult>(await ControllerFor(Admin).Create(new DatabaseBackupController.BackupBody("right"), default));
        }
    }
}
