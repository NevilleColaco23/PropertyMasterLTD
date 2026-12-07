using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// Lets a signed-in user read and change only bookings of the properties they have access to (the demo property
    /// for the guest login), decided on the server for every request:
    /// - an action with a bookingId in its route: the stored booking's property must be one of the user's, otherwise
    ///   404 (the same answer as for a booking that doesn't exist, so other properties' booking ids aren't revealed);
    /// - any other non-GET request whose body has a PropertyId (e.g. CreateBooking): that property must be one of the
    ///   user's, otherwise 403.
    /// Requests that are neither (the bookings report and export) are passed through: they narrow their PropertyIds
    /// to the user's properties themselves.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public class UserPropertyOnlyAttribute : TypeFilterAttribute
    {
        public UserPropertyOnlyAttribute() : base(typeof(UserPropertyOnlyFilter)) { }
    }

    public class UserPropertyOnlyFilter : IAsyncActionFilter
    {
        public const string NoAccessMessage = "You do not have access to this property.";

        private readonly IUserPropertyScope _scope;
        private readonly IDemoWriteTargets _targets;

        public UserPropertyOnlyFilter(IUserPropertyScope scope, IDemoWriteTargets targets)
        {
            _scope = scope;
            _targets = targets;
        }

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var http = context.HttpContext;
            var ct = http.RequestAborted;
            var args = context.ActionArguments;

            if (args.TryGetValue("bookingId", out var b) && b is string bookingId)
            {
                var property = await _targets.PropertyOfBookingAsync(bookingId, ct);
                if (property is not int propertyId || !(await AllowedAsync(context, ct)).Contains(propertyId))
                {
                    context.Result = new NotFoundObjectResult(new { success = false, message = $"Booking '{bookingId}' not found" });
                    return;
                }
            }
            else if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method)
                     && args.Values.FirstOrDefault(HasPropertyId) is { } body)
            {
                var requested = ReadNumber(body, "PropertyId");
                if (requested is not long id || !(await AllowedAsync(context, ct)).Contains((int)id))
                {
                    context.Result = new ObjectResult(new { success = false, message = NoAccessMessage })
                    {
                        StatusCode = StatusCodes.Status403Forbidden
                    };
                    return;
                }
            }

            await next();
        }

        private Task<IReadOnlyList<int>> AllowedAsync(ActionExecutingContext context, CancellationToken ct)
        {
            var controller = context.Controller as ControllerBase;
            var userId = controller != null ? controller.ActingUserId(0) : 0;
            return _scope.PropertyIdsAsync(context.HttpContext.User, userId, ct);
        }

        // A request body object (not a string or primitive) with a PropertyId property
        private static bool HasPropertyId(object? arg) =>
            arg != null && arg is not string && !arg.GetType().IsPrimitive && arg.GetType().GetProperty("PropertyId") != null;

        // A numeric property (int, int?, long, long?) on a request body object, or null
        private static long? ReadNumber(object? arg, string name)
        {
            if (arg == null || arg is string || arg.GetType().IsPrimitive) return null;
            var value = arg.GetType().GetProperty(name)?.GetValue(arg);
            return value switch
            {
                int i => i,
                long l => l,
                _ => null
            };
        }
    }
}
