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

        public ReportsController(IMediator mediator, IReportAccessService access)
        {
            _mediator = mediator;
            _access = access;
        }

        /// <summary>Keys of the reports the signed-in user may open (what the Angular route guard asks).</summary>
        [HttpGet("Access")]
        public async Task<ActionResult<IReadOnlyList<string>>> GetAccess(CancellationToken cancellationToken)
            => Ok(await _access.AllowedReportKeys(this.ActingUserId(0), cancellationToken));

        /// <param name="reportKey">revenue, occupancy, arrivals-departures, outstanding-payments or cancellations</param>
        [HttpGet("{reportKey}")]
        [LogList("Reports")]
        public async Task<ActionResult<ReportResult>> GetReport(string reportKey, [FromQuery] GetReportQuery query, CancellationToken cancellationToken)
        {
            if (!ReportCalculators.Catalog.ContainsKey(reportKey))
                return NotFound(new { message = $"Unknown report '{reportKey}'." });

            if (!await _access.CanView(this.ActingUserId(0), reportKey, cancellationToken))
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "You do not have access to this report." });

            var days = (query.To.Date - query.From.Date).TotalDays;
            if (query.From == default || query.To == default || Math.Abs(days) > 3660)
                return BadRequest(new { message = "Choose a valid date range (up to 10 years)." });

            return Ok(await _mediator.Send(new GetReportQuery
            {
                ReportKey = reportKey,
                From = query.From,
                To = query.To,
                PropertyIds = query.PropertyIds,
                GroupBy = query.GroupBy
            }, cancellationToken));
        }
    }
}
