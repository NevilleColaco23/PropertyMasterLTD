using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.AccessReport;
using PropertyMaster.Application.UserAccounts;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// Access Report: everyone's activity log (who did what, when, on which property, from where, and whether it worked).
    /// System admins only (the SystemAdmins collection), checked here on every request; Menu Access Mapping cannot grant
    /// it. Everyone else gets 403. Reading the report is not itself logged, like the app's other read endpoints.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/AccessReport")]
    public class AccessReportController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly ISystemAdminStore _admins;

        public AccessReportController(IMediator mediator, ISystemAdminStore admins)
        {
            _mediator = mediator;
            _admins = admins;
        }

        private int UserId => this.ActingUserId(0);

        private async Task<bool> IsAdmin(CancellationToken ct) =>
            !User.IsDemoGuest() && await _admins.IsSystemAdminAsync(UserId, ct);

        private ObjectResult Denied() =>
            StatusCode(StatusCodes.Status403Forbidden, new { message = "Only system admins can see the Access Report." });

        /// <summary>One page of the activity log, newest first, with totals over everything the filters match.</summary>
        /// <param name="from">Start of the period (inclusive, ISO date-time). Default: 7 days before "to".</param>
        /// <param name="to">End of the period (exclusive, ISO date-time). Default: now.</param>
        /// <param name="outcome">"success", "failed", or empty for both.</param>
        [HttpGet]
        public async Task<IActionResult> Get(
            [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] int? userId, [FromQuery] int? propertyId,
            [FromQuery] string? module, [FromQuery] string? activityType, [FromQuery] string? outcome,
            [FromQuery] string? search, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
        {
            if (!await IsAdmin(ct)) return Denied();
            return Ok(await _mediator.Send(
                new AccessReportQuery(from, to, userId, propertyId, module, activityType, outcome, search, page, pageSize), ct));
        }

        /// <summary>The choices for the filters: users, properties, modules and activity types.</summary>
        [HttpGet("options")]
        public async Task<IActionResult> Options(CancellationToken ct)
        {
            if (!await IsAdmin(ct)) return Denied();
            return Ok(await _mediator.Send(new AccessReportOptionsQuery(), ct));
        }
    }
}
