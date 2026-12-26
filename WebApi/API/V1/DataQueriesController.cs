using Microsoft.AspNetCore.RateLimiting;
using PropertyMaster.Application.DataQueries;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// The read-only Query Builder page. The client chooses from a fixed catalog and the server builds the database
    /// query. Every request needs view access to the Query Builder page and to the page of the data set, and only
    /// reads properties the user has access to (the demo property for the guest login). Not activity-logged:
    /// conditions can contain guest names.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/DataQueries")]
    public class DataQueriesController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly IDataQueryAccess _access;
        private readonly IUserPropertyScope _propertyScope;

        public DataQueriesController(IMediator mediator, IDataQueryAccess access, IUserPropertyScope propertyScope)
        {
            _mediator = mediator;
            _access = access;
            _propertyScope = propertyScope;
        }

        /// <summary>The data sets, fields, comparisons and choices the signed-in user may use.</summary>
        [HttpGet("catalog")]
        public async Task<ActionResult<DataCatalogDto>> GetCatalog(CancellationToken cancellationToken)
        {
            var viewable = await Viewable(DataQueryCatalog.DataSets.SelectMany(DataQueryCatalog.PagesOf), cancellationToken);
            if (!viewable.Contains(DataQueryCatalog.QueryBuilderPage)) return Denied("You do not have access to the Query Builder.");

            var permitted = await _propertyScope.PropertyIdsAsync(User, this.ActingUserId(0), cancellationToken);
            return Ok(await _mediator.Send(new GetDataCatalogQuery(viewable, permitted), cancellationToken));
        }

        /// <summary>Runs a query and returns one page of rows. The property ids sent can narrow the user's own, never widen them.</summary>
        [HttpPost("run")]
        [EnableRateLimiting(DataQueryRateLimit.PolicyName)]
        public async Task<ActionResult<DataQueryResult>> Run([FromBody] DataQueryRequest request, CancellationToken cancellationToken)
        {
            var dataSet = DataQueryCatalog.Find(request.DataSet);
            var viewable = await Viewable(dataSet == null ? Array.Empty<string>() : DataQueryCatalog.PagesOf(dataSet), cancellationToken);
            if (!viewable.Contains(DataQueryCatalog.QueryBuilderPage)) return Denied("You do not have access to the Query Builder.");
            if (dataSet == null) return BadRequest(new { message = "Unknown data set." });
            if (!viewable.Contains(dataSet.Page)) return Denied($"You do not have access to {dataSet.Label}.");

            var permitted = await _propertyScope.PropertyIdsAsync(User, this.ActingUserId(0), cancellationToken);
            return Ok(await _mediator.Send(
                new RunDataQuery(request, viewable, permitted, PropertyScope.Narrow(permitted, request.PropertyIds)), cancellationToken));
        }

        private Task<IReadOnlyCollection<string>> Viewable(IEnumerable<string> pages, CancellationToken ct) =>
            _access.ViewablePages(this.ActingUserId(0), User.IsDemoGuest(), pages.Prepend(DataQueryCatalog.QueryBuilderPage), ct);

        private ObjectResult Denied(string message) => StatusCode(StatusCodes.Status403Forbidden, new { message });
    }
}
