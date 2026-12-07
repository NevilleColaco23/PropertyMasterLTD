using MongoDB.Bson;
using PropertyMaster.Application.Common.Bookings.BookingsQuery;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>The report's status filter ("Confirmation" query value) turns into the right $match.</summary>
    public class BookingsReportFilterTests
    {
        private static BsonDocument? Match(string? confirmation)
        {
            var query = new GetBookingsMongoQuery(
                bookingId: "", filterString: "", pageIndex: 1, pageSize: 10, orderBy: "lastModified", sortDirection: -1,
                propertyIds: new List<int> { 1 }, confirmation: confirmation);

            return query.BsonPipeline!
                .Select(s => s.AsBsonDocument)
                .FirstOrDefault(s => s.Contains("$match"))?["$match"].AsBsonDocument;
        }

        [Theory]
        [InlineData("checkedin", "checkedin")]
        [InlineData("checkedout", "checkedout")]
        [InlineData("CheckedIn", "checkedin")]   // case-insensitive
        [InlineData("cancelled", "cancelled")]
        public void StatusFilter_MatchesOnlyThatStatus(string confirmation, string expectedStatus)
        {
            var match = Match(confirmation)!;
            Assert.Equal(expectedStatus, match["status"].AsString);
        }

        [Fact]
        public void Unconfirmed_ExcludesCancelledAndRequiresNotConfirmed()
        {
            var match = Match("unconfirmed")!;
            Assert.False(match["isConfirmed"].AsBoolean);
            Assert.True(match["status"].AsBsonDocument.Contains("$nin"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("all")]
        public void NoStatusFilter_DoesNotRestrictOnStatus(string? confirmation)
        {
            var match = Match(confirmation)!;
            Assert.False(match.Contains("status"));
        }
    }
}
