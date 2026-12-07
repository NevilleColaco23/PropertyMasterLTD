using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.Guests;
using PropertyMaster.Application.Rooms;
using PropertyMaster.Application.UserActivity.Attributes;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// Rooms Master: the rooms of one property (code, name, type, sleeps, nightly rate, active). Needs the "Rooms Master"
    /// menu in the user's Menu Access Mapping ("write" to change anything) and access to the property. The demo guest
    /// login can look at the demo property's rooms but not change them.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/RoomsMaster")]
    public class RoomsMasterController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly IRoomsMasterAccess _access;
        private readonly int _demoPropertyId;

        public RoomsMasterController(IMediator mediator, IRoomsMasterAccess access, IConfiguration configuration)
        {
            _mediator = mediator;
            _access = access;
            _demoPropertyId = DemoGuest.DemoPropertyId(configuration);
        }

        private int UserId => this.ActingUserId(0);

        private async Task<GuestAccess> Access(CancellationToken ct) =>
            User.IsDemoGuest() ? new GuestAccess(true, false, new[] { _demoPropertyId }) : await _access.ForUser(UserId, ct);

        private ObjectResult Denied(string message = "You do not have access to Rooms Master for this property.") =>
            StatusCode(StatusCodes.Status403Forbidden, new { message });

        private IActionResult ToResult(RoomResult result) => result.Outcome switch
        {
            RoomOutcome.Ok => Ok(new { message = result.Message, room = result.Room }),
            RoomOutcome.NotFound => NotFound(new { message = result.Message }),
            _ => BadRequest(new { message = result.Message })
        };

        /// <summary>Whether the user may view / change Rooms Master, and for which properties.</summary>
        [HttpGet("access")]
        public async Task<IActionResult> MyAccess(CancellationToken ct)
        {
            var access = await Access(ct);
            return Ok(new { canView = access.CanView, canEdit = access.CanEdit, propertyIds = access.PropertyIds });
        }

        [HttpGet]
        [LogList("Room")]
        public async Task<IActionResult> List([FromQuery] int propertyId, CancellationToken ct)
        {
            var access = await Access(ct);
            if (!access.CanView || !access.PropertyIds.Contains(propertyId)) return Denied();
            return Ok(await _mediator.Send(new GetRoomsMasterQuery(propertyId), ct));
        }

        public sealed record RoomBody(string RoomCode, string RoomName, string? RoomType, int? Capacity, double? PricePerNight, bool Active);

        [HttpPost]
        [LogCreate("Room")]
        public Task<IActionResult> Create([FromQuery] int propertyId, [FromBody] RoomBody body, CancellationToken ct) =>
            Save(propertyId, null, body, ct);

        [HttpPut("{id:int}")]
        [LogUpdate("Room")]
        public Task<IActionResult> Update(int id, [FromQuery] int propertyId, [FromBody] RoomBody body, CancellationToken ct) =>
            Save(propertyId, id, body, ct);

        [HttpDelete("{id:int}")]
        [LogDelete("Room")]
        public async Task<IActionResult> Delete(int id, [FromQuery] int propertyId, CancellationToken ct)
        {
            var access = await Access(ct);
            if (!access.CanEdit || !access.PropertyIds.Contains(propertyId)) return Denied("You do not have access to change rooms at this property.");
            return ToResult(await _mediator.Send(new DeleteRoomCommand(UserId, propertyId, id), ct));
        }

        private async Task<IActionResult> Save(int propertyId, int? id, RoomBody body, CancellationToken ct)
        {
            var access = await Access(ct);
            if (!access.CanEdit || !access.PropertyIds.Contains(propertyId)) return Denied("You do not have access to change rooms at this property.");
            if (body == null) return BadRequest(new { message = "Room details are missing." });
            return ToResult(await _mediator.Send(new SaveRoomCommand(UserId, propertyId, id, body.RoomCode, body.RoomName,
                body.RoomType, body.Capacity, body.PricePerNight, body.Active), ct));
        }
    }
}
