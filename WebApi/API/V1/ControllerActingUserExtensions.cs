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
        public static int ActingUserId(this ControllerBase controller, int requestedUserId)
        {
            var claim = controller.User?.FindFirstValue(ClaimTypes.NameIdentifier)
                        ?? controller.User?.FindFirstValue(JwtRegisteredClaimNames.Sub);
            return int.TryParse(claim, out var id) ? id : requestedUserId;
        }
    }
}
