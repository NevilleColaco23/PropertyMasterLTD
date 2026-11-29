using MediatR;
using Microsoft.AspNetCore.Mvc;
using Moq;
using MyWarehouse.Application.RoomBlocks;
using MyWarehouse.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    public class RoomBlocksControllerTests
    {
        private readonly Mock<IMediator> _mediator = new();
        private readonly RoomBlocksController _controller;

        public RoomBlocksControllerTests() => _controller = new RoomBlocksController(_mediator.Object);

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
        public async Task RemoveRoomBlock_UnknownBlock_ReturnsBadRequest()
        {
            _mediator.Setup(m => m.Send(It.IsAny<RemoveRoomBlockCommand>(), default))
                .ThrowsAsync(new InvalidOperationException("not found"));

            var result = await _controller.RemoveRoomBlock("BLK-X", new RemoveRoomBlockRequest { UserId = 7 });

            Assert.IsType<BadRequestObjectResult>(result);
        }
    }
}
