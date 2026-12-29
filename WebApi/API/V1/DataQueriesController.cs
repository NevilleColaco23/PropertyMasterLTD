using System.Globalization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.FeatureManagement;
using PropertyMaster.Application.Assistant;
using PropertyMaster.Application.Common;
using PropertyMaster.Application.DataQueries;
using PropertyMaster.Application.UserActivity.Attributes;
using PropertyMaster.Application.UserActivity.Services;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// The read-only Query Builder page. The client chooses from a fixed catalog and the server builds the database
    /// query. Every request needs view access to the Query Builder page and to the page of the data set, and only
    /// reads properties the user has access to (the demo property for the guest login). Only an export is
    /// activity-logged, with the data set and the number of rows: conditions and names of saved queries can hold guest names.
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
        private readonly IFeatureManager _features;
        private readonly IAssistantCallerContext _assistant;

        public DataQueriesController(IMediator mediator, IDataQueryAccess access, IUserPropertyScope propertyScope,
            IFeatureManager features, IAssistantCallerContext assistant)
        {
            _features = features;
            _assistant = assistant;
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

        /// <summary>Runs a query and returns one page of rows, or all groups (up to 1,000) when it groups. A limit keeps only the first ones of the order, and the answer says how many match without it. The property ids sent can narrow the user's own, never widen them.</summary>
        [HttpPost("run")]
        [EnableRateLimiting(DataQueryRateLimit.PolicyName)]
        public async Task<ActionResult<DataQueryResult>> Run([FromBody] DataQueryRequest request, CancellationToken cancellationToken)
        {
            var (query, refused) = await Check(request, cancellationToken);
            return query == null ? refused! : Ok(await _mediator.Send(query, cancellationToken));
        }

        /// <summary>
        /// The same query as a CSV file with every row, up to 10,000, or every group, up to 1,000. When there are more, the X-Export-Limited header
        /// says so. The file is sent only when it is complete. Counts for the same limit as a run.
        /// </summary>
        [HttpPost("export")]
        [EnableRateLimiting(DataQueryRateLimit.PolicyName)]
        [LogExport("Data query")]
        public async Task<IActionResult> Export([FromBody] DataQueryRequest request, [FromServices] ActivityDetails activity, CancellationToken cancellationToken)
        {
            var (query, refused) = await Check(request, cancellationToken);
            if (query == null) return refused!;

            var export = await _mediator.Send(new ExportDataQuery(query), cancellationToken);
            activity.Describe("exported", "export", export.Label, "",
                string.Create(CultureInfo.InvariantCulture, $"{export.Label} from the Query Builder ({export.Rows:N0} {(export.Rows == 1 ? "row" : "rows")}{WithPrivateData(export)})"));
            if (export.HasMore) Response.Headers[DataQueryExport.LimitedHeader] = export.Limit.ToString(CultureInfo.InvariantCulture);
            return File(Csv.File(export.Csv), "text/csv; charset=utf-8", $"{export.DataSet}_{DateTime.UtcNow:yyyy-MM-dd}.csv");
        }

        /// <summary>Which kinds of private data the file has, never the data itself.</summary>
        private static string WithPrivateData(DataQueryExport export)
        {
            var kinds = export.Private.Select(p => p switch
            {
                PrivateData.Contact => "contact details",
                PrivateData.Messages => "activity messages",
                _ => "guest notes"
            }).ToList();
            return kinds.Count == 0 ? "" : $", with {string.Join(" and ", kinds)}";
        }

        /// <summary>The checks a run and an export have in common: both pages, and only properties of the user's own.</summary>
        private async Task<(RunDataQuery? Query, ActionResult? Refused)> Check(DataQueryRequest request, CancellationToken cancellationToken)
        {
            var dataSet = DataQueryCatalog.Find(request.DataSet);
            var viewable = await Viewable(dataSet == null ? Array.Empty<string>() : DataQueryCatalog.PagesOf(dataSet), cancellationToken);
            if (!viewable.Contains(DataQueryCatalog.QueryBuilderPage)) return (null, Denied("You do not have access to the Query Builder."));
            if (dataSet == null) return (null, BadRequest(new { message = "Unknown data set." }));
            if (!viewable.Contains(dataSet.Page)) return (null, Denied($"You do not have access to {dataSet.Label}."));

            var permitted = await _propertyScope.PropertyIdsAsync(User, this.ActingUserId(0), cancellationToken);
            return (new RunDataQuery(request, viewable, permitted, PropertyScope.Narrow(permitted, request.PropertyIds)), null);
        }

        // ----- Saved queries: always the signed-in user's own -----

        private const string NotForGuests = "The demo login cannot save queries.";

        /// <summary>The user's saved queries as they can be opened today, by name.</summary>
        [HttpGet("saved")]
        public async Task<IActionResult> ListSaved(CancellationToken cancellationToken)
        {
            var (user, refused) = await SavedUser(cancellationToken);
            return user == null ? refused! : Ok(await _mediator.Send(new ListSavedDataQueries(user), cancellationToken));
        }

        /// <summary>Saves a query under a new name.</summary>
        [HttpPost("saved")]
        [NotForDemoGuest(NotForGuests)]
        public async Task<IActionResult> CreateSaved([FromBody] SaveDataQueryRequest request, CancellationToken cancellationToken)
        {
            var (user, refused) = await SavedUser(cancellationToken);
            return user == null ? refused! : Saved(await _mediator.Send(new CreateSavedDataQuery(user, request), cancellationToken));
        }

        /// <summary>Renames a saved query, replaces it, or both: what is not sent stays as it is.</summary>
        [HttpPut("saved/{id}")]
        [NotForDemoGuest(NotForGuests)]
        public async Task<IActionResult> UpdateSaved(string id, [FromBody] SaveDataQueryRequest request, CancellationToken cancellationToken)
        {
            var (user, refused) = await SavedUser(cancellationToken);
            return user == null ? refused! : Saved(await _mediator.Send(new UpdateSavedDataQuery(user, id, request), cancellationToken));
        }

        [HttpDelete("saved/{id}")]
        [NotForDemoGuest(NotForGuests)]
        public async Task<IActionResult> DeleteSaved(string id, CancellationToken cancellationToken)
        {
            var (user, refused) = await SavedUser(cancellationToken);
            if (user == null) return refused!;
            return await _mediator.Send(new DeleteSavedDataQuery(user.UserId, id), cancellationToken) ? NoContent() : NotFound(new { message = SavedDataQueryRules.NotFound });
        }

        private async Task<(SavedQueryUser? User, IActionResult? Refused)> SavedUser(CancellationToken ct)
        {
            if (User.UserId() is not { } userId) return (null, Unauthorized());   // never a shared "no user"
            var viewable = await Viewable(DataQueryCatalog.DataSets.SelectMany(DataQueryCatalog.PagesOf), ct);
            if (!viewable.Contains(DataQueryCatalog.QueryBuilderPage)) return (null, Denied("You do not have access to the Query Builder."));
            return (new SavedQueryUser(userId, viewable, await _propertyScope.PropertyIdsAsync(User, userId, ct)), null);
        }

        private IActionResult Saved(SaveDataQueryResult result) => result.Outcome switch
        {
            SaveDataQueryOutcome.Saved => Ok(result.Saved),
            SaveDataQueryOutcome.NotFound => NotFound(new { message = SavedDataQueryRules.NotFound }),
            SaveDataQueryOutcome.NameTaken => Conflict(new { message = SavedDataQueryRules.NameTaken, reason = "nameTaken" }),
            _ => Conflict(new { message = SavedDataQueryRules.LimitReached, reason = "limitReached" })
        };

        /// <summary>
        /// Turns a sentence into a query for the page to show and run. It runs nothing itself. Needs the Query Builder
        /// page and the AI assistant, and counts as one of today's assistant messages. A refusal by the assistant's rules
        /// has a "reason"; the 429 of the run limit has none.
        /// </summary>
        [HttpPost("suggest")]
        public async Task<IActionResult> Suggest([FromBody] SuggestDataQueryRequest request, CancellationToken cancellationToken)
        {
            var viewable = await Viewable(DataQueryCatalog.DataSets.SelectMany(DataQueryCatalog.PagesOf), cancellationToken);
            if (!viewable.Contains(DataQueryCatalog.QueryBuilderPage)) return Denied("You do not have access to the Query Builder.");

            if (!await _features.IsEnabledAsync(AssistantFeature.Name, cancellationToken))
            {
                var why = await _mediator.Send(new AssistantStatusQuery(_assistant.Caller), cancellationToken);
                return StatusCode(why.IsLimit() ? StatusCodes.Status429TooManyRequests : StatusCodes.Status403Forbidden,
                    new { message = why.WhyNot(), reason = why.Reason, remainingToday = why.IsLimit() ? 0 : (int?)null });
            }

            var permitted = await _propertyScope.PropertyIdsAsync(User, this.ActingUserId(0), cancellationToken);
            var result = await _mediator.Send(new SuggestDataQuery(request, _assistant.Caller, viewable, permitted), cancellationToken);
            return result.Outcome == DataQuerySuggestOutcome.Suggested
                ? Ok(result.Suggestion)
                : StatusCode(result.Outcome switch
                {
                    DataQuerySuggestOutcome.Invalid => StatusCodes.Status400BadRequest,
                    DataQuerySuggestOutcome.Forbidden => StatusCodes.Status403Forbidden,
                    DataQuerySuggestOutcome.LimitReached => StatusCodes.Status429TooManyRequests,
                    DataQuerySuggestOutcome.Unusable => StatusCodes.Status422UnprocessableEntity,
                    _ => StatusCodes.Status503ServiceUnavailable
                }, new { message = result.Message, reason = result.Reason, remainingToday = result.RemainingToday });
        }

        private Task<IReadOnlyCollection<string>> Viewable(IEnumerable<string> pages, CancellationToken ct) =>
            _access.ViewablePages(this.ActingUserId(0), User.IsDemoGuest(), pages.Prepend(DataQueryCatalog.QueryBuilderPage), ct);

        private ObjectResult Denied(string message) => StatusCode(StatusCodes.Status403Forbidden, new { message });
    }
}
