using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.UserActivity.DTOs;
using PropertyMaster.Application.UserActivity.Handlers;
using PropertyMaster.Application.UserActivity.Queries;
using PropertyMaster.Domain.UserActivity;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>
    /// The activity endpoints may only ever read the signed-in user's own activity (the user from the token).
    /// </summary>
    public class UserActivityScopeTests
    {
        private const int Me = 7;

        private static Mock<ICurrentUserService> CurrentUser(string userId)
        {
            var currentUser = new Mock<ICurrentUserService>();
            currentUser.Setup(c => c.UserId).Returns(userId);
            return currentUser;
        }

        private static UserActivityLog Log(int id, int userId, DateTime timestamp) => new UserActivityLog
        {
            Id = id,
            UserId = userId,
            Username = "user" + userId,
            ActivityType = ActivityType.View,
            Action = "Viewed bookings",
            DisplayMessage = "Viewed bookings",
            Timestamp = timestamp,
            IPAddress = "203.0.113.5"
        };

        private static Mock<IUserActivityRepository> Repository(List<FilterDefinition<UserActivityLog>> usedFilters, List<UserActivityLog> logs)
        {
            var repository = new Mock<IUserActivityRepository>();
            repository.Setup(r => r.FindAsync(It.IsAny<FilterDefinition<UserActivityLog>>()))
                      .Callback<FilterDefinition<UserActivityLog>>(f => usedFilters.Add(f))
                      .ReturnsAsync(logs);
            repository.Setup(r => r.CountAsync(It.IsAny<FilterDefinition<UserActivityLog>>()))
                      .Callback<FilterDefinition<UserActivityLog>>(f => usedFilters.Add(f))
                      .ReturnsAsync(0L);
            return repository;
        }

        private static BsonDocument Render(FilterDefinition<UserActivityLog> filter)
            => filter.Render(BsonSerializer.SerializerRegistry.GetSerializer<UserActivityLog>(), BsonSerializer.SerializerRegistry);

        /// <summary>True when the rendered filter requires UserId == userId (directly or inside an $and).</summary>
        private static bool RestrictsToUser(BsonDocument filter, int userId)
        {
            if (filter.Contains("UserId"))
                return filter["UserId"].IsInt32 && filter["UserId"].AsInt32 == userId;
            return filter.Contains("$and")
                && filter["$and"].AsBsonArray.Any(part => part.IsBsonDocument && RestrictsToUser(part.AsBsonDocument, userId));
        }

        [Fact]
        public async Task Summary_OnlyQueriesTheSignedInUsersActivity()
        {
            var used = new List<FilterDefinition<UserActivityLog>>();
            var repository = Repository(used, new List<UserActivityLog> { Log(1, Me, DateTime.UtcNow) });
            var handler = new GetActivitySummaryQueryHandler(repository.Object, CurrentUser(Me.ToString()).Object);

            var result = await handler.Handle(new GetActivitySummaryQuery(10), default);

            Assert.NotEmpty(used);
            Assert.All(used, f => Assert.True(RestrictsToUser(Render(f), Me), Render(f).ToString()));
            Assert.Single(result.RecentActivities);
            Assert.Equal(Me, result.RecentActivities[0].UserId);
        }

        [Theory]
        [InlineData("Anonymous")]
        [InlineData("System")]
        [InlineData("0")]
        [InlineData("ext:Google:someone@example.com")]
        public async Task Summary_WithoutANumericSignedInUser_ReturnsNothingAndDoesNotQuery(string userId)
        {
            var used = new List<FilterDefinition<UserActivityLog>>();
            var repository = Repository(used, new List<UserActivityLog> { Log(1, 3, DateTime.UtcNow) });
            var handler = new GetActivitySummaryQueryHandler(repository.Object, CurrentUser(userId).Object);

            var result = await handler.Handle(new GetActivitySummaryQuery(10), default);

            Assert.Empty(used);
            Assert.Empty(result.RecentActivities);
            Assert.Equal(0, result.TotalToday);
        }

        [Fact]
        public async Task WidgetData_OnlyQueriesTheSignedInUsersActivity_NewestFirst()
        {
            var used = new List<FilterDefinition<UserActivityLog>>();
            var now = DateTime.UtcNow;
            var repository = Repository(used, new List<UserActivityLog>
            {
                Log(1, Me, now.AddMinutes(-10)),
                Log(2, Me, now),
            });
            var handler = new GetActivityWidgetDataQueryHandler(repository.Object, CurrentUser(Me.ToString()).Object);

            var result = await handler.Handle(new GetActivityWidgetDataQuery(15), default);

            var filter = Assert.Single(used);
            Assert.True(RestrictsToUser(Render(filter), Me), Render(filter).ToString());
            Assert.Equal(2, result.Count);
            Assert.True(result[0].Timestamp > result[1].Timestamp);
        }

        [Fact]
        public async Task WidgetData_WithoutANumericSignedInUser_ReturnsNothing()
        {
            var used = new List<FilterDefinition<UserActivityLog>>();
            var repository = Repository(used, new List<UserActivityLog> { Log(1, 3, DateTime.UtcNow) });
            var handler = new GetActivityWidgetDataQueryHandler(repository.Object, CurrentUser("Anonymous").Object);

            var result = await handler.Handle(new GetActivityWidgetDataQuery(15), default);

            Assert.Empty(used);
            Assert.Empty(result);
        }

        [Fact]
        public async Task WidgetData_ActivityLogWidget_GetsTheNewest50WithTypeModuleAndOutcome()
        {
            var now = DateTime.UtcNow;
            var logs = Enumerable.Range(1, 80).Select(i => Log(i, Me, now.AddMinutes(-i))).ToList();
            logs[0].ActivityType = ActivityType.Update;
            logs[0].Module = "Bookings";
            logs[0].IsSuccess = false;
            var handler = new GetActivityWidgetDataQueryHandler(Repository(new(), logs).Object, CurrentUser(Me.ToString()).Object);

            var result = await handler.Handle(new GetActivityWidgetDataQuery(50), default);

            Assert.Equal(50, result.Count);
            Assert.Equal(logs[0].Timestamp, result[0].Timestamp);     // newest first
            Assert.Equal(logs[49].Timestamp, result[49].Timestamp);   // and nothing older than the 50th
            Assert.Equal("Update", result[0].ActivityType);
            Assert.Equal("Bookings", result[0].Module);
            Assert.False(result[0].IsSuccess);
        }

        [Fact]
        public void WidgetData_CarriesNoTrackingData()
        {
            var fields = typeof(ActivityWidgetDTO).GetProperties().Select(p => p.Name).ToList();

            Assert.DoesNotContain("IPAddress", fields);
            Assert.DoesNotContain("UserAgent", fields);
            Assert.DoesNotContain("SessionId", fields);
            Assert.DoesNotContain("Metadata", fields);
        }

        [Fact]
        public async Task WidgetData_ReturnsAtMostMaxCount()
        {
            var used = new List<FilterDefinition<UserActivityLog>>();
            var now = DateTime.UtcNow;
            var logs = Enumerable.Range(1, OwnActivityScope.MaxCount + 50).Select(i => Log(i, Me, now.AddSeconds(-i))).ToList();
            var handler = new GetActivityWidgetDataQueryHandler(Repository(used, logs).Object, CurrentUser(Me.ToString()).Object);

            var result = await handler.Handle(new GetActivityWidgetDataQuery(100000), default);

            Assert.Equal(OwnActivityScope.MaxCount, result.Count);
        }

        [Theory]
        [InlineData(-5, 1)]
        [InlineData(0, 1)]
        [InlineData(10, 10)]
        [InlineData(100, 100)]
        [InlineData(5000, 100)]
        public void ClampCount_KeepsTheCountBetweenOneAndMax(int requested, int expected)
            => Assert.Equal(expected, OwnActivityScope.ClampCount(requested));
    }
}
