using PropertyMaster.Domain.UserActivity;
using System;
using System.Collections.Generic;

namespace PropertyMaster.Application.UserActivity.DTOs
{
    /// <summary>
    /// DTO for user activity display
    /// </summary>
    public class UserActivityDTO
    {
        public int ActivityId { get; set; }
        public int UserId { get; set; }
        public string Username { get; set; }
        public string ActivityType { get; set; }
        public string EntityType { get; set; }
        public int? EntityId { get; set; }
        public string Action { get; set; }
        public string Description { get; set; }

        /// <summary>
        /// Human-readable activity message for reports and widgets
        /// Example: "John Doe viewed All Dashboards while working on Sunset Villa property"
        /// </summary>
        public string DisplayMessage { get; set; }

        public Dictionary<string, object>? Metadata { get; set; }
        public DateTime Timestamp { get; set; }
        public bool IsSuccess { get; set; }
        public string ErrorMessage { get; set; }
        public long? DurationMs { get; set; }
        public string Module { get; set; }

        /// <summary>
        /// Time ago formatted string (e.g., "5 minutes ago")
        /// </summary>
        public string TimeAgo
        {
            get
            {
                var timeSpan = DateTime.UtcNow - Timestamp;
                
                if (timeSpan.TotalMinutes < 1)
                    return "just now";
                if (timeSpan.TotalMinutes < 60)
                    return $"{(int)timeSpan.TotalMinutes} minute{((int)timeSpan.TotalMinutes != 1 ? "s" : "")} ago";
                if (timeSpan.TotalHours < 24)
                    return $"{(int)timeSpan.TotalHours} hour{((int)timeSpan.TotalHours != 1 ? "s" : "")} ago";
                if (timeSpan.TotalDays < 30)
                    return $"{(int)timeSpan.TotalDays} day{((int)timeSpan.TotalDays != 1 ? "s" : "")} ago";
                if (timeSpan.TotalDays < 365)
                    return $"{(int)(timeSpan.TotalDays / 30)} month{((int)(timeSpan.TotalDays / 30) != 1 ? "s" : "")} ago";
                
                return $"{(int)(timeSpan.TotalDays / 365)} year{((int)(timeSpan.TotalDays / 365) != 1 ? "s" : "")} ago";
            }
        }
    }

    /// <summary>
    /// DTO for activity summary (for dashboard widget)
    /// </summary>
    public class ActivitySummaryDTO
    {
        public int TotalToday { get; set; }
        public int TotalYesterday { get; set; }
        public int TotalThisMonth { get; set; }
        public int TotalLastMonth { get; set; }
        public int TotalPreviousMonth { get; set; }
        public List<UserActivityDTO> RecentActivities { get; set; } = new();
        public Dictionary<string, int> ActivityTypeCount { get; set; } = new();
    }

    /// <summary>
    /// Lightweight DTO for activity widget (displays only essential fields)
    /// Used for dashboard widgets showing recent activity feed
    /// </summary>
    public class ActivityWidgetDTO
    {
        /// <summary>
        /// Human-readable activity message
        /// Example: "John Doe viewed All Dashboards while working on Sunset Villa property"
        /// </summary>
        public string DisplayMessage { get; set; }

        /// <summary>
        /// When the activity occurred
        /// </summary>
        public DateTime Timestamp { get; set; }

        /// <summary>
        /// Action performed (e.g., "View Property", "Create Booking", "Update Room")
        /// </summary>
        public string Action { get; set; }

        /// <summary>The kind of activity (Create, Update, Delete, Login, Export, View...), for the row's icon.</summary>
        public string ActivityType { get; set; }

        /// <summary>The area of the app it happened in (e.g. "Bookings"), when known.</summary>
        public string? Module { get; set; }

        /// <summary>Whether it worked; failed attempts (e.g. a booking move that was refused) are logged too.</summary>
        public bool IsSuccess { get; set; }

        /// <summary>Why it failed, e.g. "Guest name is required" (what the user was shown). Null when it worked.</summary>
        public string? ErrorMessage { get; set; }

        /// <summary>What changed, old → new, e.g. "Price: (none) → 3000; Payment status: Pending → Paid". Null when not recorded.</summary>
        public string? Changes { get; set; }

        /// <summary>The kind of record acted on, e.g. "Booking".</summary>
        public string? EntityType { get; set; }

        /// <summary>The id of the record acted on (a booking id), so the widget can open it. Null when not recorded.</summary>
        public string? EntityRef { get; set; }

        // Deliberately no IP address, user agent or session: widgets show the user's own actions, not tracking data.

        /// <summary>
        /// Time ago formatted string (e.g., "5 minutes ago")
        /// </summary>
        public string TimeAgo
        {
            get
            {
                var timeSpan = DateTime.UtcNow - Timestamp;

                if (timeSpan.TotalMinutes < 1)
                    return "just now";
                if (timeSpan.TotalMinutes < 60)
                    return $"{(int)timeSpan.TotalMinutes} minute{((int)timeSpan.TotalMinutes != 1 ? "s" : "")} ago";
                if (timeSpan.TotalHours < 24)
                    return $"{(int)timeSpan.TotalHours} hour{((int)timeSpan.TotalHours != 1 ? "s" : "")} ago";
                if (timeSpan.TotalDays < 30)
                    return $"{(int)timeSpan.TotalDays} day{((int)timeSpan.TotalDays != 1 ? "s" : "")} ago";
                if (timeSpan.TotalDays < 365)
                    return $"{(int)(timeSpan.TotalDays / 30)} month{((int)(timeSpan.TotalDays / 30) != 1 ? "s" : "")} ago";

                return $"{(int)(timeSpan.TotalDays / 365)} year{((int)(timeSpan.TotalDays / 365) != 1 ? "s" : "")} ago";
            }
        }
    }
}
