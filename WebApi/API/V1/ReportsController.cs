using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.Reports;
using PropertyMaster.Application.UserActivity.Attributes;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// Management reports. Every report comes back in the same shape (summary numbers, columns, rows).
    /// Signed-in users only, and each report also needs the user's Menu Access Mapping for that report.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/Reports")]
    public class ReportsController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly IReportAccessService _access;
        private readonly IUserPropertyScope _propertyScope;

        public ReportsController(IMediator mediator, IReportAccessService access, IUserPropertyScope propertyScope)
        {
            _mediator = mediator;
            _access = access;
            _propertyScope = propertyScope;
        }

        /// <summary>Keys of the reports the signed-in user may open (what the Angular route guard asks).</summary>
        [HttpGet("Access")]
        public async Task<ActionResult<IReadOnlyList<string>>> GetAccess(CancellationToken cancellationToken)
            => Ok(await _access.AllowedReportKeys(this.ActingUserId(0), cancellationToken));

        /// <summary>
        /// Runs a report. Only for properties the user has access to (the demo property for the guest login): the
        /// PropertyIds sent by the property selector can narrow that, never widen it.
        /// </summary>
        /// <param name="reportKey">revenue, occupancy, arrivals-departures, outstanding-payments or cancellations</param>
        [HttpGet("{reportKey}")]
        public async Task<ActionResult<ReportResult>> GetReport(string reportKey, [FromQuery] GetReportQuery query, CancellationToken cancellationToken)
        {
            if (!ReportCalculators.Catalog.ContainsKey(reportKey))
                return NotFound(new { message = $"Unknown report '{reportKey}'." });

            if (!await _access.CanView(this.ActingUserId(0), reportKey, cancellationToken))
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "You do not have access to this report." });

            var days = (query.To.Date - query.From.Date).TotalDays;
            if (query.From == default || query.To == default || Math.Abs(days) > 3660)
                return BadRequest(new { message = "Choose a valid date range (up to 10 years)." });

            // When this leaves no property, the query returns an empty report
            var allowed = await _propertyScope.PropertyIdsAsync(User, this.ActingUserId(0), cancellationToken);

            return Ok(await _mediator.Send(new GetReportQuery
            {
                ReportKey = reportKey,
                From = query.From,
                To = query.To,
                PropertyIds = PropertyScope.Narrow(allowed, query.PropertyIds),
                GroupBy = query.GroupBy
            }, cancellationToken));
        }
    }
}
