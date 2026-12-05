using MediatR;
using PropertyMaster.Application.UserActivity.DTOs;

namespace PropertyMaster.Application.UserActivity.Queries
{
    /// <summary>
    /// Query to get the signed-in user's activity summary (for the activity-stream dashboard widget).
    /// The handler takes the user from the token, never from the request, so a caller only ever sees their own activity.
    /// </summary>
    public record GetActivitySummaryQuery(int RecentCount = 10) : IRequest<ActivitySummaryDTO>;

    /// <summary>
    /// Query to get the signed-in user's recent activities for widget display (lightweight, only essential fields).
    /// </summary>
    public record GetActivityWidgetDataQuery(int Count = 15) : IRequest<List<ActivityWidgetDTO>>;
}
