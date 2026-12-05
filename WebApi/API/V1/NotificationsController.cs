using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.Notifications;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// The signed-in user's in-app notifications (the bell in the top bar), from all the properties they can access.
    /// Not scoped to the selected property, and never activity-logged: the bell asks for the list every half minute.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/notifications")]
    public class NotificationsController : ControllerBase
    {
        private readonly IMediator _mediator;

        public NotificationsController(IMediator mediator) => _mediator = mediator;

        /// <summary>The latest notifications, newest first, and how many are unread.</summary>
        [HttpGet]
        public async Task<ActionResult<NotificationsDto>> Get([FromQuery] int? limit, CancellationToken ct)
            => Ok(await _mediator.Send(new GetMyNotificationsQuery(Math.Clamp(limit ?? 20, 1, 50)), ct));

        /// <summary>Marks one of the user's own notifications as read.</summary>
        [HttpPost("{id}/read")]
        public async Task<IActionResult> MarkRead(string id, CancellationToken ct)
        {
            await _mediator.Send(new MarkNotificationReadCommand(id), ct);
            return NoContent();
        }

        [HttpPost("read-all")]
        public async Task<IActionResult> MarkAllRead(CancellationToken ct)
        {
            await _mediator.Send(new MarkAllNotificationsReadCommand(), ct);
            return NoContent();
        }
    }
}
