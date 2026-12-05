using MediatR;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.UserActivity.DTOs;
using PropertyMaster.Application.UserActivity.Queries;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    public class ActivityControllerTests
    {
        private readonly Mock<IMediator> _mockMediator;
        private readonly ActivityController _controller;

        public ActivityControllerTests()
        {
            _mockMediator = new Mock<IMediator>();
            _controller = new ActivityController(_mockMediator.Object);
        }

        [Fact]
        public async Task GetSummary_ReturnsOkWithMediatorResult()
        {
            var expected = new ActivitySummaryDTO { TotalToday = 3 };
            _mockMediator.Setup(m => m.Send(It.Is<GetActivitySummaryQuery>(q => q.RecentCount == 10), default))
                         .ReturnsAsync(expected);

            var result = await _controller.GetSummary(10);

            var okResult = Assert.IsType<OkObjectResult>(result.Result);
            Assert.Same(expected, okResult.Value);
        }

        [Fact]
        public async Task GetWidgetData_ReturnsOkWithMediatorResult()
        {
            var expected = new List<ActivityWidgetDTO>();
            _mockMediator.Setup(m => m.Send(It.Is<GetActivityWidgetDataQuery>(q => q.Count == 15), default))
                         .ReturnsAsync(expected);

            var result = await _controller.GetWidgetData(15);

            var okResult = Assert.IsType<OkObjectResult>(result.Result);
            Assert.Same(expected, okResult.Value);
        }
    }
}
