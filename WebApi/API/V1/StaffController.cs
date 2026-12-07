using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.StaffMaster;
using PropertyMaster.Application.UserActivity.Attributes;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// Staff Master, and the shared Departments and Positions lists it picks from. Needs the "Staff" menu in the user's
    /// Menu Access Mapping ("write" to change anything). Staff are listed for the user's own properties only; a staff member
    /// can work at several properties. The demo guest login sees and changes only the demo property's staff, and can't
    /// change the shared lists.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/Staff")]
    public class StaffController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly IStaffMasterAccess _access;
        private readonly int _demoPropertyId;

        public StaffController(IMediator mediator, IStaffMasterAccess access, IConfiguration configuration)
        {
            _mediator = mediator;
            _access = access;
            _demoPropertyId = DemoGuest.DemoPropertyId(configuration);
        }

        private int UserId => this.ActingUserId(0);

        private async Task<StaffAccess> Access(CancellationToken ct)
        {
            // The demo guest is granted every menu automatically, so its permissions can't be trusted: the demo property only
            return User.IsDemoGuest() ? new StaffAccess(true, true, false, new[] { _demoPropertyId }) : await _access.ForUser(UserId, ct);
        }

        private ObjectResult Denied() =>
            StatusCode(StatusCodes.Status403Forbidden, new { message = "You do not have access to do this in Staff Master." });

        private ObjectResult UnknownList() => NotFound(new { message = "Unknown list. Use departments or positions." });

        /// <param name="propertyIds">The properties selected in the app; only their staff are listed (and only those the user has access to)</param>
        /// <param name="status">active, inactive, or empty for all</param>
        [HttpGet]
        [LogList("Staff")]
        public async Task<IActionResult> List([FromQuery] string? search, [FromQuery] int? departmentId, [FromQuery] int? positionId,
            [FromQuery] string? status, [FromQuery] int page, [FromQuery] int pageSize = 25, [FromQuery] List<int>? propertyIds = null,
            CancellationToken ct = default)
        {
            var access = await Access(ct);
            if (!access.CanView) return Denied();
            if (propertyIds is { Count: > 0 })
                access = access with { PropertyIds = access.PropertyIds.Intersect(propertyIds).ToList() };
            return Ok(await _mediator.Send(new GetStaffQuery(access, search, departmentId, positionId, status, page, pageSize), ct));
        }

        /// <summary>
        /// The data for the dashboard's staff widgets (Staff by Shift, Team Overview, New Starters): active staff grouped by
        /// shift and department, and recent hires. Same access as the Staff list: 403 without the Staff menu.
        /// </summary>
        /// <param name="propertyIds">The properties selected in the app (only those the user has access to are used)</param>
        [HttpGet("dashboard")]
        public async Task<IActionResult> Dashboard([FromQuery] List<int>? propertyIds = null, CancellationToken ct = default)
        {
            var access = await Access(ct);
            if (!access.CanView) return Denied();
            if (propertyIds is { Count: > 0 })
                access = access with { PropertyIds = access.PropertyIds.Intersect(propertyIds).ToList() };
            return Ok(await _mediator.Send(new GetStaffDashboardQuery(access), ct));
        }

        [HttpGet("{staffId:long}")]
        [LogView("Staff")]
        public async Task<IActionResult> Details(long staffId, CancellationToken ct)
        {
            var access = await Access(ct);
            return access.CanView ? Ok(await _mediator.Send(new GetStaffMemberQuery(access, staffId), ct)) : Denied();
        }

        [HttpPost]
        [LogCreate("Staff")]
        public async Task<IActionResult> Create([FromBody] SaveStaffRequest request, CancellationToken ct)
        {
            var access = await Access(ct);
            return access.CanEdit ? Ok(new { staffId = await _mediator.Send(new CreateStaffCommand(access, UserId, request), ct) }) : Denied();
        }

        [HttpPut("{staffId:long}")]
        [LogUpdate("Staff")]
        public async Task<IActionResult> Update(long staffId, [FromBody] SaveStaffRequest request, CancellationToken ct)
        {
            var access = await Access(ct);
            if (!access.CanEdit) return Denied();
            await _mediator.Send(new UpdateStaffCommand(access, UserId, staffId, request), ct);
            return NoContent();
        }

        /// <summary>Departments, positions (with how many staff have each) and shift suggestions.</summary>
        [HttpGet("options")]
        public async Task<IActionResult> Options(CancellationToken ct)
        {
            var access = await Access(ct);
            return access.CanView ? Ok(await _mediator.Send(new GetStaffOptionsQuery(access), ct)) : Denied();
        }

        /// <summary>
        /// App logins that can be linked to a staff member (users with access to one of the editor's properties), and whom
        /// each is already linked to. For editors only: it lists users' emails.
        /// </summary>
        [HttpGet("logins")]
        public async Task<IActionResult> Logins(CancellationToken ct)
        {
            var access = await Access(ct);
            return access.CanEdit ? Ok(await _mediator.Send(new GetLinkableUsersQuery(access), ct)) : Denied();
        }

        [HttpPost("{list}")]
        [LogCreate("Staff List Entry")]
        public async Task<IActionResult> AddListEntry(string list, [FromBody] SaveStaffListEntryRequest request, CancellationToken ct)
        {
            if (!StaffLists.TryParse(list, out var kind)) return UnknownList();
            var access = await Access(ct);
            return access.CanEditLists ? Ok(new { id = await _mediator.Send(new SaveStaffListEntryCommand(access, UserId, kind, null, request), ct) }) : Denied();
        }

        [HttpPut("{list}/{id:int}")]
        [LogUpdate("Staff List Entry")]
        public async Task<IActionResult> UpdateListEntry(string list, int id, [FromBody] SaveStaffListEntryRequest request, CancellationToken ct)
        {
            if (!StaffLists.TryParse(list, out var kind)) return UnknownList();
            var access = await Access(ct);
            if (!access.CanEditLists) return Denied();
            await _mediator.Send(new SaveStaffListEntryCommand(access, UserId, kind, id, request), ct);
            return NoContent();
        }

        [HttpDelete("{list}/{id:int}")]
        [LogDelete("Staff List Entry")]
        public async Task<IActionResult> DeleteListEntry(string list, int id, CancellationToken ct)
        {
            if (!StaffLists.TryParse(list, out var kind)) return UnknownList();
            var access = await Access(ct);
            if (!access.CanEditLists) return Denied();
            await _mediator.Send(new DeleteStaffListEntryCommand(access, kind, id), ct);
            return NoContent();
        }
    }
}
