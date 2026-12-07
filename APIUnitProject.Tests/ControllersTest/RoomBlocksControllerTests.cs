using MediatR;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.RoomBlocks;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    public class RoomBlocksControllerTests
    {
        private readonly Mock<IMediator> _mediator = new();
        private readonly Mock<IDemoWriteTargets> _targets = new();
        private readonly RoomBlocksController _controller;

        // Signed in as user 7, with access to properties 1 and 2
        public RoomBlocksControllerTests()
        {
            _targets.Setup(t => t.PropertyOfRoomBlockAsync("BLK-X", It.IsAny<CancellationToken>())).ReturnsAsync(1);
            _controller = TestAccess.SignedIn(new RoomBlocksController(_mediator.Object, TestAccess.Scope(1, 2).Object, _targets.Object), sub: "7");
        }

        private static CreateRoomBlockRequest Request() => new()
        {
            PropertyId = 1, RoomNumber = "103", UserId = 7, Reason = "Leaking tap",
            StartDate = new DateTime(2026, 11, 19), EndDate = new DateTime(2026, 11, 21)
        };

        [Fact]
        public async Task CreateRoomBlock_SendsCommandWithRequestValues_AndReturnsOk()
        {
            CreateRoomBlockCommand? sent = null;
            _mediator.Setup(m => m.Send(It.IsAny<CreateRoomBlockCommand>(), default))
                .Callback<IRequest<RoomBlockDto>, CancellationToken>((c, _) => sent = (CreateRoomBlockCommand)c)
                .ReturnsAsync(new RoomBlockDto { BlockId = "BLK-1" });

            var result = await _controller.CreateRoomBlock(Request());

            Assert.IsType<OkObjectResult>(result);
            Assert.Equal("103", sent!.RoomNumber);
            Assert.Equal(1, sent.PropertyId);
            Assert.Equal("Leaking tap", sent.Reason);
            Assert.Equal(7, sent.UserId);
        }

        [Fact]
        public async Task CreateRoomBlock_WhenRoomHasBooking_ReturnsBadRequestWithMessage()
        {
            _mediator.Setup(m => m.Send(It.IsAny<CreateRoomBlockCommand>(), default))
                .ThrowsAsync(new InvalidOperationException("Room '103' has a booking in that period"));

            var result = await _controller.CreateRoomBlock(Request());

            Assert.IsType<BadRequestObjectResult>(result);
        }

        [Fact]
        public async Task RemoveRoomBlock_AlreadyRemovedBlock_ReturnsBadRequest()
        {
            _mediator.Setup(m => m.Send(It.IsAny<RemoveRoomBlockCommand>(), default))
                .ThrowsAsync(new InvalidOperationException("not found"));

            var result = await _controller.RemoveRoomBlock("BLK-X", new RemoveRoomBlockRequest { UserId = 7 });

            Assert.IsType<BadRequestObjectResult>(result);
        }

        [Fact]
        public async Task GetRoomBlocks_OnlyAsksForTheUsersProperties_WhateverTheClientSends()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetRoomBlocksQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(new List<RoomBlockDto>());

            await _controller.GetRoomBlocks(DateTime.Today, DateTime.Today.AddDays(7), new List<int> { 2, 99 });

            _mediator.Verify(m => m.Send(It.Is<GetRoomBlocksQuery>(q => q.PropertyIds.SequenceEqual(new[] { 2 })), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task GetRoomBlocks_WithNoAccessibleProperty_ReturnsNothing_InsteadOfEveryProperty()
        {
            var result = await _controller.GetRoomBlocks(DateTime.Today, DateTime.Today.AddDays(7), new List<int> { 99 });

            Assert.Empty(Assert.IsType<List<RoomBlockDto>>(Assert.IsType<OkObjectResult>(result.Result).Value));
            _mediator.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task CreateRoomBlock_ForAPropertyTheUserHasNoAccessTo_IsRefused()
        {
            var request = Request();
            request.PropertyId = 99;

            var result = await _controller.CreateRoomBlock(request);

            Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
            _mediator.VerifyNoOtherCalls();
        }

        [Theory]
        [InlineData("BLK-OTHER", 99)]
        [InlineData("BLK-UNKNOWN", null)]
        public async Task RemoveRoomBlock_BlockOfAnotherPropertyOrUnknown_IsNotFound(string blockId, int? blockProperty)
        {
            _targets.Setup(t => t.PropertyOfRoomBlockAsync(blockId, It.IsAny<CancellationToken>())).ReturnsAsync(blockProperty);

            var result = await _controller.RemoveRoomBlock(blockId, new RemoveRoomBlockRequest { UserId = 7 });

            Assert.IsType<NotFoundObjectResult>(result);
            _mediator.VerifyNoOtherCalls();
        }
    }
}
