using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace PropertyMaster.WebApi.API.V1
{
    public static class ControllerActingUserExtensions
    {
        /// <summary>
        /// The id of the user doing the action: the one the request was signed in as (the token's subject), not
        /// whatever id the client put in the body. The client's id is only used when the request carries no usable
        /// identity (e.g. an unauthenticated local call), so attribution can't be wrong just because the browser
        /// sent a stale or default id.
        /// </summary>
        public static int ActingUserId(this ControllerBase controller, int requestedUserId) =>
            controller.User.UserId() ?? requestedUserId;

        /// <summary>The account the request is signed in as; null without one (also for an external sign-in).</summary>
        public static int? UserId(this ClaimsPrincipal? user)
        {
            var claim = user?.FindFirstValue(ClaimTypes.NameIdentifier) ?? user?.FindFirstValue(JwtRegisteredClaimNames.Sub);
            return int.TryParse(claim, out var id) ? id : null;
        }
    }
}
