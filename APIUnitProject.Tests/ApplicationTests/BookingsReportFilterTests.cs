using MongoDB.Bson;
using Moq;
using PropertyMaster.Application.Common.Bookings;
using PropertyMaster.Application.Common.Bookings.BookingsQuery;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>The report's status filter ("Confirmation" query value) turns into the right $match.</summary>
    public class BookingsReportFilterTests
    {
        private static BsonDocument? Match(string? confirmation, DateTime? localDate = null)
        {
            var query = new GetBookingsMongoQuery(
                bookingId: "", filterString: "", pageIndex: 1, pageSize: 10, orderBy: "lastModified", sortDirection: -1,
                propertyIds: new List<int> { 1 }, confirmation: confirmation, localDate: localDate);

            return MatchOf(query);
        }

        private static BsonDocument? MatchOf(INamedQuery query)
        {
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

        [Fact]
        public void Arriving_IsDueByTheHotelsDate_AndStillWaitingForCheckIn()
        {
            // A date far from the real one, so this fails if the server's own date is used
            var match = Match("Arriving", new DateTime(2025, 3, 10))!;

            var tomorrow = new BsonDateTime(new DateTime(2025, 3, 11, 0, 0, 0, DateTimeKind.Utc));
            Assert.Equal(new BsonDocument("$lt", tomorrow), match["checkInDate"].AsBsonDocument);     // today or earlier
            Assert.Equal(new BsonDocument("$gte", tomorrow), match["checkOutDate"].AsBsonDocument);   // after today
            foreach (var status in new[] { "checkedin", "checkin", "checkedout", "checkout", "cancelled" })
                Assert.Contains(status, match["status"]["$nin"].AsBsonArray);
            Assert.DoesNotContain("confirmed", match["status"]["$nin"].AsBsonArray);
            Assert.Contains("Cancelled", match["Status"]["$nin"].AsBsonArray);
            Assert.False(match.Contains("isConfirmed"));   // unconfirmed arrivals are listed too
        }

        [Fact]
        public async Task Arriving_FiltersTheListAndTheExportTheSameWay()
        {
            var sent = new List<INamedQuery>();
            var unitOfWork = new Mock<IUnitOfWork> { DefaultValue = DefaultValue.Mock };
            Mock.Get(unitOfWork.Object.Bookings!)
                .Setup(b => b.GetPagedListBy<GetBookingsListDTO>(It.IsAny<string>(), Capture.In(sent)))
                .Returns(() => new() { results = new(), totalCount = new() });
            var today = new DateTime(2025, 3, 10);

            await new GetBookingsListQueryHandler(unitOfWork.Object).Handle(
                new GetBookingsListQuery { PropertyIds = { 1 }, Confirmation = "arriving", LocalDate = today }, default);
            await new ExportBookingsQueryHandler(unitOfWork.Object).Handle(
                new ExportBookingsQuery { PropertyIds = { 1 }, Confirmation = "arriving", LocalDate = today }, default);

            Assert.Equal(2, sent.Count);
            Assert.Equal(Match("arriving", today), MatchOf(sent[0]));
            Assert.Equal(Match("arriving", today), MatchOf(sent[1]));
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
