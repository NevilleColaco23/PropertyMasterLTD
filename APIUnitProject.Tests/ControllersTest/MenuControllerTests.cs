using MediatR;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Application.Common.Menus;
using PropertyMaster.Application.Common.Menus.DTO;
using PropertyMaster.WebApi.API.DomainControllers;

namespace APIUnitProject.Tests.ControllersTest
{
    public class MenuControllerTests
    {
        private readonly Mock<IMediator> _mockMediator;
        private readonly MenuController _controller;

        public MenuControllerTests()
        {
            _mockMediator = new Mock<IMediator>();
            _controller = TestAccess.SignedIn(new MenuController(_mockMediator.Object), "1");
        }

        [Fact]
        public async Task GetListByUserId_ReturnsOkWithMediatorResult()
        {
            // Arrange
            var query = new GetMenuListQuery { userId = 1 };
            var expected = new Mock<IListResponseModel<GetMenuPermissionMappingListDTO>>().Object;
            _mockMediator.Setup(m => m.Send(query, default)).ReturnsAsync(expected);

            // Act
            var result = await _controller.GetListByUserId(query);

            // Assert
            var okResult = Assert.IsType<OkObjectResult>(result.Result);
            Assert.Equal(expected, okResult.Value);
            _mockMediator.Verify(m => m.Send(query, default), Times.Once);
        }

        [Theory]
        [InlineData(99)]   // another user's id
        [InlineData(0)]    // none sent
        public async Task Menus_AreTheSignedInUsers_WhateverUserIdIsSent(int sentUserId)
        {
            await _controller.GetListByUserId(new GetMenuListQuery { userId = sentUserId });
            await _controller.GetinitialData(new GetInitialDataForLandingPageQuery { userId = sentUserId });

            _mockMediator.Verify(m => m.Send(It.Is<GetMenuListQuery>(q => q.userId == 1), default), Times.Once);
            _mockMediator.Verify(m => m.Send(It.Is<GetInitialDataForLandingPageQuery>(q => q.userId == 1), default), Times.Once);
            _mockMediator.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task Menus_WithoutAUserInTheToken_DoNotFallBackToTheRequestedUser()
        {
            _controller.ControllerContext.HttpContext.User = new System.Security.Claims.ClaimsPrincipal();

            await _controller.GetinitialData(new GetInitialDataForLandingPageQuery { userId = 99 });

            _mockMediator.Verify(m => m.Send(It.Is<GetInitialDataForLandingPageQuery>(q => q.userId == 0), default), Times.Once);
        }

        [Fact]
        public async Task GetAllMenus_ReturnsOkWithMediatorResult()
        {
            // Arrange
            var query = new GetAllMenusQuery();
            var expected = new Mock<IListResponseModel<GetAllMenusDTO>>().Object;
            _mockMediator.Setup(m => m.Send(query, default)).ReturnsAsync(expected);

            // Act
            var result = await _controller.GetAllMenus(query);

            // Assert
            var okResult = Assert.IsType<OkObjectResult>(result.Result);
            Assert.Equal(expected, okResult.Value);
        }
    }
}
