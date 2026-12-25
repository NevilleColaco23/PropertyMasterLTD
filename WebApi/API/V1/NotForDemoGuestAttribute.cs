using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// Refuses the guest demo login with 403. An authorization filter, so it runs before the request body is read:
    /// an uploaded file is never taken in.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public class NotForDemoGuestAttribute : Attribute, IAuthorizationFilter
    {
        private readonly string _message;

        public NotForDemoGuestAttribute(string message) => _message = message;

        public void OnAuthorization(AuthorizationFilterContext context)
        {
            if (context.HttpContext.User.IsDemoGuest())
                context.Result = new ObjectResult(new { message = _message }) { StatusCode = StatusCodes.Status403Forbidden };
        }
    }
}
