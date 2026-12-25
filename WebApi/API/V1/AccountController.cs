using Microsoft.AspNetCore.Identity;
using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.External.Services;
using PropertyMaster.Infrastructure.Authentication.Dtos;
using PropertyMaster.Infrastructure.Authentication.Models.Dtos;
using PropertyMaster.WebApi.Authentication.Dtos;
using Azure.Core;
using PropertyMaster.Application.UserActivity.Attributes;
using Microsoft.AspNetCore.RateLimiting;
using PropertyMaster.WebApi.API;
using PropertyMaster.Infrastructure.Authentication;
using PropertyMaster.Infrastructure.Authentication.RefreshTokens;

namespace PropertyMaster.Infrastructure.API.V1;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{v:apiVersion}/account")]
public class AccountController : ControllerBase
{
    private readonly IUserService _userService;
    private readonly IExternalSignInService _externalSignInService;
    private readonly IConfiguration _configuration;

    private readonly PropertyMaster.Application.AdminSettings.IAppSettings? _settings;
    private readonly IRefreshTokenService _refreshTokens;
    private readonly RefreshCookie _refreshCookie;
    private readonly PropertyMaster.Application.UserActivity.Services.ActivityDetails? _activity;

    public AccountController(IUserService userService, IExternalSignInService externalSignInService, IConfiguration configuration,
        IRefreshTokenService refreshTokens, RefreshCookie refreshCookie,
        PropertyMaster.Application.AdminSettings.IAppSettings? settings = null,
        PropertyMaster.Application.UserActivity.Services.ActivityDetails? activity = null)
    {
        _activity = activity;
        _refreshTokens = refreshTokens;
        _refreshCookie = refreshCookie;
        _userService = userService;
        _externalSignInService = externalSignInService;
        _configuration = configuration;
        _settings = settings;
    }

