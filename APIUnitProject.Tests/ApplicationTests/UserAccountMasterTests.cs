using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.WebApi.API.V1;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class UserAccountMasterTests
    {
        private const int Admin = 19;
        private const int Other = 1187583735;

        private readonly Mock<ISystemAdminStore> _admins = new();
        private readonly Mock<IUserAccountAdmin> _accounts = new();

        private UserAccountHandlers Handlers() => new(new Mock<IMongoDatabase>().Object, _admins.Object, _accounts.Object);

        // ----- Deactivate / activate -----

        [Fact]
        public async Task Deactivate_OwnLogin_IsRefused_AndNothingChanges()
        {
            var result = await Handlers().Handle(new SetUserActiveCommand(Admin, Admin, false), default);

            Assert.Equal(UserAccountOutcome.Refused, result.Outcome);
            _accounts.Verify(a => a.SetActiveAsync(It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Deactivate_SomeoneElse_GoesToIdentity()
        {
            _accounts.Setup(a => a.SetActiveAsync(Other, false, It.IsAny<CancellationToken>())).ReturnsAsync(UserAccountResult.Ok("done"));

            var result = await Handlers().Handle(new SetUserActiveCommand(Admin, Other, false), default);

            Assert.Equal(UserAccountOutcome.Ok, result.Outcome);
            _accounts.Verify(a => a.SetActiveAsync(Other, false, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Activate_OwnLogin_IsAllowed()
        {
            _accounts.Setup(a => a.SetActiveAsync(Admin, true, It.IsAny<CancellationToken>())).ReturnsAsync(UserAccountResult.Ok("done"));

            var result = await Handlers().Handle(new SetUserActiveCommand(Admin, Admin, true), default);

            Assert.Equal(UserAccountOutcome.Ok, result.Outcome);
        }

        // ----- System admin -----

        [Fact]
        public async Task RemovingOwnAdminRights_IsRefused()
        {
            var result = await Handlers().Handle(new SetSystemAdminCommand(Admin, Admin, false), default);

            Assert.Equal(UserAccountOutcome.Refused, result.Outcome);
            _admins.Verify(a => a.RevokeAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task GrantingAdmin_ToUnknownUser_IsNotFound()
        {
            _accounts.Setup(a => a.ExistsAsync(Other, It.IsAny<CancellationToken>())).ReturnsAsync(false);

            var result = await Handlers().Handle(new SetSystemAdminCommand(Admin, Other, true), default);

            Assert.Equal(UserAccountOutcome.NotFound, result.Outcome);
            _admins.Verify(a => a.GrantAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task GrantingAdmin_RecordsWhoGrantedIt()
        {
            _accounts.Setup(a => a.ExistsAsync(Other, It.IsAny<CancellationToken>())).ReturnsAsync(true);

            var result = await Handlers().Handle(new SetSystemAdminCommand(Admin, Other, true), default);

            Assert.Equal(UserAccountOutcome.Ok, result.Outcome);
            _admins.Verify(a => a.GrantAsync(Other, Admin, null, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task RemovingSomeoneElsesAdminRights_Revokes()
        {
            _accounts.Setup(a => a.ExistsAsync(Other, It.IsAny<CancellationToken>())).ReturnsAsync(true);

            var result = await Handlers().Handle(new SetSystemAdminCommand(Admin, Other, false), default);

            Assert.Equal(UserAccountOutcome.Ok, result.Outcome);
            _admins.Verify(a => a.RevokeAsync(Other, It.IsAny<CancellationToken>()), Times.Once);
        }

        // ----- Property access -----

        [Fact]
        public async Task SetProperties_EmptyList_RemovesAllAccess_WithoutLookingUpProperties()
        {
            _accounts.Setup(a => a.SetPropertyAccessAsync(Other, It.IsAny<IReadOnlyList<PropertyAccessChange>>(), Admin, It.IsAny<CancellationToken>()))
                .ReturnsAsync(UserAccountResult.Ok("saved"));

            var result = await Handlers().Handle(new SetUserPropertiesCommand(Admin, Other, new List<PropertyAccessChange>()), default);

            Assert.Equal(UserAccountOutcome.Ok, result.Outcome);
            _accounts.Verify(a => a.SetPropertyAccessAsync(Other, It.Is<IReadOnlyList<PropertyAccessChange>>(l => l.Count == 0), Admin,
                It.IsAny<CancellationToken>()), Times.Once);
        }

        // ----- Reading Identity's lockout -----

        [Fact]
        public void LockoutEnd_ReadsIdentitysTickArray()
        {
            var end = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
            var user = new BsonDocument("LockoutEnd", new BsonArray { end.Ticks, 0 });

            Assert.Equal(end, UserAccountHandlers.LockoutEnd(user));
        }

        [Fact]
        public void LockoutEnd_MaxValue_CountsAsDeactivated_AndAShortLockDoesNot()
        {
            var forever = UserAccountHandlers.LockoutEnd(new BsonDocument("LockoutEnd", new BsonArray { DateTimeOffset.MaxValue.UtcTicks, 0 }));
            var shortLock = DateTime.UtcNow.AddMinutes(5);

            Assert.True(forever > DateTime.UtcNow + UserAccountHandlers.DeactivatedAfter);
            Assert.False(shortLock > DateTime.UtcNow + UserAccountHandlers.DeactivatedAfter);
            Assert.Null(UserAccountHandlers.LockoutEnd(new BsonDocument("LockoutEnd", BsonNull.Value)));
        }

        [Theory]
        [InlineData("/propertyLanding/user-accounts", true)]
        [InlineData("propertyLanding/user-accounts", true)]
        [InlineData("/propertyLanding/staff-master", false)]
        [InlineData(null, false)]
        public void AdminOnlyMenus_AreMatchedByPath(string? path, bool adminOnly) =>
            Assert.Equal(adminOnly, SystemAdminMenus.IsAdminOnly(path));

        // ----- The API refuses everyone but system admins -----

        private UserAccountsController Controller(Mock<IMediator> mediator, params Claim[] claims) =>
            new(mediator.Object, _admins.Object)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")) }
                }
            };

        [Fact]
        public async Task List_NotASystemAdmin_Is403_AndNothingIsRead()
        {
            var mediator = new Mock<IMediator>();
            _admins.Setup(a => a.IsSystemAdminAsync(Other, It.IsAny<CancellationToken>())).ReturnsAsync(false);

            var result = await Controller(mediator, new Claim(JwtRegisteredClaimNames.Sub, Other.ToString())).List(default);

            Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode);
            mediator.Verify(m => m.Send(It.IsAny<GetUserAccountsQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Deactivate_DemoGuest_Is403_EvenIfListedAsAdmin()
        {
            var mediator = new Mock<IMediator>();
            _admins.Setup(a => a.IsSystemAdminAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

            var result = await Controller(mediator, new Claim(JwtRegisteredClaimNames.Sub, Admin.ToString()), new Claim("role", "Guest"))
                .Deactivate(Other, default);

            Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode);
            mediator.Verify(m => m.Send(It.IsAny<SetUserActiveCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Deactivate_SystemAdmin_SendsTheirOwnIdAsTheActor()
        {
            var mediator = new Mock<IMediator>();
            _admins.Setup(a => a.IsSystemAdminAsync(Admin, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            mediator.Setup(m => m.Send(It.IsAny<SetUserActiveCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(UserAccountResult.Ok("done"));

            var result = await Controller(mediator, new Claim(JwtRegisteredClaimNames.Sub, Admin.ToString())).Deactivate(Other, default);

            Assert.IsType<OkObjectResult>(result);
            mediator.Verify(m => m.Send(new SetUserActiveCommand(Admin, Other, false), It.IsAny<CancellationToken>()), Times.Once);
        }
    }
}
