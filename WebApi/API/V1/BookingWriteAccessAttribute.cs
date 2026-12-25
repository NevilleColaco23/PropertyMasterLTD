using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PropertyMaster.Application.Bookings;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// Every request that changes something (anything but GET and HEAD) needs write access to bookings
    /// (<see cref="IBookingWriteAccess"/>), otherwise 403. On a controller it also covers actions added later. Goes with the
    /// property check, which stays where it is.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public class BookingWriteAccessAttribute : TypeFilterAttribute
    {
        public BookingWriteAccessAttribute() : base(typeof(BookingWriteAccessFilter)) { }
    }

    public class BookingWriteAccessFilter : IAsyncAuthorizationFilter
    {
        private readonly IBookingWriteAccess _access;

        public BookingWriteAccessFilter(IBookingWriteAccess access) => _access = access;

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            var http = context.HttpContext;
            if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method)) return;

            if (!await _access.CanChangeAsync(http.User.UserId() ?? 0, http.User.IsDemoGuest(), http.RequestAborted))
                context.Result = new ObjectResult(new { success = false, message = BookingWriteAccess.RefusalMessage })
                {
                    StatusCode = StatusCodes.Status403Forbidden
                };
        }
    }
}
