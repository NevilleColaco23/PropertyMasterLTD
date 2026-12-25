using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Application.Common.Users.DTO;
using PropertyMaster.Application.Common.Users;
using PropertyMaster.WebApi.API.V1;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.Common.Users.GetUsersByProperty;

namespace APIUnitProject.Tests.ControllersTest
{
    public class UsersControllerTests
    {
        private readonly Mock<IMediator> _mockMediator;
        private readonly UsersController _controller;

        public UsersControllerTests()
        {
            _mockMediator = new Mock<IMediator>();
            _controller = TestAccess.SignedIn(new UsersController(_mockMediator.Object, TestAccess.Guard(PageAccess.Full).Object, TestAccess.Scope(1, 2).Object));
        }

        [Fact]
        public async Task GetAllUsers_ReturnsOkWithMediatorResult()
        {
            // Arrange
            var expected = new Mock<IListResponseModel<GetUserDTO>>().Object;
            _mockMediator.Setup(m => m.Send(It.IsAny<GetUsersQuery>(), default)).ReturnsAsync(expected);

            // Act
            var result = await _controller.GetAllUsers();

            // Assert
            var okResult = Assert.IsType<OkObjectResult>(result.Result);
            Assert.Equal(expected, okResult.Value);
        }

        [Fact]
        public async Task GetAllUsers_WithoutMenuAccessMappingAccess_IsRefused()
        {
            var controller = TestAccess.SignedIn(new UsersController(_mockMediator.Object, TestAccess.Guard(PageAccess.None).Object, TestAccess.Scope(1).Object));

            var result = await controller.GetAllUsers();

            Assert.Equal(403, Assert.IsType<ObjectResult>(result.Result).StatusCode);
            _mockMediator.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task GetByProperty_OnlyForTheUsersOwnProperties()
        {
            _mockMediator.Setup(m => m.Send(It.IsAny<GetUsersByPropertyQuery>(), It.IsAny<CancellationToken>()))
                         .ReturnsAsync(new List<GetUserDTO>());

            var mine = await _controller.GetByProperty(2);
            var other = await _controller.GetByProperty(99);

            Assert.IsType<OkObjectResult>(mine.Result);
            Assert.Equal(403, Assert.IsType<ObjectResult>(other.Result).StatusCode);
            _mockMediator.Verify(m => m.Send(It.Is<GetUsersByPropertyQuery>(q => q.PropertyId == 99), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task GetByProperty_DemoGuest_GetsNoUsers()
        {
            // Even for a property in the guest's scope
            _controller.ControllerContext.HttpContext.User =
                new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", "5"), new Claim("role", "Guest") }, "test"));

            var result = await _controller.GetByProperty(2);

            Assert.Empty(Assert.IsType<List<GetUserDTO>>(Assert.IsType<OkObjectResult>(result.Result).Value));
            _mockMediator.VerifyNoOtherCalls();
        }
    }
}
