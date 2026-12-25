using MediatR;
using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.RoomBlocks;
using PropertyMaster.Application.UserActivity.Attributes;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>Block rooms for maintenance (or similar) so they can't be booked for a period.</summary>
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/RoomBlocks")]
    [BookingWriteAccess]
    [DemoGuestChangesDemoPropertyOnly]
    public class RoomBlocksController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly IUserPropertyScope _propertyScope;
        private readonly IDemoWriteTargets _targets;

        public RoomBlocksController(IMediator mediator, IUserPropertyScope propertyScope, IDemoWriteTargets targets)
        {
            _mediator = mediator;
            _propertyScope = propertyScope;
            _targets = targets;
        }

        /// <summary>The properties the signed-in user has access to (the demo property for the guest login).</summary>
        private Task<IReadOnlyList<int>> AllowedProperties() =>
            _propertyScope.PropertyIdsAsync(User, this.ActingUserId(0), HttpContext.RequestAborted);

        /// <summary>
        /// Active blocks overlapping the date range, for the given properties. Limited to the user's properties: the
        /// propertyIds can narrow that, never widen it (an empty list would mean "every property" to the query).
        /// </summary>
        [HttpGet("GetRoomBlocks")]
        public async Task<ActionResult<List<RoomBlockDto>>> GetRoomBlocks(
            [FromQuery] DateTime startDate, [FromQuery] DateTime endDate, [FromQuery] List<int>? propertyIds)
        {
            var ids = PropertyScope.Narrow(await AllowedProperties(), propertyIds);
            if (ids.Count == 0)
                return Ok(new List<RoomBlockDto>());

            return Ok(await _mediator.Send(new GetRoomBlocksQuery
            {
                StartDate = startDate,
                EndDate = endDate,
                PropertyIds = ids
            }));
        }

        [HttpPost("CreateRoomBlock")]
        [LogCreate("RoomBlocks")]
        public async Task<ActionResult> CreateRoomBlock([FromBody] CreateRoomBlockRequest request)
        {
            if (!(await AllowedProperties()).Contains(request.PropertyId))
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "You do not have access to this property." });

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
            // A block of a property the user has no access to is treated as not found
            var property = await _targets.PropertyOfRoomBlockAsync(blockId, HttpContext.RequestAborted);
            if (property is not int propertyId || !(await AllowedProperties()).Contains(propertyId))
                return NotFound(new { success = false, message = $"Block '{blockId}' not found or already removed" });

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
