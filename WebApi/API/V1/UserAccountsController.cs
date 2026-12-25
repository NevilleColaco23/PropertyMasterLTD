using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Application.UserActivity.Attributes;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// User Account Master: every login in the system. System admins only (the SystemAdmins collection), checked here on
    /// every request; Menu Access Mapping cannot grant it. Everyone else gets 403, except "me", which tells the app
    /// whether to show the screen.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/UserAccounts")]
    public class UserAccountsController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly ISystemAdminStore _admins;

        public UserAccountsController(IMediator mediator, ISystemAdminStore admins)
        {
            _mediator = mediator;
            _admins = admins;
        }

        private int UserId => this.ActingUserId(0);

        private async Task<bool> IsAdmin(CancellationToken ct) =>
            !User.IsDemoGuest() && await _admins.IsSystemAdminAsync(UserId, ct);

        private ObjectResult Denied() =>
            StatusCode(StatusCodes.Status403Forbidden, new { message = "Only system admins can use User Account Master." });

        private IActionResult ToResult(UserAccountResult result) => result.Outcome switch
        {
            UserAccountOutcome.Ok => Ok(new { message = result.Message }),
            UserAccountOutcome.NotFound => NotFound(new { message = result.Message }),
            _ => BadRequest(new { message = result.Message })
        };

        /// <summary>Whether the signed-in user is a system admin.</summary>
        [HttpGet("me")]
        public async Task<IActionResult> Me(CancellationToken ct) => Ok(new { isSystemAdmin = await IsAdmin(ct) });

        /// <summary>Every user in the system, with their properties, and every property for the picker.</summary>
        [HttpGet]
        public async Task<IActionResult> List(CancellationToken ct)
        {
            if (!await IsAdmin(ct)) return Denied();
            return Ok(await _mediator.Send(new GetUserAccountsQuery(), ct));
        }

        [HttpPost("{userId:int}/activate")]
        [LogUpdate("User Account", "Activated a user login")]
        public async Task<IActionResult> Activate(int userId, CancellationToken ct)
        {
            if (!await IsAdmin(ct)) return Denied();
            return ToResult(await _mediator.Send(new SetUserActiveCommand(UserId, userId, true), ct));
        }

        [HttpPost("{userId:int}/deactivate")]
        [LogUpdate("User Account", "Deactivated a user login")]
        public async Task<IActionResult> Deactivate(int userId, CancellationToken ct)
        {
            if (!await IsAdmin(ct)) return Denied();
            return ToResult(await _mediator.Send(new SetUserActiveCommand(UserId, userId, false), ct));
        }

        public sealed record PropertiesBody(List<PropertyAccessChange> Properties);

        /// <summary>Replaces the user's property list: properties left out are removed.</summary>
        [HttpPut("{userId:int}/properties")]
        [LogUpdate("User Account", "Changed a user's property access")]
        public async Task<IActionResult> SetProperties(int userId, [FromBody] PropertiesBody body, CancellationToken ct)
        {
            if (!await IsAdmin(ct)) return Denied();
            return ToResult(await _mediator.Send(new SetUserPropertiesCommand(UserId, userId, body?.Properties ?? new()), ct));
        }

        [HttpPost("{userId:int}/resend-activation")]
        [LogUpdate("User Account", "Resent a user's activation email")]
        public async Task<IActionResult> ResendActivation(int userId, CancellationToken ct)
        {
            if (!await IsAdmin(ct)) return Denied();
            return ToResult(await _mediator.Send(new ResendActivationCommand(userId), ct));
        }

        /// <summary>For another user who lost their phone: switches their two-step login off and ends their sessions.</summary>
        [HttpDelete("{userId:int}/two-factor")]
        [LogUpdate("User Account", "Switched off a user's two-step login")]
        public async Task<IActionResult> TurnOffTwoFactor(int userId, CancellationToken ct)
        {
            if (!await IsAdmin(ct)) return Denied();
            return ToResult(await _mediator.Send(new TurnOffTwoFactorCommand(UserId, userId), ct));
        }

        [HttpPost("{userId:int}/system-admin")]
        [LogUpdate("User Account", "Made a user a system admin")]
        public async Task<IActionResult> GrantAdmin(int userId, CancellationToken ct)
        {
            if (!await IsAdmin(ct)) return Denied();
            return ToResult(await _mediator.Send(new SetSystemAdminCommand(UserId, userId, true), ct));
        }

        [HttpDelete("{userId:int}/system-admin")]
        [LogUpdate("User Account", "Removed a user's system admin rights")]
        public async Task<IActionResult> RevokeAdmin(int userId, CancellationToken ct)
        {
            if (!await IsAdmin(ct)) return Denied();
            return ToResult(await _mediator.Send(new SetSystemAdminCommand(UserId, userId, false), ct));
        }

        /// <summary>EnabledUntil is the last day the user may use the assistant (empty: no end date). DailyLimit empty: use the Admin Settings default.</summary>
        public sealed record AssistantBody(bool Enabled, DateTime? EnabledUntil, int? DailyLimit);

        /// <summary>Sets a user's access to the AI assistant: on or off, an optional end date, and an optional own daily limit.</summary>
        [HttpPut("{userId:int}/assistant")]
        [LogUpdate("User Account", "Changed a user's AI assistant access")]
        public async Task<IActionResult> SetAssistant(int userId, [FromBody] AssistantBody body, CancellationToken ct)
        {
            if (!await IsAdmin(ct)) return Denied();
            if (body == null) return BadRequest(new { message = "The assistant settings are required." });
            return ToResult(await _mediator.Send(
                new PropertyMaster.Application.Assistant.SetUserAssistantAccessCommand(UserId, userId, body.Enabled, body.EnabledUntil, body.DailyLimit), ct));
        }
    }
}
