using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using MongoDB.Bson;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application.Guests;
using PropertyMaster.Application.Search;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    public class SearchControllerTests
    {
        private readonly Mock<IMediator> _mediator = new();
        private readonly Mock<IGuestMasterAccess> _guestAccess = new();
        private readonly Mock<IUserPropertyScope> _scope = new();
        private GlobalSearchQuery? _sent;

        public SearchControllerTests()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GlobalSearchQuery>(), It.IsAny<CancellationToken>()))
                .Callback<IRequest<GlobalSearchResult>, CancellationToken>((q, _) => _sent = (GlobalSearchQuery)q)
                .ReturnsAsync(GlobalSearchResult.Empty);
            _scope.Setup(s => s.PropertyIdsAsync(It.IsAny<ClaimsPrincipal>(), 7, It.IsAny<CancellationToken>())).ReturnsAsync(new[] { 1, 2, 3 });
        }

        private SearchController Controller(params Claim[] extra)
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["GuestSettings:DemoPropertyId"] = "99" }).Build();
            var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "7") }.Concat(extra), "test");
            return new SearchController(_mediator.Object, _guestAccess.Object, _scope.Object, configuration)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } }
            };
        }

        [Fact]
        public async Task GuestsFromGuestMasterAccess_BookingsFromPropertyAccess_BothNarrowedBySelection()
        {
            _guestAccess.Setup(a => a.ForUser(7, It.IsAny<CancellationToken>())).ReturnsAsync(new GuestAccess(true, false, new[] { 1, 2 }));

            await Controller().Search("smith", new List<int> { 2, 3, 4 });

            Assert.Equal(new[] { 2 }, _sent!.GuestPropertyIds);
            Assert.Equal(new[] { 2, 3 }, _sent.BookingPropertyIds);
        }

        [Fact]
        public async Task WithoutGuestMasterAccess_NoGuestsAreSearched()
        {
            _guestAccess.Setup(a => a.ForUser(7, It.IsAny<CancellationToken>())).ReturnsAsync(GuestAccess.None);

            await Controller().Search("smith");

            Assert.Empty(_sent!.GuestPropertyIds);
            Assert.Equal(new[] { 1, 2, 3 }, _sent.BookingPropertyIds);
        }

        [Fact]
        public async Task DemoGuest_GuestsOfTheDemoPropertyOnly_WhateverItsMenuPermissions()
        {
            await Controller(new Claim("role", "Guest")).Search("smith");

            Assert.Equal(new[] { 99 }, _sent!.GuestPropertyIds);
            _guestAccess.Verify(a => a.ForUser(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task SearchCancelledByTheBrowser_Returns499_NotAnError()
        {
            using var aborted = new CancellationTokenSource();
            aborted.Cancel();
            _guestAccess.Setup(a => a.ForUser(7, It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException(aborted.Token));

            var result = await Controller().Search("smith", ct: aborted.Token);

            Assert.Equal(499, Assert.IsType<StatusCodeResult>(result.Result).StatusCode);
        }

        [Fact]
        public async Task CancellationNotAskedForByTheBrowser_IsStillAnError()
        {
            _guestAccess.Setup(a => a.ForUser(7, It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());

            await Assert.ThrowsAsync<OperationCanceledException>(() => Controller().Search("smith"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData(" a ")]
        public async Task TooShortText_SearchesNothing(string? q)
        {
            var result = await Controller().Search(q);

            Assert.Same(GlobalSearchResult.Empty, Assert.IsType<OkObjectResult>(result.Result).Value);
            _mediator.Verify(m => m.Send(It.IsAny<GlobalSearchQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    public class GlobalSearchFilterTests
    {
        private static BsonDocument Render(FilterDefinition<BsonDocument> f) =>
            f.Render(MongoDB.Bson.Serialization.BsonSerializer.LookupSerializer<BsonDocument>(), MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry);

        [Fact]
        public void Bookings_AreLimitedToTheProperties_AndTextIsNeverAPattern()
        {
            var rendered = Render(GlobalSearchFilter.Bookings("(.*", new[] { 1, 3 }, new[] { 5L }));

            Assert.Equal(new BsonDocument("$in", new BsonArray { 1, 3 }), rendered["propertyId"]);
            var anyOf = rendered["$or"].AsBsonArray.Select(c => c.AsBsonDocument).ToList();
            Assert.Equal(@"\(\.\*", anyOf[0]["bookingId"].AsBsonRegularExpression.Pattern);
            Assert.Equal(new BsonDocument("$in", new BsonArray { 5L }), anyOf[2]["guestId"]);
        }

        [Fact]
        public void Bookings_WithNoMatchingGuests_SearchOnlyIdAndRoom() =>
            Assert.Equal(2, Render(GlobalSearchFilter.Bookings("101", new[] { 1 }, Array.Empty<long>()))["$or"].AsBsonArray.Count);

        [Fact]
        public void GuestNames_MatchOnlyFirstAndLastName_EachWord_NeverAPattern()
        {
            var words = Render(GlobalSearchFilter.GuestNames("jane (.*"))["$and"].AsBsonArray.Select(w => w.AsBsonDocument).ToList();

            Assert.Equal(2, words.Count);
            foreach (var word in words)
            {
                var fields = word["$or"].AsBsonArray.Select(c => c.AsBsonDocument.Names.Single()).ToList();
                Assert.Equal(new[] { "firstName", "lastName" }, fields);
            }
            Assert.Equal(@"\(\.\*", words[1]["$or"][0]["firstName"].AsBsonRegularExpression.Pattern);
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData(" x ", null)]
        [InlineData("  jo ", "jo")]
        public void Normalise_TrimsAndRejectsShortText(string? input, string? expected) =>
            Assert.Equal(expected, GlobalSearchFilter.Normalise(input));

        [Fact]
        public async Task NoProperties_SearchesNothing()
        {
            var db = new Mock<IMongoDatabase>(MockBehavior.Strict);
            var result = await new GlobalSearchQueryHandler(db.Object).Handle(new GlobalSearchQuery("smith", Array.Empty<int>(), Array.Empty<int>()), default);
            Assert.Empty(result.Guests);
            Assert.Empty(result.Bookings);
        }
    }
}
