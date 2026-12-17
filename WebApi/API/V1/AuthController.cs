using PropertyMaster.Infrastructure.Authentication;
using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.External.Services;
using PropertyMaster.Infrastructure.Authentication.Models.Dtos;
using PropertyMaster.Infrastructure.Authentication.RefreshTokens;
using PropertyMaster.Infrastructure.CORS;
using PropertyMaster.WebApi.API;

namespace PropertyMaster.Infrastructure.API.V1;

/// <summary>
/// Keeping a sign-in alive and ending it. Both actions are anonymous because the access token may have expired:
/// the refresh token cookie is what identifies the caller.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{v:apiVersion}/auth")]
public class AuthController : ControllerBase
{
    private readonly IRefreshTokenService _refreshTokens;
    private readonly IUserService _userService;
    private readonly IExternalSignInService _externalSignInService;
    private readonly IDeactivatedAccountCheck _deactivated;
    private readonly RefreshCookie _cookie;
    private readonly CorsOriginValidator _origins;

    public AuthController(IRefreshTokenService refreshTokens, IUserService userService,
        IExternalSignInService externalSignInService, IDeactivatedAccountCheck deactivated,
        RefreshCookie cookie, CorsOriginValidator origins)
    {
        _refreshTokens = refreshTokens;
        _userService = userService;
        _externalSignInService = externalSignInService;
        _deactivated = deactivated;
        _cookie = cookie;
        _origins = origins;
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    public async Task<ActionResult<LoginResponseDto>> Refresh()
    {
        if (!OriginAllowed()) return StatusCode(StatusCodes.Status403Forbidden);

        var token = RefreshCookie.Read(Request);
        if (string.IsNullOrEmpty(token)) return Unauthorized();

        var session = await _refreshTokens.RotateAsync(token, AccountEmailRateLimit.ClientIp(HttpContext), ResolveUserAsync);
        if (session == null)
        {
            _cookie.Clear(Response);
            return Unauthorized();
        }

        _cookie.Set(Response, session.RefreshToken.Value, session.RefreshToken.ExpiresAt);
        return Ok(session.Data.ToLoginResponse());
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    public async Task<ActionResult> Logout()
    {
        if (!OriginAllowed()) return StatusCode(StatusCodes.Status403Forbidden);

        var token = RefreshCookie.Read(Request);
        if (!string.IsNullOrEmpty(token)) await _refreshTokens.RevokeSessionAsync(token);

        _cookie.Clear(Response);
        return NoContent();
    }

    /// <summary>
    /// A browser names the calling page in Origin. With the default SameSite=Strict cookie other sites can't send
    /// it anyway; this keeps that true if SameSite is configured as None.
    /// </summary>
    private bool OriginAllowed()
    {
        var origin = Request.Headers.Origin.ToString();
        return origin.Length == 0 || _origins.IsAllowed(origin);
    }

    private async Task<SignInData?> ResolveUserAsync(RefreshToken token)
    {
        if (!int.TryParse(token.UserId, out var userId))
            return _externalSignInService.ResumeSession(token.UserId, token.Username ?? "");

        if (await _deactivated.IsDeactivatedAsync(userId)) return null;
        return await _userService.RefreshSignInAsync(userId);
    }
}
