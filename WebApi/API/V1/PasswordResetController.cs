using Microsoft.AspNetCore.RateLimiting;
using PropertyMaster.Application.UserActivity.Attributes;
using PropertyMaster.Infrastructure.Authentication.Core.Services;

namespace PropertyMaster.WebApi.API.V1
{
    public record ForgotPasswordDto
    {
        [Required, EmailAddress]
        public string Email { get; init; } = null!;
    }

    public record ResetPasswordDto
    {
        public int UserId { get; init; }

        [Required]
        public string Token { get; init; } = null!;

        [Required]
        public string NewPassword { get; init; } = null!;
    }

    /// <summary>"Forgot password": both steps are for people who cannot sign in, so neither needs a login.</summary>
    [AllowAnonymous]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiVersion}/account")]
    public class PasswordResetController : ControllerBase
    {
        /// <summary>The same for every address, so this can't be used to find out who is registered.</summary>
        public const string ForgotPasswordMessage =
            "If that address has an account, a link to choose a new password is on its way. Check your inbox and spam folder.";

        private readonly IPasswordResetService _passwords;

        public PasswordResetController(IPasswordResetService passwords) => _passwords = passwords;

        [HttpPost("ForgotPassword")]
        [EnableRateLimiting(AccountEmailRateLimit.PolicyName)]
        [LogCreate("User Account", Description = "Asked for a password reset link")]
        public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto?.Email)) return BadRequest(new { message = "Email is required.", success = false });

            await _passwords.RequestAsync(dto.Email);
            return Ok(new { message = ForgotPasswordMessage, success = true });
        }

        [HttpPost("ResetPassword")]
        [EnableRateLimiting(LoginRateLimit.PolicyName)]
        [LogUpdate("User Account", Description = "Reset a password with an emailed link")]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto?.Token) || string.IsNullOrEmpty(dto.NewPassword))
                return BadRequest(new { message = "The link and a new password are required.", success = false });

            var (success, message) = await _passwords.ResetAsync(dto.UserId, dto.Token, dto.NewPassword);
            return success ? Ok(new { message, success }) : BadRequest(new { message, success });
        }
    }
}
