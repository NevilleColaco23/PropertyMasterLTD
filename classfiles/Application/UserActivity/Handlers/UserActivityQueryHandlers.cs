using MediatR;
using MongoDB.Driver;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.UserActivity.DTOs;
using PropertyMaster.Application.UserActivity.Queries;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.UserActivity;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PropertyMaster.Application.UserActivity.Handlers
{
    /// <summary>
    /// Who may see which activity: only the signed-in user's own. The user comes from the token (the "sub" claim, the
    /// same id ActivityLoggingActionFilter stores as UserId), never from the request.
    /// </summary>
    public static class OwnActivityScope
    {
        /// <summary>Upper bound for the number of activities a widget can ask for.</summary>
        public const int MaxCount = 100;

        /// <summary>The signed-in user's id, or null when the request has no numeric user (nothing may be shown then).</summary>
        public static int? CurrentUserId(ICurrentUserService currentUser)
            => int.TryParse(currentUser.UserId, out var id) && id > 0 ? id : null;

        public static FilterDefinition<UserActivityLog> For(int userId)
            => Builders<UserActivityLog>.Filter.Eq(a => a.UserId, userId);

        public static int ClampCount(int count) => Math.Clamp(count, 1, MaxCount);
    }

    /// <summary>
    /// Handler for GetActivitySummaryQuery (activity-stream dashboard widget): the signed-in user's own activity.
    /// </summary>
    public class GetActivitySummaryQueryHandler : IRequestHandler<GetActivitySummaryQuery, ActivitySummaryDTO>
    {
        private readonly IUserActivityRepository _repository;
        private readonly ICurrentUserService _currentUser;

        public GetActivitySummaryQueryHandler(IUserActivityRepository repository, ICurrentUserService currentUser)
        {
            _repository = repository;
            _currentUser = currentUser;
        }

        public async Task<ActivitySummaryDTO> Handle(GetActivitySummaryQuery request, CancellationToken cancellationToken)
        {
            var userId = OwnActivityScope.CurrentUserId(_currentUser);
            if (userId is null)
                return new ActivitySummaryDTO();

            var now = DateTime.UtcNow;
            var startOfToday = new DateTime(now.Year, now.Month, now.Day, 0, 0, 0, DateTimeKind.Utc);
            var startOfYesterday = startOfToday.AddDays(-1);
            var startOfThisMonth = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var startOfLastMonth = startOfThisMonth.AddMonths(-1);
            var startOfPreviousMonth = startOfThisMonth.AddMonths(-2);
            var endOfLastMonth = startOfThisMonth.AddSeconds(-1);
            var endOfPreviousMonth = startOfLastMonth.AddSeconds(-1);

            var userFilter = OwnActivityScope.For(userId.Value);

            var recentActivities = await GetFilteredActivitiesAsync(userFilter, OwnActivityScope.ClampCount(request.RecentCount));

            var todayFilter = userFilter &
                Builders<UserActivityLog>.Filter.Gte(a => a.Timestamp, startOfToday) &
                Builders<UserActivityLog>.Filter.Lte(a => a.Timestamp, now);
            var todayCount = await _repository.CountAsync(todayFilter);

            var yesterdayFilter = userFilter &
                Builders<UserActivityLog>.Filter.Gte(a => a.Timestamp, startOfYesterday) &
                Builders<UserActivityLog>.Filter.Lt(a => a.Timestamp, startOfToday);
            var yesterdayCount = await _repository.CountAsync(yesterdayFilter);

            var thisMonthFilter = userFilter &
                Builders<UserActivityLog>.Filter.Gte(a => a.Timestamp, startOfThisMonth) &
                Builders<UserActivityLog>.Filter.Lte(a => a.Timestamp, now);
            var thisMonthCount = await _repository.CountAsync(thisMonthFilter);

            var lastMonthFilter = userFilter &
                Builders<UserActivityLog>.Filter.Gte(a => a.Timestamp, startOfLastMonth) &
                Builders<UserActivityLog>.Filter.Lte(a => a.Timestamp, endOfLastMonth);
            var lastMonthCount = await _repository.CountAsync(lastMonthFilter);

            var previousMonthFilter = userFilter &
                Builders<UserActivityLog>.Filter.Gte(a => a.Timestamp, startOfPreviousMonth) &
                Builders<UserActivityLog>.Filter.Lte(a => a.Timestamp, endOfPreviousMonth);
            var previousMonthCount = await _repository.CountAsync(previousMonthFilter);

            // Activity type counts for today
            var activityTypeCounts = await GetActivityTypeCountsAsync(todayFilter);

            return new ActivitySummaryDTO
            {
                TotalToday = (int)todayCount,
                TotalYesterday = (int)yesterdayCount,
                TotalThisMonth = (int)thisMonthCount,
                TotalLastMonth = (int)lastMonthCount,
                TotalPreviousMonth = (int)previousMonthCount,
                RecentActivities = recentActivities.Select(MapToDTO).ToList(),
                ActivityTypeCount = activityTypeCounts
            };
        }

        private async Task<List<UserActivityLog>> GetFilteredActivitiesAsync(
            FilterDefinition<UserActivityLog> filter,
            int count)
        {
            var activities = await _repository.FindAsync(filter);
            return activities
                .OrderByDescending(a => a.Timestamp)
                .Take(count)
                .ToList();
        }

        private async Task<Dictionary<string, int>> GetActivityTypeCountsAsync(
            FilterDefinition<UserActivityLog> filter)
        {
            var activities = await _repository.FindAsync(filter);
            return activities
                .GroupBy(a => a.ActivityType)
                .ToDictionary(
                    g => g.Key.ToString(),
                    g => g.Count()
                );
        }

        private static UserActivityDTO MapToDTO(UserActivityLog activity)
        {
            return new UserActivityDTO
            {
                ActivityId = activity.Id,
                UserId = activity.UserId,
                Username = activity.Username,
                ActivityType = activity.ActivityType.ToString(),
                EntityType = activity.EntityType,
                EntityId = activity.EntityId,
                Action = activity.Action,
                Metadata = activity.Metadata,
                Timestamp = activity.Timestamp,
                IsSuccess = activity.IsSuccess,
                ErrorMessage = activity.ErrorMessage,
                DurationMs = activity.DurationMs,
                Module = activity.Module
            };
        }
    }

    /// <summary>
    /// Handler for GetActivityWidgetDataQuery (lightweight activity widget): the signed-in user's own recent activity,
    /// only the fields the widget shows.
    /// </summary>
    public class GetActivityWidgetDataQueryHandler : IRequestHandler<GetActivityWidgetDataQuery, List<ActivityWidgetDTO>>
    {
        private readonly IUserActivityRepository _repository;
        private readonly ICurrentUserService _currentUser;

        public GetActivityWidgetDataQueryHandler(IUserActivityRepository repository, ICurrentUserService currentUser)
        {
            _repository = repository;
            _currentUser = currentUser;
        }

        public async Task<List<ActivityWidgetDTO>> Handle(GetActivityWidgetDataQuery request, CancellationToken cancellationToken)
        {
            var userId = OwnActivityScope.CurrentUserId(_currentUser);
            if (userId is null)
                return new List<ActivityWidgetDTO>();

            var activities = await _repository.FindAsync(OwnActivityScope.For(userId.Value));

            return activities
                .OrderByDescending(a => a.Timestamp)
                .Take(OwnActivityScope.ClampCount(request.Count))
                .Select(activity => new ActivityWidgetDTO
                {
                    DisplayMessage = activity.DisplayMessage,
                    Timestamp = activity.Timestamp,
                    Action = activity.Action,
                    ActivityType = activity.ActivityType.ToString(),
                    Module = activity.Module,
                    IsSuccess = activity.IsSuccess,
                    ErrorMessage = activity.IsSuccess ? null : Shorten(activity.ErrorMessage, 300),
                    Changes =MetadataText(activity, ActivityDetails.ChangesKey),
                    EntityType = activity.EntityType,
                    // Older booking records name the booking under other keys
                    EntityRef = MetadataText(activity, ActivityDetails.EntityRefKey)
                                ?? MetadataText(activity, "BookingId")
                                ?? MetadataText(activity, "route_bookingId")
                })
                .ToList();
        }

        private static string? Shorten(string? text, int max)
            => string.IsNullOrWhiteSpace(text) ? null : text.Length <= max ? text.Trim() : text[..max].TrimEnd() + "…";

        private static string? MetadataText(UserActivityLog activity, string key)
            => activity.Metadata != null && activity.Metadata.TryGetValue(key, out var value)
               && value?.ToString() is { Length: > 0 } text
                ? text
                : null;
    }
}
