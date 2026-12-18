using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.ApiTokens;
using PropertyMaster.WebApi.API;

namespace PropertyMaster.WebApi.API.V1
{
    public class CreateApiTokenRequest
    {
        /// <summary>A label for the token, for example "Claude Desktop".</summary>
        public string? Name { get; set; }

        /// <summary>The signed-in user's current password. Creating a long-lived token needs it, so a stolen short-lived sign-in token cannot be turned into one.</summary>
        public string? Password { get; set; }

        /// <summary>How long the token lasts. Defaults to 30 days; the longest allowed is set by Jwt:ApiTokenMaxDays (90).</summary>
        public int? ExpiresInDays { get; set; }
    }

    /// <summary>
    /// Read-only API tokens for tools that cannot refresh a short-lived sign-in token (for example an MCP server).
    /// A token can only make GET requests, is listed here, expires, and can be revoked at any time. The token itself
    /// is shown once, when it is created.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiVersion}/account/api-tokens")]
    public class ApiTokensController : ControllerBase
    {
        private readonly IApiTokenService _tokens;
        private readonly IUserService _users;
        private readonly ISystemAdminStore _admins;

        public ApiTokensController(IApiTokenService tokens, IUserService users, ISystemAdminStore admins)
            => (_tokens, _users, _admins) = (tokens, users, admins);

        /// <summary>
        /// Who is asking, or the reason they may not manage API tokens. Only a person signed in to a PropertyMaster
        /// account may: not a token that is itself an API token, not the shared guest demo login and not an
        /// external (Google) sign-in, which has no account id.
        /// </summary>
        private bool TryCaller(out int userId, out string name, out ObjectResult? refusal)
        {
            userId = 0;
            name = User.FindFirstValue(JwtRegisteredClaimNames.UniqueName) ?? "";
            refusal = null;

            if (ApiTokenClaims.IsApiToken(User))
                refusal = Refuse("An API token cannot manage API tokens. Sign in normally.");
            else if (User.IsDemoGuest())
                refusal = Refuse("The guest demo login cannot create API tokens.");
            else if (!int.TryParse(User.FindFirstValue(JwtRegisteredClaimNames.Sub), out userId))
                refusal = Refuse("API tokens are only available to PropertyMaster accounts, not external sign-ins.");

            return refusal == null;
        }

        private ObjectResult Refuse(string message) => StatusCode(StatusCodes.Status403Forbidden, new { message });

        /// <summary>
        /// Create a read-only API token for the signed-in user. The token is returned once and cannot be shown again.
        /// Needs the user's current password, and is not available to system admins (a token reads whatever its user
        /// can, and an admin can read every account). Limited per IP, like the other endpoints that take a password.
        /// </summary>
        [HttpPost]
        [EnableRateLimiting(AccountEmailRateLimit.PolicyName)]
        public async Task<IActionResult> Create([FromBody] CreateApiTokenRequest request)
        {
            if (!TryCaller(out var userId, out var name, out var refusal)) return refusal!;

            if (await _admins.IsSystemAdminAsync(userId, HttpContext.RequestAborted))
                return Refuse("System admins cannot create API tokens: a token can read everything its user can. Use a non-admin account.");

            if (string.IsNullOrEmpty(request.Password))
                return BadRequest(new { message = "Enter your current password to create an API token." });
            if (!await _users.ConfirmPasswordAsync(userId, name, request.Password))
                return Refuse("The password was not accepted.");

            try
            {
                var issued = await _tokens.IssueAsync(userId, name, request.Name, request.ExpiresInDays,
                    AccountEmailRateLimit.ClientIp(HttpContext));

                // A token must never be kept by a browser cache or a proxy
                Response.Headers.CacheControl = "no-store";
                return Ok(new
                {
                    id = issued.Id,
                    name = issued.Name,
                    accessToken = issued.AccessToken,
                    tokenType = "Bearer",
                    expiresAt = issued.ExpiresAt,
                    readOnly = true,
                    message = "Copy the token now: it is not stored and cannot be shown again."
                });
            }
            catch (ApiTokenRefusedException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        /// <summary>The signed-in user's own API tokens (never the token values).</summary>
        [HttpGet]
        public async Task<IActionResult> List()
        {
            if (!TryCaller(out var userId, out _, out var refusal)) return refusal!;
            return Ok(await _tokens.ListAsync(userId));
        }

        /// <summary>Revoke one of the signed-in user's own API tokens. It stops working on its next request.</summary>
        [HttpDelete("{id}")]
        public async Task<IActionResult> Revoke(string id)
        {
            if (!TryCaller(out var userId, out var name, out var refusal)) return refusal!;

            return await _tokens.RevokeAsync(userId, name, id)
                ? NoContent()
                : NotFound(new { message = "No active API token with that id." });
        }
    }
}