    /// <summary>False when the master admin has switched this feature off in Admin Settings.</summary>
    private async Task<bool> FeatureOn(string key) => _settings == null || await _settings.IsEnabledAsync(key, HttpContext.RequestAborted);

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting(LoginRateLimit.PolicyName)]
    [LogCreate("User Session", Description = "User logged in")]
    public async Task<ActionResult<LoginResponseDto>> Login([FromBody] LoginDto login)
    {
        var result = await _userService.SignIn(login.Username, login.Password);

        return await ProduceLoginResponse(result);
    }

    /// <summary>The second step of a login with two-step login on: the ticket that login gave, and a code.</summary>
    [AllowAnonymous]
    [HttpPost("login/two-factor")]
    [EnableRateLimiting(LoginRateLimit.PolicyName)]
    [LogCreate("User Session", Description = "User logged in with a two-step code")]
    public async Task<ActionResult<LoginResponseDto>> LoginTwoFactor([FromBody] TwoFactorLoginDto step)
    {
        var result = await _userService.SignInWithCodeAsync(step.Ticket, step.Code);
        if (_activity != null) _activity.ActingUser = result.data?.Username;

        return await ProduceLoginResponse(result);
    }

    /// <summary>
    /// OAuth2.0 compliant login endpoint. Used for Swagger login. A user with two-step login also sends the form field
    /// "code"; Swagger's own login window has no field for it.
    /// </summary>
    [AllowAnonymous]
    [ApiVersionNeutral]
    [HttpPost("/account/oauth2/access_token")]
    [EnableRateLimiting(LoginRateLimit.PolicyName)]
    [ProducesResponseType(typeof(LoginResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<LoginResponseDto>> LoginForm([FromForm] LoginDto login, [FromForm] string? code = null)
    {
        var (result, model) = await _userService.SignIn(login.Username, login.Password);
        if (result == MySignInResult.TwoFactorRequired && !string.IsNullOrWhiteSpace(code))
            (result, model) = await _userService.SignInWithCodeAsync(model!.TwoFactorTicket, code);

        return result switch
        {
            MySignInResult.Success => Ok(new OAuth2TokenResponseDto
            {
                AccessToken = model!.Token.AccessToken,
                TokenType = model.Token.TokenType,
                ExpiresIn = model.Token.GetRemainingLifetimeSeconds()
            }),
            MySignInResult.TwoFactorRequired => Unauthorized(new
            {
                error = "two_factor_required",
                error_description = "This account uses two-step login. Send the current code in the form field \"code\"."
            }),
            _ => Unauthorized()
        };
    }

    [AllowAnonymous]
    [HttpPost("loginExternal")]
    [EnableRateLimiting(LoginRateLimit.PolicyName)]
    [LogCreate("User Session", Description = "User logged in via external provider")]
    public async Task<ActionResult<LoginResponseDto>> ExternalLogin(ExternalLoginDto login)
    {
        var result = await _externalSignInService.SignInExternal(login.Provider, login.IdToken);

        return await ProduceLoginResponse(result);
    }

    private async Task<ActionResult<LoginResponseDto>> ProduceLoginResponse((MySignInResult result, SignInData? data) loginResults)
    {
        var (result, data) = loginResults;

        return result switch
        {
            MySignInResult.Failed => Unauthorized("Username or password incorrect."),
            // Forbid(string) would take the text as an authentication scheme name and fail with a 500
            MySignInResult.LockedOut => StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "This account is locked. It may have been deactivated by an administrator, or locked for a few " +
                          "minutes after too many failed sign-ins."
            }),
            MySignInResult.NotAllowed => Unauthorized(new { message = "Please activate your account. Check your email for the activation link." }),
            MySignInResult.TwoFactorRequired when data?.TwoFactorTicket is not null => CodeNeeded(data.TwoFactorTicket),
            // Not 401: the password was right, and the login page takes 401 as a wrong password
            MySignInResult.TwoFactorWrongCode => BadRequest(new { message = "That code is not right, or it was used already. Wait for a new code and try again." }),
            MySignInResult.TwoFactorAppCodesUnavailable => BadRequest(new { message = "Codes of the app can't be checked right now. Please use a recovery code." }),
            MySignInResult.TwoFactorExpired => BadRequest(new { message = "This login took too long or is not valid any more. Please enter your password again.", startAgain = true }),
            MySignInResult.Success when data is not null => await SignedIn(data),
            _ => throw new InvalidEnumArgumentException("Unknown sign-in result or sign-in data missing.")
        };
    }


    /// <summary>The password was right. No access token and no refresh cookie before the code.</summary>
    private OkObjectResult CodeNeeded(string ticket)
    {
        // Or the activity log would say that the user logged in
        _activity?.Describe("passed the password step of", "log in to", "User Session", "", "their login; the two-step code comes next");
        return Ok(new TwoFactorRequiredDto { Ticket = ticket });
    }

    /// <summary>The access token goes in the body; the refresh token only ever in its httpOnly cookie.</summary>
    private async Task<ActionResult> SignedIn(SignInData data)
    {
        var refreshToken = await _refreshTokens.IssueAsync(data, AccountEmailRateLimit.ClientIp(HttpContext));
        _refreshCookie.Set(Response, refreshToken.Value, refreshToken.ExpiresAt);
        return Ok(data.ToLoginResponse());
    }

    [AllowAnonymous]
    [HttpPost("guest-login")]
    [EnableRateLimiting(LoginRateLimit.PolicyName)]
    [LogCreate("User Session", Description = "Guest user logged in")]
    public async Task<ActionResult<LoginResponseDto>> GuestLogin()
    {
        if (!await FeatureOn(PropertyMaster.Application.AdminSettings.AppSettingKeys.GuestLoginEnabled))
            return StatusCode(StatusCodes.Status403Forbidden, "The demo guest login is switched off right now.");

        var username = _configuration["GuestSettings:Username"];
        var password = _configuration["GuestSettings:Password"];
        var demoPropertyId = int.TryParse(_configuration["GuestSettings:DemoPropertyId"], out var pid) ? pid : -1;

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            return StatusCode(503, "Guest login is not configured. Set GuestSettings:Username and GuestSettings:Password (see the README).");

        // Auto-provision the guest account on first call — idempotent, safe every time
        await _userService.EnsureGuestUserAsync(username, password, demoPropertyId);

        var result = await _userService.SignInGuestAsync(username);
        return await ProduceLoginResponse(result);
    }

    [AllowAnonymous]
    [HttpPost("SignUp")]
    [EnableRateLimiting(AccountEmailRateLimit.PolicyName)]
    [LogCreate("User Account", Description = "New user registered")]
    public async Task<ActionResult<SignUpResponseDto>> SignUp([FromBody] SignUpDto signUpDto)
    {
        if (!await FeatureOn(PropertyMaster.Application.AdminSettings.AppSettingKeys.SignUpEnabled))
            return StatusCode(StatusCodes.Status403Forbidden, "New sign-ups are switched off right now. Please contact support.");

        if (signUpDto == null)
        {
            return BadRequest("Sign-up data is required.");
        }

        if (string.IsNullOrEmpty(signUpDto.Username) || string.IsNullOrEmpty(signUpDto.Email) || string.IsNullOrEmpty(signUpDto.Password)
            || string.IsNullOrEmpty(signUpDto.Phone))
        {
            return BadRequest("Username, email, and password and phone are required.");
        }

        if (UserService.ParsePropertyCodes(signUpDto.PropertyCode).Count > UserService.MaxPropertyCodes)
            return BadRequest($"Enter at most {UserService.MaxPropertyCodes} property codes. An administrator can add more properties later.");

        var user = new IdentityUser
        {
            UserName = signUpDto.Username,
            Email = signUpDto.Email,
            PasswordHash = signUpDto.Password,
            PhoneNumber = signUpDto.Phone
        };

        var result = await _userService.SignUp(
            signUpDto.Username, 
            signUpDto.Email,
            signUpDto.Password,
            signUpDto.Phone,
            signUpDto.PropertyCode); // Pass property code to determine demo vs real property assignment

        return result.result switch
        {
            SignUpResult.Failed => Unauthorized("Username or password incorrect."),
            SignUpResult.NotAllowed => BadRequest("Signup is not allowed. Please contact support."),
            // An address that already has an account also answers Success (the owner is told by email), so this
            // anonymous endpoint can't be used to find out who is registered. Nothing in the answer may differ.
            SignUpResult.Success when result.data is not null => Ok(new SignUpResponseDto()
            {
                Email = result.data.Email,
                LinkedProperties = result.data.LinkedProperties,
                UnknownPropertyCodes = result.data.UnknownPropertyCodes,
            }),
            _ => throw new InvalidEnumArgumentException("Sign up failed. Please try again.")
        };
    }

    [AllowAnonymous]
    [HttpPost("ConfirmEmail")]
    [EnableRateLimiting(LoginRateLimit.PolicyName)]
    [LogUpdate("User Account", Description = "User confirmed email")]
    public async Task<ActionResult> ConfirmEmail([FromQuery] int userId, [FromQuery] string token)
    {
        if (userId <= 0 || string.IsNullOrWhiteSpace(token))
            return BadRequest("userId and token are required.");

        var (success, message) = await _userService.ConfirmEmail(userId, token);

        if (success)
            return Ok(new { message, success = true });
        else
            return BadRequest(new { message, success = false });
    }

    [AllowAnonymous]
    [HttpPost("ResendActivationEmail")]
    [EnableRateLimiting(AccountEmailRateLimit.PolicyName)]
    [LogCreate("User Account", Description = "Resent activation email")]
    public async Task<ActionResult> ResendActivationEmail([FromBody] ResendActivationEmailDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto?.Email))
            return BadRequest(new { message = "Email is required.", success = false });

        // Anyone can call this, so the answer is the same whether or not the address has an account,
        // is already confirmed or was refused by the per-address limit: it must not reveal who is registered.
        // The real outcome is in the API log.
        await _userService.ResendActivationEmail(dto.Email);
        return Ok(new { message = ResendActivationNeutralMessage, success = true });
    }

    public const string ResendActivationNeutralMessage =
        "If that address has an account waiting to be activated, a new activation link is on its way. "
        + "Check your inbox and spam folder. If you have already activated your account, just log in.";
}
