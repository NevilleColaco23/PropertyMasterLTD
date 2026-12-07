using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.Dashboard.Commands;
using PropertyMaster.Application.Dashboard.DTOs;
using PropertyMaster.Application.Dashboard.Queries;
using PropertyMaster.Application.UserActivity.Attributes;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// Dashboard customization API controller.
    ///
    /// Who and which properties are decided on the server, never taken from the request:
    /// - The user is the signed-in user (the token's "sub"). The userId in routes and query strings is still accepted,
    ///   so existing clients keep working, but it is ignored.
    /// - Data is limited to the properties the user has access to (the demo property for the guest login). The
    ///   propertyIds sent by the property selector can narrow that, never widen it. When that leaves no property the
    ///   endpoint returns an empty result without querying: to the handlers an empty list means "every property".
    /// </summary>
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiVersion}/dashboard")]
    public class DashboardController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly IUserPropertyScope _propertyScope;

        public DashboardController(IMediator mediator, IUserPropertyScope propertyScope)
        {
            _mediator = mediator;
            _propertyScope = propertyScope;
        }

        /// <summary>The signed-in user's id; 0 when the token has no numeric user (e.g. an external login).</summary>
        private int SignedInUserId => this.ActingUserId(0);

        /// <summary>The requested properties the user may see, or all of theirs when none were requested.</summary>
        private async Task<List<int>> AllowedPropertyIds(IEnumerable<int>? requested)
        {
            var allowed = await _propertyScope.PropertyIdsAsync(User, SignedInUserId, HttpContext.RequestAborted);
            return PropertyScope.Narrow(allowed, requested);
        }

        private ObjectResult NoSignedInUser() =>
            StatusCode(StatusCodes.Status403Forbidden, new { message = "Dashboards can only be changed by a signed-in user." });

        private static KpiValueResponse EmptyKpi(string widgetId) =>
            new KpiValueResponse { WidgetId = widgetId, Value = 0, ShowTrend = false, CalculatedAt = DateTime.UtcNow };

        /// <summary>
        /// Get the signed-in user's dashboard configuration
        /// </summary>
        /// <param name="userId">Ignored: the signed-in user is used</param>
        /// <param name="defaultOnly">Get only default dashboard</param>
        /// <returns>Dashboard configuration</returns>
        [HttpGet("user/{userId}")]
        [ProducesResponseType(typeof(DashboardConfigurationDTO), 200)]
        [ProducesResponseType(404)]
        [LogView("Dashboard", Description = "User viewed their dashboard configuration")]
        public async Task<ActionResult<DashboardConfigurationDTO>> GetUserDashboard(int userId, [FromQuery] bool defaultOnly = true)
        {
            var result = SignedInUserId > 0
                ? await _mediator.Send(new GetDashboardByUserIdQuery
                {
                    UserId = SignedInUserId,
                    DefaultOnly = defaultOnly
                })
                : null;

            if (result == null)
                return NotFound(new { message = "Dashboard not found. Please create a dashboard or use a template." });

            return Ok(result);
        }

        /// <summary>
        /// Get all dashboards of the signed-in user
        /// </summary>
        /// <param name="userId">Ignored: the signed-in user is used</param>
        /// <returns>List of dashboard configurations</returns>
        [HttpGet("user/{userId}/all")]
        [ProducesResponseType(typeof(List<DashboardConfigurationDTO>), 200)]
        [LogList("Dashboards", Description = "User viewed all their dashboards")]
        public async Task<ActionResult<List<DashboardConfigurationDTO>>> GetAllUserDashboards(int userId)
        {
            if (SignedInUserId <= 0)
                return Ok(new List<DashboardConfigurationDTO>());

            var result = await _mediator.Send(new GetUserDashboardsQuery { UserId = SignedInUserId });
            return Ok(result);
        }

        /// <summary>
        /// Save the signed-in user's dashboard configuration (create or update). The UserId in the body is ignored.
        /// </summary>
        /// <param name="command">Dashboard configuration</param>
        /// <returns>Dashboard ID</returns>
        [HttpPost]
        [ProducesResponseType(typeof(string), 201)]
        [ProducesResponseType(400)]
        [ProducesResponseType(403)]
        [LogCreate("Dashboard", EntityIdProperty = "Id")]
        public async Task<ActionResult<string>> SaveDashboard([FromBody] SaveDashboardConfigurationCommand command)
        {
            if (SignedInUserId <= 0)
                return NoSignedInUser();
            command.UserId = SignedInUserId;

            try
            {
                var id = await _mediator.Send(command);

                if (string.IsNullOrEmpty(command.Id))
                {
                    return CreatedAtAction(nameof(GetUserDashboard), new { userId = command.UserId }, new { id });
                }

                return Ok(new { id });
            }
            catch (UnauthorizedAccessException ex)
            {
                // Forbid(string) would take the text as an authentication scheme name and fail with a 500
                return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
            }
        }

        /// <summary>
        /// Delete one of the signed-in user's dashboards
        /// </summary>
        /// <param name="id">Dashboard ID</param>
        /// <param name="userId">Ignored: the signed-in user is used</param>
        /// <returns>Success status</returns>
        [HttpDelete("{id}")]
        [ProducesResponseType(204)]
        [ProducesResponseType(404)]
        [LogDelete("Dashboard")]
        public async Task<ActionResult> DeleteDashboard(string id, [FromQuery] int userId)
        {
            var result = SignedInUserId > 0 && await _mediator.Send(new DeleteDashboardConfigurationCommand
            {
                Id = id,
                UserId = SignedInUserId
            });

            if (!result)
                return NotFound(new { message = "Dashboard not found or access denied" });

            return NoContent();
        }

        /// <summary>
        /// Set one of the signed-in user's dashboards as their default
        /// </summary>
        /// <param name="id">Dashboard ID</param>
        /// <param name="userId">Ignored: the signed-in user is used</param>
        /// <returns>Success status</returns>
        [HttpPost("{id}/set-default")]
        [ProducesResponseType(200)]
        [ProducesResponseType(404)]
        [LogUpdate("Dashboard", Description = "Set dashboard as default")]
        public async Task<ActionResult> SetDefaultDashboard(string id, [FromQuery] int userId)
        {
            var result = SignedInUserId > 0 && await _mediator.Send(new SetDefaultDashboardCommand
            {
                DashboardId = id,
                UserId = SignedInUserId
            });

            if (!result)
                return NotFound(new { message = "Dashboard not found or access denied" });

            return Ok(new { message = "Dashboard set as default" });
        }

        /// <summary>
        /// Reset the signed-in user's default dashboard to a template. The UserId in the body is ignored.
        /// </summary>
        /// <param name="command">Reset command with the template ID</param>
        /// <returns>New dashboard ID</returns>
        [HttpPost("reset-to-template")]
        [ProducesResponseType(typeof(string), 200)]
        [ProducesResponseType(403)]
        [ProducesResponseType(404)]
        [LogUpdate("Dashboard", Description = "Reset dashboard to template")]
        public async Task<ActionResult<string>> ResetToTemplate([FromBody] ResetDashboardToTemplateCommand command)
        {
            if (SignedInUserId <= 0)
                return NoSignedInUser();
            command.UserId = SignedInUserId;

            try
            {
                var id = await _mediator.Send(command);
                return Ok(new { id, message = "Dashboard reset to template successfully" });
            }
            catch (ArgumentException ex)
            {
                return NotFound(new { message = ex.Message });
            }
        }

        /// <summary>
        /// Get widget library
        /// </summary>
        /// <param name="category">Optional category filter</param>
        /// <param name="activeOnly">Return only active widgets</param>
        /// <returns>List of available widgets</returns>
        [HttpGet("widgets")]
        [ProducesResponseType(typeof(List<WidgetLibraryItemDTO>), 200)]
        [LogList("Widgets", Description = "User browsed widget library")]
        public async Task<ActionResult<List<WidgetLibraryItemDTO>>> GetWidgetLibrary(
            [FromQuery] string? category = null,
            [FromQuery] bool activeOnly = true)
        {
            var result = await _mediator.Send(new GetWidgetLibraryQuery
            {
                Category = category,
                ActiveOnly = activeOnly
            });

            return Ok(result);
        }

        /// <summary>
        /// Get dashboard templates
        /// </summary>
        /// <param name="roleId">Optional role ID filter</param>
        /// <param name="publicOnly">Return only public templates</param>
        /// <returns>List of dashboard templates</returns>
        [HttpGet("templates")]
        [ProducesResponseType(typeof(List<DashboardTemplateDTO>), 200)]
        [LogList("Dashboard Templates", Description = "User browsed dashboard templates")]
        public async Task<ActionResult<List<DashboardTemplateDTO>>> GetDashboardTemplates(
            [FromQuery] int? roleId = null,
            [FromQuery] bool publicOnly = true)
        {
            var result = await _mediator.Send(new GetDashboardTemplatesQuery
            {
                RoleId = roleId,
                PublicOnly = publicOnly
            });

            return Ok(result);
        }

        // ==========================================
        // PHASE 4: REAL DATA KPI ENDPOINTS
        // ==========================================

        /// <summary>
        /// Get total properties KPI value: the user's accessible properties (narrowed by propertyIds)
        /// </summary>
        /// <param name="userId">Ignored: the signed-in user is used</param>
        /// <param name="propertyIds">Optional property IDs to narrow to</param>
        /// <returns>KPI value with trend</returns>
        [HttpGet("kpi/total-properties")]
        [ProducesResponseType(typeof(KpiValueResponse), 200)]
        public async Task<ActionResult<KpiValueResponse>> GetTotalPropertiesKpi(
            [FromQuery] int userId,
            [FromQuery] List<int>? propertyIds = null)
        {
            var allowed = await AllowedPropertyIds(propertyIds);
            if (allowed.Count == 0)
                return Ok(EmptyKpi("total-properties"));

            var result = await _mediator.Send(new GetTotalPropertiesQuery { UserId = SignedInUserId, PropertyIds = allowed });
            return Ok(result);
        }

        /// <summary>
        /// Get total rooms KPI value: active rooms of the user's accessible properties (narrowed by propertyIds)
        /// </summary>
        /// <param name="userId">Ignored: the signed-in user is used</param>
        /// <param name="propertyIds">Optional property IDs to narrow to</param>
        /// <returns>KPI value</returns>
        [HttpGet("kpi/total-rooms")]
        [ProducesResponseType(typeof(KpiValueResponse), 200)]
        public async Task<ActionResult<KpiValueResponse>> GetTotalRoomsKpi(
            [FromQuery] int userId,
            [FromQuery] List<int>? propertyIds = null)
        {
            var allowed = await AllowedPropertyIds(propertyIds);
            if (allowed.Count == 0)
                return Ok(EmptyKpi("total-rooms"));

            var result = await _mediator.Send(new GetTotalRoomsQuery { UserId = SignedInUserId, PropertyIds = allowed });
            return Ok(result);
        }

        /// <summary>
        /// Get bookings today KPI value
        /// </summary>
        /// <param name="userId">Ignored: the signed-in user is used</param>
        /// <param name="propertyIds">Optional property IDs to narrow to</param>
        /// <returns>KPI value with trend</returns>
        [HttpGet("kpi/bookings-today")]
        [ProducesResponseType(typeof(KpiValueResponse), 200)]
        public async Task<ActionResult<KpiValueResponse>> GetBookingsTodayKpi(
            [FromQuery] int userId,
            [FromQuery] List<int>? propertyIds = null)
        {
            var allowed = await AllowedPropertyIds(propertyIds);
            if (allowed.Count == 0)
                return Ok(EmptyKpi("bookings-today"));

            var result = await _mediator.Send(new GetBookingsTodayQuery
            {
                UserId = SignedInUserId,
                PropertyIds = allowed
            });
            return Ok(result);
        }

        /// <summary>
        /// Get occupancy rate KPI value
        /// </summary>
        /// <param name="userId">Ignored: the signed-in user is used</param>
        /// <param name="propertyIds">Optional property IDs to narrow to</param>
        /// <returns>KPI value with trend</returns>
        [HttpGet("kpi/occupancy-rate")]
        [ProducesResponseType(typeof(KpiValueResponse), 200)]
        public async Task<ActionResult<KpiValueResponse>> GetOccupancyRateKpi(
            [FromQuery] int userId,
            [FromQuery] List<int>? propertyIds = null)
        {
            var allowed = await AllowedPropertyIds(propertyIds);
            if (allowed.Count == 0)
                return Ok(EmptyKpi("occupancy-rate"));

            var result = await _mediator.Send(new GetOccupancyRateQuery
            {
                UserId = SignedInUserId,
                PropertyIds = allowed
            });
            return Ok(result);
        }

        // ==========================================
        // PHASE 4: ACTIVITY DATA ENDPOINTS
        // ==========================================

        /// <summary>
        /// Get the signed-in user's recent activity for the dashboard
        /// </summary>
        /// <param name="userId">Ignored: the signed-in user is used</param>
        /// <param name="limit">Number of items to return</param>
        /// <returns>List of recent activities</returns>
        [HttpGet("activity/recent")]
        [ProducesResponseType(typeof(List<ActivityItemResponse>), 200)]
        public async Task<ActionResult<List<ActivityItemResponse>>> GetRecentActivity(
            [FromQuery] int userId,
            [FromQuery] int limit = 10)
        {
            if (SignedInUserId <= 0)
                return Ok(new List<ActivityItemResponse>());

            var result = await _mediator.Send(new GetRecentActivityQuery
            {
                UserId = SignedInUserId,
                Limit = limit,
                PropertyIds = await AllowedPropertyIds(null)
            });
            return Ok(result);
        }

        /// <summary>
        /// Get recent bookings for dashboard
        /// </summary>
        /// <param name="userId">Ignored: the signed-in user is used</param>
        /// <param name="limit">Number of items to return</param>
        /// <param name="propertyIds">Optional property IDs to narrow to</param>
        /// <returns>List of recent bookings</returns>
        [HttpGet("activity/recent-bookings")]
        [ProducesResponseType(typeof(List<RecentBookingResponse>), 200)]
        public async Task<ActionResult<List<RecentBookingResponse>>> GetRecentBookings(
            [FromQuery] int userId,
            [FromQuery] int limit = 10,
            [FromQuery] List<int>? propertyIds = null)
        {
            var allowed = await AllowedPropertyIds(propertyIds);
            if (allowed.Count == 0)
                return Ok(new List<RecentBookingResponse>());

            var result = await _mediator.Send(new GetRecentBookingsQuery
            {
                UserId = SignedInUserId,
                Limit = limit,
                PropertyIds = allowed
            });
            return Ok(result);
        }

        /// <summary>
        /// Universal widget data: runs the DataSource definition stored on the widget's WidgetLibrary document
        /// </summary>
        /// <param name="widgetId">The widget's WidgetId</param>
        /// <param name="limit">Maximum number of rows to return</param>
        /// <param name="propertyIds">Optional property IDs to narrow to</param>
        [HttpGet("widgets/{widgetId}/data")]
        [ProducesResponseType(typeof(WidgetDataResponse), 200)]
        public async Task<ActionResult<WidgetDataResponse>> GetWidgetData(
            [FromRoute] string widgetId,
            [FromQuery] int limit = 10,
            [FromQuery] List<int>? propertyIds = null)
        {
            var allowed = await AllowedPropertyIds(propertyIds);
            if (allowed.Count == 0)
                return Ok(new WidgetDataResponse());

            try
            {
                var result = await _mediator.Send(new GetWidgetDataQuery
                {
                    WidgetId = widgetId,
                    Limit = limit,
                    PropertyIds = allowed
                });
                return result == null ? NotFound(new { message = $"Widget '{widgetId}' has no data source" }) : Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        /// <summary>
        /// Get calendar events for dashboard
        /// </summary>
        /// <param name="userId">Ignored: the signed-in user is used</param>
        /// <param name="startDate">Start date for events</param>
        /// <param name="endDate">End date for events</param>
        /// <param name="propertyIds">Optional property IDs to narrow to</param>
        /// <returns>List of calendar events</returns>
        [HttpGet("activity/calendar-events")]
        [ProducesResponseType(typeof(List<CalendarEventResponse>), 200)]
        public async Task<ActionResult<List<CalendarEventResponse>>> GetCalendarEvents(
            [FromQuery] int userId,
            [FromQuery] DateTime? startDate = null,
            [FromQuery] DateTime? endDate = null,
            [FromQuery] List<int>? propertyIds = null)
        {
            var allowed = await AllowedPropertyIds(propertyIds);
            if (allowed.Count == 0)
                return Ok(new List<CalendarEventResponse>());

            var start = startDate ?? DateTime.UtcNow.Date.AddDays(-30);
            var end = endDate ?? DateTime.UtcNow.Date.AddDays(30);

            var result = await _mediator.Send(new GetCalendarEventsQuery
            {
                UserId = SignedInUserId,
                StartDate = start,
                EndDate = end,
                PropertyIds = allowed
            });
            return Ok(result);
        }

        /// <summary>
        /// Get booking trends for chart widget
        /// </summary>
        /// <param name="userId">Ignored: the signed-in user is used</param>
        /// <param name="daysBack">Number of days to look back (default: 30)</param>
        /// <param name="groupBy">Grouping: day, week, or month (default: day)</param>
        /// <param name="propertyIds">Optional property IDs to narrow to</param>
        /// <returns>Booking trends data</returns>
        [HttpGet("activity/booking-trends")]
        [ProducesResponseType(typeof(BookingTrendsResponse), 200)]
        public async Task<ActionResult<BookingTrendsResponse>> GetBookingTrends(
            [FromQuery] int userId,
            [FromQuery] int daysBack = 30,
            [FromQuery] string groupBy = "day",
            [FromQuery] List<int>? propertyIds = null)
        {
            var allowed = await AllowedPropertyIds(propertyIds);
            if (allowed.Count == 0)
                return Ok(new BookingTrendsResponse());

            var result = await _mediator.Send(new GetBookingTrendsQuery
            {
                UserId = SignedInUserId,
                DaysBack = daysBack,
                GroupBy = groupBy,
                PropertyIds = allowed
            });
            return Ok(result);
        }

        // ==========================================
        // ROOM PLANNER ENDPOINTS
        // ==========================================

        /// <summary>
        /// Get rooms for room planner (Gantt chart view)
        /// </summary>
        /// <param name="userId">Ignored: the signed-in user is used</param>
        /// <param name="propertyIds">Optional property IDs to narrow to</param>
        /// <param name="activeOnly">Return only active rooms</param>
        /// <returns>List of rooms with details</returns>
        [HttpGet("rooms")]
        [ProducesResponseType(typeof(List<PropertyMaster.Application.Dashboard.DTOs.GetRoomListDTO>), 200)]
        [LogList("Rooms", Description = "User viewed room planner data")]
        public async Task<ActionResult<List<PropertyMaster.Application.Dashboard.DTOs.GetRoomListDTO>>> GetRoomsByProperty(
            [FromQuery] int userId,
            [FromQuery] List<int>? propertyIds = null,
            [FromQuery] bool activeOnly = true)
        {
            var allowed = await AllowedPropertyIds(propertyIds);
            if (allowed.Count == 0)
                return Ok(new List<PropertyMaster.Application.Dashboard.DTOs.GetRoomListDTO>());

            var result = await _mediator.Send(new GetRoomsByPropertyQuery
            {
                UserId = SignedInUserId,
                PropertyIds = allowed,
                ActiveOnly = activeOnly
            });
            return Ok(result);
        }

        /// <summary>
        /// Get bookings with guest details for room planner
        /// </summary>
        /// <param name="userId">Ignored: the signed-in user is used</param>
        /// <param name="startDate">Start date for bookings</param>
        /// <param name="endDate">End date for bookings</param>
        /// <param name="propertyIds">Optional property IDs to narrow to</param>
        /// <returns>List of bookings with guest details</returns>
        [HttpGet("bookings-with-guests")]
        [ProducesResponseType(typeof(List<BookingWithGuestDTO>), 200)]
        [LogList("Bookings with Guests", Description = "User viewed bookings with guest details")]
        public async Task<ActionResult<List<BookingWithGuestDTO>>> GetBookingsWithGuests(
            [FromQuery] int userId,
            [FromQuery] DateTime? startDate = null,
            [FromQuery] DateTime? endDate = null,
            [FromQuery] List<int>? propertyIds = null)
        {
            var allowed = await AllowedPropertyIds(propertyIds);
            if (allowed.Count == 0)
                return Ok(new List<BookingWithGuestDTO>());

            var start = startDate ?? DateTime.UtcNow.Date.AddDays(-30);
            var end = endDate ?? DateTime.UtcNow.Date.AddDays(60);

            var result = await _mediator.Send(new GetBookingsWithGuestsQuery
            {
                UserId = SignedInUserId,
                StartDate = start,
                EndDate = end,
                PropertyIds = allowed
            });
            return Ok(result);
        }
    }
}
