namespace PropertyMaster.Application.UserActivity.Services
{
    /// <summary>
    /// What an action knows about what it just did, for its activity-log record: which record it acted on and what
    /// changed. One per request (scoped). A handler fills it in; ActivityLoggingActionFilter reads it after the action
    /// has run and uses it for the record's message and metadata. When nothing fills it in, the filter builds its
    /// generic message as before.
    /// </summary>
    public class ActivityDetails
    {
        /// <summary>Metadata key for the readable change list, e.g. "Price: (none) → 3000; Payment status: Pending → Paid".</summary>
        public const string ChangesKey = "Changes";

        /// <summary>Metadata key for the id of the record acted on (a booking id is a string, so it can't go in EntityId).</summary>
        public const string EntityRefKey = "EntityRef";

        /// <summary>What was done, past tense, e.g. "checked in".</summary>
        public string? Done { get; private set; }

        /// <summary>What was tried, for a failed attempt, e.g. "check in".</summary>
        public string? Attempted { get; private set; }

        /// <summary>The record acted on, readable, e.g. "booking K7Q2M9XP4A (John Smith, Room 101)".</summary>
        public string? Target { get; private set; }

        /// <summary>Who did it, for a request that is not signed in and doesn't name the user (the code step of a login).</summary>
        public string? ActingUser { get; set; }

        public string? EntityType { get; private set; }
        public string? EntityRef { get; private set; }

        /// <summary>The fields that changed, old → new, joined with "; ". Empty or null when nothing changed.</summary>
        public string? Changes { get; set; }

        public bool IsDescribed => !string.IsNullOrWhiteSpace(Target) && !string.IsNullOrWhiteSpace(Done);

        public void Describe(string done, string attempted, string entityType, string entityRef, string target)
        {
            Done = done;
            Attempted = attempted;
            EntityType = entityType;
            EntityRef = entityRef;
            Target = target;
        }

        /// <summary>"checked in booking X (…)", or "tried to check in booking X (…)" when it failed. No user or property.</summary>
        public string Sentence(bool isSuccess)
            => isSuccess ? $"{Done} {Target}" : $"tried to {Attempted} {Target}";

        /// <summary>The record's Action, e.g. "Checked in booking K7Q2M9XP4A".</summary>
        public string ActionText()
            => $"{char.ToUpperInvariant(Done![0])}{Done[1..]} {EntityType?.ToLowerInvariant()} {EntityRef}".Trim();
    }
}
