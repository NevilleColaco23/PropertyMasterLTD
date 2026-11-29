using MediatR;
using Microsoft.AspNetCore.Mvc;
using MyWarehouse.Application.Reports;
using MyWarehouse.Application.UserActivity.Attributes;

namespace MyWarehouse.WebApi.API.V1
{
    /// <summary>Management reports. Every report comes back in the same shape (summary numbers, columns, rows).</summary>
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/Reports")]
    public class ReportsController : ControllerBase
    {
        private readonly IMediator _mediator;

        public ReportsController(IMediator mediator) => _mediator = mediator;

        /// <param name="reportKey">revenue, occupancy, arrivals-departures, outstanding-payments or cancellations</param>
        [HttpGet("{reportKey}")]
        [LogList("Reports")]
        public async Task<ActionResult<ReportResult>> GetReport(string reportKey, [FromQuery] GetReportQuery query)
        {
            if (!ReportCalculators.Catalog.ContainsKey(reportKey))
                return NotFound(new { message = $"Unknown report '{reportKey}'." });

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
            }));
        }
    }
}
