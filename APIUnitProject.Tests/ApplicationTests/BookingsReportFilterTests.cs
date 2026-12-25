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
        public void TheSearchText_IsNotReadAsAPattern()
        {
            var query = new GetBookingsMongoQuery("", ".*(a+)+$", 1, 10, "lastModified", -1, new List<int> { 1 });

            var conditions = query.BsonPipeline![0]["$match"]["$or"].AsBsonArray;

            Assert.Equal(2, conditions.Count);
            Assert.All(conditions, c => Assert.Equal(@"\.\*\(a\+\)\+\$", c[0]["$regex"].AsBsonRegularExpression.Pattern));
        }

        [Theory]
        [InlineData("ROOMNUMBER", "roomNumber")]
        [InlineData("checkInDate", "checkInDate")]
        [InlineData("guest.passportNumber", "lastModified")]
        [InlineData("$where", "lastModified")]
        [InlineData(null, "lastModified")]
        public void OnlyKnownFields_CanBeSortedBy(string? requested, string expected)
        {
            var query = new GetBookingsMongoQuery("", "", 1, 10, requested!, 1, new List<int> { 1 });

            var sort = query.BsonPipeline!.Last()["$facet"]["results"][0]["$sort"].AsBsonDocument;

            Assert.Equal(new BsonDocument(expected, 1), sort);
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
