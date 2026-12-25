using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using PropertyMaster.Application.UserActivity.Attributes;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.TwoFactor;
using PropertyMaster.Infrastructure.Models;

namespace PropertyMaster.WebApi.API.V1
{
    public record TwoFactorPasswordDto
    {
        [Required]
        public string Password { get; init; } = null!;
    }

    public record TwoFactorCodeDto
    {
        [Required, MaxLength(50)]
        public string Code { get; init; } = null!;
    }

    public record TwoFactorPasswordAndCodeDto
    {
        [Required]
        public string Password { get; init; } = null!;

        /// <summary>A code of the authenticator app, or a recovery code.</summary>
        [Required, MaxLength(50)]
        public string Code { get; init; } = null!;
    }

    /// <summary>
    /// The signed-in user's own two-step login (the Profile page). A wrong password or code answers 400, not 401: the
    /// app would take a 401 as an expired session. A system admin's switch for someone else is in UserAccountsController.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiVersion}/account/two-factor")]
    [NotForDemoGuest("The demo guest can't use two-step login.")]
    public class TwoFactorController : ControllerBase
    {
        public const string NotAvailableMessage = "Two-step login can't be switched on right now. Please contact your administrator.";

        private readonly ITwoFactorService _twoFactor;
        private readonly IUserService _signIn;
        private readonly UserManager<ApplicationUserIdentity> _users;
        private readonly ActivityDetails? _activity;

        public TwoFactorController(ITwoFactorService twoFactor, IUserService signIn, UserManager<ApplicationUserIdentity> users,
            ActivityDetails? activity = null)
            => (_twoFactor, _signIn, _users, _activity) = (twoFactor, signIn, users, activity);

        [HttpGet]
        public async Task<IActionResult> Status()
        {
            // An external (Google) sign-in has no account here, and so no two-step login
            if (UserId is not { } userId) return Ok(new TwoFactorStatus(false, false, 0));
            return Ok(await _twoFactor.StatusAsync(userId));
        }

        /// <summary>A new key for the authenticator app. Nothing changes at login until <see cref="Enable"/>.</summary>
        [HttpPost("setup")]
        [EnableRateLimiting(LoginRateLimit.PolicyName)]
        public async Task<IActionResult> Setup([FromBody] TwoFactorPasswordDto dto)
        {
            var (user, refused) = await PasswordOf(dto.Password);
            if (user == null) return refused!;
            if (await _twoFactor.IsEnabledAsync(user.Id)) return Refused("Two-step login is on already.");

            return await _twoFactor.StartSetupAsync(user) is { } setup
                ? Secret(new { key = setup.Key, uri = setup.Uri })
                : Refused(NotAvailableMessage);
        }

        /// <summary>Switches it on with the first code of the app. The recovery codes can't be shown again.</summary>
        [HttpPost("enable")]
        [EnableRateLimiting(LoginRateLimit.PolicyName)]
        [LogUpdate("User Account", "Switched two-step login on")]
        public async Task<IActionResult> Enable([FromBody] TwoFactorCodeDto dto)
        {
            var user = UserId is { } id ? await _users.FindByIdAsync(id.ToString()) : null;
            if (user == null) return NoAccount();

            var (result, codes) = await _twoFactor.FinishSetupAsync(user, dto.Code);
            if (result == TwoFactorCheck.StartAgain) return Refused("This took too long. Please start again.");
            if (result == TwoFactorCheck.AppCodesUnavailable) return Refused(NotAvailableMessage);
            if (result != TwoFactorCheck.Accepted) return WrongCode(result);

            Log("switched on", "switch on", user.Id, "two-step login");
            return Secret(new { recoveryCodes = codes });
        }

        /// <summary>New recovery codes. The old ones stop working.</summary>
        [HttpPost("recovery-codes")]
        [EnableRateLimiting(LoginRateLimit.PolicyName)]
        [LogUpdate("User Account", "Made new recovery codes")]
        public async Task<IActionResult> NewRecoveryCodes([FromBody] TwoFactorPasswordAndCodeDto dto)
        {
            var (user, refused) = await PasswordAndCodeOf(dto);
            if (user == null) return refused!;
            if (await _twoFactor.NewRecoveryCodesAsync(user.Id) is not { } codes) return NotOn();

            Log("made new", "make new", user.Id, "recovery codes for two-step login");
            return Secret(new { recoveryCodes = codes });
        }

        [HttpPost("disable")]
        [EnableRateLimiting(LoginRateLimit.PolicyName)]
        [LogUpdate("User Account", "Switched two-step login off")]
        public async Task<IActionResult> Disable([FromBody] TwoFactorPasswordAndCodeDto dto)
        {
            var (user, refused) = await PasswordAndCodeOf(dto);
            if (user == null) return refused!;
            if (!await _twoFactor.TurnOffAsync(user.Id)) return NotOn();

            Log("switched off", "switch off", user.Id, "two-step login");
            return Ok(new { message = "Two-step login is off." });
        }

        private int? UserId => int.TryParse(User.FindFirstValue(JwtRegisteredClaimNames.Sub), out var id) ? id : null;

        private void Log(string done, string attempted, int userId, string what) =>
            _activity?.Describe(done, attempted, "User Account", userId.ToString(), what);

        private BadRequestObjectResult Refused(string message) => BadRequest(new { message });
        private BadRequestObjectResult NotOn() => Refused("Two-step login is not on.");
        private ObjectResult NoAccount() =>
            StatusCode(StatusCodes.Status403Forbidden, new { message = "This sign-in has no Property Master password." });

        private BadRequestObjectResult WrongCode(TwoFactorCheck result) => Refused(result switch
        {
            TwoFactorCheck.LockedOut => PasswordResetService.LockedMessage.Replace("wrong passwords", "wrong passwords or codes"),
            TwoFactorCheck.AppCodesUnavailable => "Codes of the app can't be checked right now. Please use a recovery code.",
            TwoFactorCheck.StartAgain => "Two-step login is not on.",
            _ => "That code is not right, or it was used already. Wait for a new code, and check that the time on your phone is right."
        });

        /// <summary>An answer that must not be kept by a browser cache or a proxy.</summary>
        private OkObjectResult Secret(object body)
        {
            Response.Headers.CacheControl = "no-store";
            return Ok(body);
        }

        private async Task<(ApplicationUserIdentity? user, IActionResult? refused)> PasswordOf(string password)
        {
            if (UserId is not { } userId) return (null, NoAccount());

            // The name in the token could be someone else's address: the password must be that of the user who is asking
            var (result, passwordOf) = await _signIn.CheckPasswordAsync(User.FindFirstValue(JwtRegisteredClaimNames.UniqueName) ?? "", password);
            if (result == MySignInResult.LockedOut) return (null, WrongCode(TwoFactorCheck.LockedOut));

            var user = result == MySignInResult.Success && passwordOf == userId ? await _users.FindByIdAsync(userId.ToString()) : null;
            return user == null ? (null, Refused(PasswordResetService.WrongPasswordMessage)) : (user, null);
        }

        private async Task<(ApplicationUserIdentity? user, IActionResult? refused)> PasswordAndCodeOf(TwoFactorPasswordAndCodeDto dto)
        {
            var (user, refused) = await PasswordOf(dto.Password);
            if (user == null) return (null, refused);

            var check = await _twoFactor.CheckAsync(user, dto.Code);
            return check == TwoFactorCheck.Accepted ? (user, null) : (null, WrongCode(check));
        }
    }
}
