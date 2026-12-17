using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.AdminSettings;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Application.UserActivity.Attributes;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// Admin Settings: the app's on/off switches. Master admin only, which today means a system admin (the SystemAdmins
    /// collection), checked here on every request; Menu Access Mapping cannot grant it. Everyone else gets 403.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/AdminSettings")]
    public class AdminSettingsController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly ISystemAdminStore _admins;

        public AdminSettingsController(IMediator mediator, ISystemAdminStore admins)
        {
            _mediator = mediator;
            _admins = admins;
        }

        private int UserId => this.ActingUserId(0);

        private async Task<bool> IsMasterAdmin(CancellationToken ct) =>
            !User.IsDemoGuest() && await _admins.IsSystemAdminAsync(UserId, ct);

        private ObjectResult Denied() =>
            StatusCode(StatusCodes.Status403Forbidden, new { message = "Only the master admin can use Admin Settings." });

        /// <summary>Every setting with its current value.</summary>
        [HttpGet]
        public async Task<IActionResult> List(CancellationToken ct)
        {
            if (!await IsMasterAdmin(ct)) return Denied();
            return Ok(await _mediator.Send(new GetAppSettingsQuery(), ct));
        }

        /// <summary>Value is for an on/off setting; IntValue is for a number setting.</summary>
        public sealed record SettingBody(bool Value, int? IntValue = null);

        /// <summary>Changes one setting: turns it on or off, or sets its number.</summary>
        [HttpPut("{key}")]
        [LogUpdate("Admin Setting", "Changed an admin setting")]
        public async Task<IActionResult> Set(string key, [FromBody] SettingBody body, CancellationToken ct)
        {
            if (!await IsMasterAdmin(ct)) return Denied();
            if (body == null) return BadRequest(new { message = "A value is required." });

            var definition = AppSettingKeys.Find(key);
            if (definition?.Kind == AppSettingKinds.Int)
            {
                if (body.IntValue is not int number)
                    return BadRequest(new { message = "A number is required for this setting." });
                if (number < definition.Min || number > definition.Max)
                    return BadRequest(new { message = $"Enter a number from {definition.Min} to {definition.Max}." });
                var saved = await _mediator.Send(new SetAppIntSettingCommand(UserId, key, number), ct);
                return saved ? Ok(new { message = "Setting saved." }) : NotFound(new { message = "That setting does not exist." });
            }

            var found = await _mediator.Send(new SetAppSettingCommand(UserId, key, body.Value), ct);
            return found ? Ok(new { message = "Setting saved." }) : NotFound(new { message = "That setting does not exist." });
        }
    }
}
