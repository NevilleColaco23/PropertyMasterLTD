using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.Guests;
using PropertyMaster.Application.Search;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// The top bar's search for guests and bookings (pages are searched in the browser). Guests come only from the
    /// properties the user can see in Guest Master, bookings only from the properties the user has access to, as
    /// in the bookings report; the properties selected in the app can narrow that, never widen it. Not activity-logged
    /// per request (it runs as the user types); the app logs the result the user opens.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/Search")]
    public class SearchController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly IGuestMasterAccess _guestAccess;
        private readonly IUserPropertyScope _propertyScope;
        private readonly int _demoPropertyId;

        public SearchController(IMediator mediator, IGuestMasterAccess guestAccess, IUserPropertyScope propertyScope, IConfiguration configuration)
        {
            _mediator = mediator;
            _guestAccess = guestAccess;
            _propertyScope = propertyScope;
            _demoPropertyId = DemoGuest.DemoPropertyId(configuration);
        }

        [HttpGet]
        public async Task<ActionResult<GlobalSearchResult>> Search([FromQuery] string? q, [FromQuery] List<int>? propertyIds = null,
            CancellationToken ct = default)
        {
            if (GlobalSearchFilter.Normalise(q) == null) return Ok(GlobalSearchResult.Empty);

            try
            {
                var userId = this.ActingUserId(0);

                // The demo guest is granted every menu automatically, so its permissions can't be trusted: demo property only
                var guestAccess = User.IsDemoGuest() ? new GuestAccess(true, false, new[] { _demoPropertyId }) : await _guestAccess.ForUser(userId, ct);
                var guestProperties = guestAccess.CanView ? PropertyScope.Narrow(guestAccess.PropertyIds, propertyIds) : new List<int>();
                var bookingProperties = PropertyScope.Narrow(await _propertyScope.PropertyIdsAsync(User, userId, ct), propertyIds);

                return Ok(await _mediator.Send(new GlobalSearchQuery(q, guestProperties, bookingProperties), ct));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // The app cancels the previous search at every key press, and the browser then drops the request. That
                // is normal, not an error: nobody reads this answer, so don't log it as one (499: client closed request)
                return StatusCode(ClientClosedRequest);
            }
        }

        private const int ClientClosedRequest = 499;
    }
}
