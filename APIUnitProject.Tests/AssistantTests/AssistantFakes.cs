using Moq;
using PropertyMaster.Application.AdminSettings;
using PropertyMaster.Application.Assistant;

namespace APIUnitProject.Tests.AssistantTests
{
    /// <summary>A clock the test can move.</summary>
    public sealed class FakeClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public sealed class FakeUsageStore : IAssistantUsageStore
    {
        public Dictionary<string, int> Counts { get; } = new();
        private static string Key(string subject, DateOnly day) => $"{subject}|{day:yyyy-MM-dd}";

        public int Count(string subject, DateOnly day) => Counts.GetValueOrDefault(Key(subject, day));
        public void Set(string subject, DateOnly day, int count) => Counts[Key(subject, day)] = count;

        public Task<int> GetAsync(string subject, DateOnly day, CancellationToken ct = default) => Task.FromResult(Count(subject, day));

        public Task<bool> TryConsumeAsync(string subject, DateOnly day, int limit, CancellationToken ct = default)
        {
            if (Count(subject, day) >= limit) return Task.FromResult(false);
            Counts[Key(subject, day)] = Count(subject, day) + 1;
            return Task.FromResult(true);
        }

        public Task ReleaseAsync(string subject, DateOnly day, CancellationToken ct = default)
        {
            if (Count(subject, day) > 0) Counts[Key(subject, day)] = Count(subject, day) - 1;
            return Task.CompletedTask;
        }
    }

    public sealed class FakeAccessStore : IAssistantAccessStore
    {
        public Dictionary<int, AssistantUserAccess> Items { get; } = new();
        public Task<AssistantUserAccess?> GetAsync(int userId, CancellationToken ct = default) => Task.FromResult(Items.GetValueOrDefault(userId));
        public Task<IReadOnlyList<AssistantUserAccess>> AllAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AssistantUserAccess>>(Items.Values.ToList());
        public Task SetAsync(AssistantUserAccess access, int changedBy, CancellationToken ct = default) { Items[access.UserId] = access; return Task.CompletedTask; }
    }

    public static class Convo
    {
        public const string A = "3f2b8c1e-5d4a-4e7b-9a10-2c6d8e0f1a11";
        public const string B = "9b7e4d20-1c3f-4a85-8e62-0d5f7a3c2b22";
    }

    public sealed class FakePendingActions : IAssistantPendingActions
    {
        public List<PendingAssistantAction> Items { get; } = new();
        private int _next = 1;

        public Task<PendingAssistantAction> StageAsync(int userId, string conversationId, string kind, string payloadJson, string summary, string requestId, CancellationToken ct = default)
        {
            Items.RemoveAll(a => a.UserId == userId && a.ConversationId == conversationId);
            var action = new PendingAssistantAction($"act{_next++}", userId, conversationId, kind, payloadJson, summary, requestId, DateTime.UtcNow.AddMinutes(10));
            Items.Add(action);
            return Task.FromResult(action);
        }

        public Task<PendingAssistantAction?> PeekAsync(int userId, string conversationId, string? id, CancellationToken ct = default) =>
            Task.FromResult(Items.LastOrDefault(a => a.UserId == userId && a.ConversationId == conversationId && (string.IsNullOrEmpty(id) || a.Id == id)));

        public Task<PendingAssistantAction?> TakeAsync(int userId, string conversationId, string id, CancellationToken ct = default)
        {
            var action = Items.FirstOrDefault(a => a.UserId == userId && a.ConversationId == conversationId && a.Id == id);
            if (action != null) Items.Remove(action);
            return Task.FromResult(action);
        }
    }

    public sealed class FakeCallerContext : IAssistantCallerContext
    {
        public AssistantCaller Caller { get; set; } = new(7, false);
        public List<int> Allowed { get; set; } = new() { 1 };
        public Task<IReadOnlyList<int>> AllowedPropertyIdsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<int>>(Allowed);
    }

    public static class Settings
    {
        /// <summary>The Admin Settings the assistant reads, with the given values.</summary>
        public static Mock<IAppSettings> With(bool master, bool guest = false, int guestLimit = 5, int userLimit = 20)
        {
            var settings = new Mock<IAppSettings>();
            settings.Setup(s => s.IsEnabledAsync(AppSettingKeys.AssistantEnabled, It.IsAny<CancellationToken>())).ReturnsAsync(master);
            settings.Setup(s => s.IsEnabledAsync(AppSettingKeys.AssistantGuestEnabled, It.IsAny<CancellationToken>())).ReturnsAsync(guest);
            settings.Setup(s => s.GetIntAsync(AppSettingKeys.AssistantGuestDailyLimit, It.IsAny<CancellationToken>())).ReturnsAsync(guestLimit);
            settings.Setup(s => s.GetIntAsync(AppSettingKeys.AssistantUserDailyLimit, It.IsAny<CancellationToken>())).ReturnsAsync(userLimit);
            return settings;
        }
    }
}
