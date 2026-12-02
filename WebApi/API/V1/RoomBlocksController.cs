using MediatR;
using Microsoft.AspNetCore.Mvc;
using MyWarehouse.Application.RoomBlocks;
using MyWarehouse.Application.UserActivity.Attributes;

namespace MyWarehouse.WebApi.API.V1
{
    /// <summary>Block rooms for maintenance (or similar) so they can't be booked for a period.</summary>
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/RoomBlocks")]
    [DemoGuestChangesDemoPropertyOnly]
    public class RoomBlocksController : ControllerBase
    {
        private readonly IMediator _mediator;

        public RoomBlocksController(IMediator mediator) => _mediator = mediator;

        /// <summary>Active blocks overlapping the date range, for the given properties.</summary>
        [HttpGet("GetRoomBlocks")]
        public async Task<ActionResult<List<RoomBlockDto>>> GetRoomBlocks(
            [FromQuery] DateTime startDate, [FromQuery] DateTime endDate, [FromQuery] List<int>? propertyIds)
            => Ok(await _mediator.Send(new GetRoomBlocksQuery
            {
                StartDate = startDate,
                EndDate = endDate,
                PropertyIds = propertyIds ?? new List<int>()
            }));

        [HttpPost("CreateRoomBlock")]
        [LogCreate("RoomBlocks")]
        public async Task<ActionResult> CreateRoomBlock([FromBody] CreateRoomBlockRequest request)
        {
            try
            {
                var block = await _mediator.Send(new CreateRoomBlockCommand
                {
                    PropertyId = request.PropertyId,
                    RoomNumber = request.RoomNumber,
                    StartDate = request.StartDate,
                    EndDate = request.EndDate,
                    Reason = request.Reason,
                    UserId = this.ActingUserId(request.UserId)
                });
                return Ok(new { success = true, message = "Room blocked", data = block });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        [HttpPut("{blockId}/remove")]
        [LogUpdate("RoomBlocks", "Remove")]
        public async Task<ActionResult> RemoveRoomBlock([FromRoute] string blockId, [FromBody] RemoveRoomBlockRequest request)
        {
            try
            {
                await _mediator.Send(new RemoveRoomBlockCommand { BlockId = blockId, UserId = this.ActingUserId(request.UserId) });
                return Ok(new { success = true, message = "Block removed" });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }
    }

    public class CreateRoomBlockRequest
    {
        public int PropertyId { get; set; }
        public string RoomNumber { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public string? Reason { get; set; }
        public int UserId { get; set; }
    }

    public class RemoveRoomBlockRequest
    {
        public int UserId { get; set; }
    }
}
