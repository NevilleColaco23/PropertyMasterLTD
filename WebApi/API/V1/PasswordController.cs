using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.RateLimiting;
using PropertyMaster.Application.UserActivity.Attributes;
using PropertyMaster.Infrastructure.Authentication;
using PropertyMaster.Infrastructure.Authentication.Core.Services;

namespace PropertyMaster.WebApi.API.V1
{
    public record ChangePasswordDto
    {
        [Required]
        public string CurrentPassword { get; init; } = null!;

        [Required]
        public string NewPassword { get; init; } = null!;
    }

    /// <summary>Changing the password while signed in (the Profile page). Forgot password is in PasswordResetController.</summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiVersion}/account")]
    public class PasswordController : ControllerBase
    {
        private readonly IPasswordResetService _passwords;
        private readonly RefreshCookie _refreshCookie;

        public PasswordController(IPasswordResetService passwords, RefreshCookie refreshCookie)
            => (_passwords, _refreshCookie) = (passwords, refreshCookie);

        /// <summary>
        /// Ends every session and API token of the user, so they log in again. A wrong password answers 400, not 401:
        /// the app would take a 401 as an expired session and send the passwords again.
        /// </summary>
        [HttpPost("ChangePassword")]
        [EnableRateLimiting(LoginRateLimit.PolicyName)]
        [NotForDemoGuest("The password of the demo guest cannot be changed.")]
        [LogUpdate("User Account", Description = "Changed their password")]
        public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordDto dto)
        {
            // An external (Google) sign-in has no account here, and so no password
            if (!int.TryParse(User.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId))
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "You signed in with an external account, so there is no password to change here.", success = false });

            var (success, message) = await _passwords.ChangeAsync(userId, User.FindFirstValue(JwtRegisteredClaimNames.UniqueName) ?? "",
                dto.CurrentPassword, dto.NewPassword);
            if (!success) return BadRequest(new { message, success });

            _refreshCookie.Clear(Response);
            return Ok(new { message, success });
        }
    }
}
