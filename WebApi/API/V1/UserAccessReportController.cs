using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.UserAccessReport;
using PropertyMaster.Application.UserAccounts;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// User Access Report: every user and what they can do on each screen (change, view, hidden), worked out with the
    /// same rules the app uses to build their menu. System admins only (the SystemAdmins collection), checked here on
    /// every request; Menu Access Mapping cannot grant it. Everyone else gets 403.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/UserAccessReport")]
    public class UserAccessReportController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly ISystemAdminStore _admins;

        public UserAccessReportController(IMediator mediator, ISystemAdminStore admins)
        {
            _mediator = mediator;
            _admins = admins;
        }

        private int UserId => this.ActingUserId(0);

        private async Task<bool> IsAdmin(CancellationToken ct) =>
            !User.IsDemoGuest() && await _admins.IsSystemAdminAsync(UserId, ct);

        /// <summary>Every user, every screen, and each user's access to each screen they have a permission for.</summary>
        [HttpGet]
        public async Task<IActionResult> Get(CancellationToken ct)
        {
            if (!await IsAdmin(ct))
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "Only system admins can see the User Access Report." });
            return Ok(await _mediator.Send(new GetUserAccessReportQuery(), ct));
        }
    }
}
