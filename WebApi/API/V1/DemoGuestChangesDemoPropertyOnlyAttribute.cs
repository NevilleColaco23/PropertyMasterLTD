using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// Lets the guest demo account change only the demo property: every non-GET request from a demo guest must
    /// target the demo property, found from the route's bookingId / blockId (the stored record's property) or from
    /// a PropertyId on the request body. A GuestId on the body must be a guest of the demo property, so a demo
    /// booking can't be attached to (and overwrite the details of) a real guest. Anything else gets 403.
    /// Staff requests are not affected.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public class DemoGuestChangesDemoPropertyOnlyAttribute : TypeFilterAttribute
    {
        public DemoGuestChangesDemoPropertyOnlyAttribute() : base(typeof(DemoGuestChangesDemoPropertyOnlyFilter)) { }
    }

    public class DemoGuestChangesDemoPropertyOnlyFilter : IAsyncActionFilter
    {
        public const string OtherPropertyMessage = "In the guest demo you can only make changes to the demo property.";
        public const string OtherGuestMessage = "In the guest demo you can only book guests of the demo property.";

        private readonly IDemoWriteTargets _targets;
        private readonly int _demoPropertyId;

        public DemoGuestChangesDemoPropertyOnlyFilter(IDemoWriteTargets targets, IConfiguration configuration)
        {
            _targets = targets;
            _demoPropertyId = DemoGuest.DemoPropertyId(configuration);
        }

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var http = context.HttpContext;
            if (!http.User.IsDemoGuest() || HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method))
            {
                await next();
                return;
            }

            var ct = http.RequestAborted;
            var args = context.ActionArguments;

            int? target;
            if (args.TryGetValue("bookingId", out var b) && b is string bookingId)
                target = await _targets.PropertyOfBookingAsync(bookingId, ct);
            else if (args.TryGetValue("blockId", out var bl) && bl is string blockId)
                target = await _targets.PropertyOfRoomBlockAsync(blockId, ct);
            else
                target = args.Values.Select(v => ReadNumber(v, "PropertyId")).FirstOrDefault(v => v.HasValue) is long p ? (int)p : null;

            if (target != _demoPropertyId)
            {
                context.Result = Forbidden(OtherPropertyMessage);
                return;
            }

            foreach (var guestId in args.Values.Select(v => ReadNumber(v, "GuestId")).Where(g => g is > 0))
            {
                if (!await _targets.GuestBelongsToPropertyAsync(guestId!.Value, _demoPropertyId, ct))
                {
                    context.Result = Forbidden(OtherGuestMessage);
                    return;
                }
            }

            await next();
        }

        private static ObjectResult Forbidden(string message) =>
            new(new { success = false, message }) { StatusCode = StatusCodes.Status403Forbidden };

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
