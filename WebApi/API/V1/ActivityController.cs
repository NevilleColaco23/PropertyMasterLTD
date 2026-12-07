using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.UserActivity.DTOs;
using PropertyMaster.Application.UserActivity.Queries;
using System.Threading.Tasks;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// The signed-in user's own activity, for the dashboard activity widgets. Every endpoint returns only the caller's
    /// activity: the user comes from the token, so no request can read someone else's.
    /// </summary>
    [ApiController]
    [Authorize]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiVersion}/[controller]")]
    public class ActivityController : ControllerBase
    {
        private readonly IMediator _mediator;

        public ActivityController(IMediator mediator)
        {
            _mediator = mediator;
        }

        /// <summary>
        /// Get the signed-in user's activity summary for the dashboard widget
        /// </summary>
        /// <param name="recentCount">Number of recent activities to include (default: 10, at most 100)</param>
        [HttpGet("summary")]
        public async Task<ActionResult<ActivitySummaryDTO>> GetSummary([FromQuery] int recentCount = 10)
        {
            var query = new GetActivitySummaryQuery(recentCount);
            var result = await _mediator.Send(query);
            return Ok(result);
        }

        /// <summary>
        /// Get the signed-in user's recent activity for widget display.
        /// Returns only DisplayMessage, Timestamp, and Action fields
        /// </summary>
        /// <param name="count">Number of recent activities to retrieve (default: 15, at most 100)</param>
        [HttpGet("widget")]
        public async Task<ActionResult<List<ActivityWidgetDTO>>> GetWidgetData([FromQuery] int count = 15)
        {
            var query = new GetActivityWidgetDataQuery(count);
            var result = await _mediator.Send(query);
            return Ok(result);
        }
    }
}
