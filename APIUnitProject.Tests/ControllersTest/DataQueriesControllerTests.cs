using System.Net;
using System.Security.Claims;
using APIUnitProject.Tests.AssistantTests;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.FeatureManagement;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application.Assistant;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.DataQueries;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.WebApi.API;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    public class DataQueriesControllerTests
    {
        private readonly Mock<IMediator> _mediator = new();
        private RunDataQuery? _ran;
        private GetDataCatalogQuery? _catalog;
        private readonly Mock<IFeatureManager> _features = new();

        public DataQueriesControllerTests()
        {
            _mediator.Setup(m => m.Send(It.IsAny<RunDataQuery>(), It.IsAny<CancellationToken>()))
                .Callback((IRequest<DataQueryResult> q, CancellationToken _) => _ran = (RunDataQuery)q);
            _mediator.Setup(m => m.Send(It.IsAny<GetDataCatalogQuery>(), It.IsAny<CancellationToken>()))
                .Callback((IRequest<DataCatalogDto> q, CancellationToken _) => _catalog = (GetDataCatalogQuery)q);
        }

        private DataQueriesController Controller(IUserPropertyScope scope, params string[] viewable)
        {
            return TestAccess.SignedIn(new DataQueriesController(_mediator.Object, TestAccess.Queries(viewable.Contains, _adminCheckFails), scope, _features.Object, new FakeCallerContext()));
        }

        private Exception? _adminCheckFails;

        private static DataQueryRequest Ask(string dataSet, params int[] propertyIds) =>
            new() { DataSet = dataSet, Columns = new() { "property" }, PropertyIds = propertyIds.ToList() };

        private static int? Status(IActionResult? result) => Assert.IsAssignableFrom<ObjectResult>(result).StatusCode;

        [Fact]
        public async Task RequestedProperties_OutsideTheUsersList_AreDropped()
        {
            await Controller(TestAccess.Scope(5, 7).Object, "query-builder", "rooms-master").Run(Ask("rooms", 7, 99), default);
            Assert.Equal(new[] { 7 }, _ran!.ScopePropertyIds);
            Assert.Equal(new[] { 5, 7 }, _ran.PermittedPropertyIds);
        }

        [Fact]
        public async Task OnlyOtherProperties_NeverMeansAllProperties()
        {
            await Controller(TestAccess.Scope(5, 7).Object, "query-builder", "rooms-master").Run(Ask("rooms", 99), default);
            Assert.Empty(_ran!.ScopePropertyIds);
        }

        [Theory]
        [InlineData("guests", new[] { "query-builder", "bookingsReport", "rooms-master" })]   // no Guest Master
        [InlineData("bookings", new[] { "query-builder", "guest-master" })]
        [InlineData("rooms", new[] { "rooms-master" })]   // no Query Builder
        [InlineData("staff", new[] { "query-builder", "guest-master", "property-master" })]
        [InlineData("roomBlocks", new[] { "query-builder", "rooms-master" })]   // the blocks belong to the Bookings page
        [InlineData("properties", new[] { "query-builder", "rooms-master", "staff-master" })]
        public async Task WithoutBothPages_TheAnswerIs403(string dataSet, string[] viewable)
        {
            Assert.Equal(403, Status((await Controller(TestAccess.Scope(5).Object, viewable).Run(Ask(dataSet), default)).Result));
            Assert.Null(_ran);
        }

        [Fact]
        public async Task Catalog_NeedsTheQueryBuilderPage()
        {
            Assert.Equal(403, Status((await Controller(TestAccess.Scope(5).Object, "rooms-master").GetCatalog(default)).Result));
            Assert.Null(_catalog);
        }

        [Fact]
        public async Task UnknownDataSet_Is400() =>
            Assert.Equal(400, Status((await Controller(TestAccess.Scope(5).Object, "query-builder").Run(Ask("Users"), default)).Result));

        [Fact]
        public async Task DemoGuest_UsesAllDataSetsAboutHotels_ForTheDemoPropertyOnly()
        {
            var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["GuestSettings:DemoPropertyId"] = "-1" }).Build();
            var controller = Controller(new MongoUserPropertyScope(Mock.Of<IMongoDatabase>(MockBehavior.Strict), settings));
            controller.ControllerContext.HttpContext.User = User("9", guest: true);

            foreach (var dataSet in DataQueryCatalog.DataSets.Where(s => !s.WholeSystem).Select(s => s.Key))
            {
                await controller.Run(Ask(dataSet), default);
                Assert.Equal(new[] { -1 }, _ran!.ScopePropertyIds);
                Assert.Equal(new[] { -1 }, _ran.PermittedPropertyIds);
                Assert.DoesNotContain(DataQueryCatalog.NotTheDemoGuest, _ran.ViewablePages);

                await controller.Run(Ask(dataSet, 5), default);
                Assert.Empty(_ran!.ScopePropertyIds);
            }

            await controller.GetCatalog(default);
            Assert.Equal(new[] { -1 }, _catalog!.PermittedPropertyIds);
            Assert.DoesNotContain(DataQueryCatalog.NotTheDemoGuest, _catalog.ViewablePages);
        }

        // ----- Data for system admins only -----

        private async Task RefusesTheAdminData(DataQueriesController controller)
        {
            Exports(new DataQueryExport("users", "Users", "x", 1, false));
            foreach (var dataSet in new[] { "users", "menuAccess", "activity" })
            {
                Assert.Equal(403, Status((await controller.Run(Ask(dataSet), default)).Result));
                Assert.Equal(403, Status(await controller.Export(Ask(dataSet), new ActivityDetails(), default)));
            }
            Assert.Null(_ran);
            Assert.Null(_exported);

            // The catalog, the saved queries and the suggestions are made for exactly these rights
            SuggestDataQuery? suggest = null;
            ListSavedDataQueries? saved = null;
            Assistant(on: true);
            _mediator.Setup(m => m.Send(It.IsAny<SuggestDataQuery>(), It.IsAny<CancellationToken>()))
                .Callback((IRequest<DataQuerySuggestResult> q, CancellationToken _) => suggest = (SuggestDataQuery)q).ReturnsAsync(new DataQuerySuggestResult(DataQuerySuggestOutcome.Unusable));
            _mediator.Setup(m => m.Send(It.IsAny<ListSavedDataQueries>(), It.IsAny<CancellationToken>()))
                .Callback((IRequest<IReadOnlyList<SavedDataQueryDto>> q, CancellationToken _) => saved = (ListSavedDataQueries)q).ReturnsAsync(Array.Empty<SavedDataQueryDto>());
            await controller.GetCatalog(default);
            await controller.Suggest(Sentence, default);
            await controller.ListSaved(default);
            Assert.All(new[] { _catalog!.ViewablePages, suggest!.ViewablePages, saved!.User.ViewablePages }, pages => Assert.DoesNotContain(DataQueryCatalog.SystemAdminsOnly, pages));
        }

        [Fact]
        public Task AdminData_IsRefusedForANormalUser_WithEveryPage() => RefusesTheAdminData(Controller(TestAccess.Scope(5).Object,
            DataQueryCatalog.DataSets.SelectMany(DataQueryCatalog.PagesOf).Append("query-builder").Where(p => p != DataQueryCatalog.SystemAdminsOnly).ToArray()));

        [Fact]
        public Task AdminData_IsRefusedForTheDemoGuest_EvenWhenItsAccountWereASystemAdmin()
        {
            var controller = Controller(TestAccess.Scope(-1).Object, DataQueryCatalog.SystemAdminsOnly);
            controller.ControllerContext.HttpContext.User = User("9", guest: true);
            return RefusesTheAdminData(controller);
        }

        [Fact]
        public async Task AdminData_IsRefused_WhenTheCheckOfTheRightFails_AndOtherDataStillWorks()
        {
            _adminCheckFails = new TimeoutException("No database");
            var controller = Controller(TestAccess.Scope(5).Object, "query-builder", "rooms-master", DataQueryCatalog.SystemAdminsOnly);
            await RefusesTheAdminData(controller);

            await controller.Run(Ask("rooms"), default);
            Assert.NotNull(_ran);
        }

        [Fact]
        public async Task AdminData_NeedsTheQueryBuilderPageToo_AndIsReadAgainOnEveryRequest()
        {
            Assert.Equal(403, Status((await Controller(TestAccess.Scope(5).Object, DataQueryCatalog.SystemAdminsOnly).Run(Ask("users"), default)).Result));

            var isAdmin = true;
            var controller = TestAccess.SignedIn(new DataQueriesController(_mediator.Object, TestAccess.Queries(p => p == "query-builder" || isAdmin),
                TestAccess.Scope(5).Object, _features.Object, new FakeCallerContext()));
            await controller.Run(Ask("users"), default);
            Assert.NotNull(_ran);

            _ran = null;
            isAdmin = false;
            await RefusesTheAdminData(controller);
        }

        // ----- Export -----

        private ExportDataQuery? _exported;

        private void Exports(DataQueryExport export) => _mediator.Setup(m => m.Send(It.IsAny<ExportDataQuery>(), It.IsAny<CancellationToken>()))
            .Callback((IRequest<DataQueryExport> q, CancellationToken _) => _exported = (ExportDataQuery)q).ReturnsAsync(export);

        [Fact]
        public async Task Export_HasTheScopeAndTheRefusalsOfARun()
        {
            Exports(new DataQueryExport("rooms", "Rooms", "x", 1, false));
            await Controller(TestAccess.Scope(5, 7).Object, "query-builder", "rooms-master").Export(Ask("rooms", 7, 99), new ActivityDetails(), default);
            Assert.Equal(new[] { 7 }, _exported!.Query.ScopePropertyIds);
            Assert.Equal(new[] { 5, 7 }, _exported.Query.PermittedPropertyIds);

            _exported = null;
            var activity = new ActivityDetails();
            Assert.Equal(403, Status(await Controller(TestAccess.Scope(5).Object, "query-builder", "bookingsReport").Export(Ask("guests"), activity, default)));
            Assert.Equal(403, Status(await Controller(TestAccess.Scope(5).Object, "rooms-master").Export(Ask("rooms"), activity, default)));
            Assert.Equal(400, Status(await Controller(TestAccess.Scope(5).Object, "query-builder").Export(Ask("Users"), activity, default)));
            Assert.Null(_exported);
            Assert.False(activity.IsDescribed);
        }

        [Theory]
        [InlineData(true, "10000")]
        [InlineData(false, "")]
        public async Task Export_IsAUtf8File_NamedAfterTheData_ThatSaysWhenThereIsMore(bool more, string header)
        {
            Exports(new DataQueryExport("rooms", "Rooms", "Zoë", 10_000, more));
            var controller = Controller(TestAccess.Scope(5).Object, "query-builder", "rooms-master");
            var file = Assert.IsType<FileContentResult>(await controller.Export(Ask("rooms"), new ActivityDetails(), default));

            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, file.FileContents.Take(3));
            Assert.Matches(@"^rooms_\d{4}-\d{2}-\d{2}\.csv$", file.FileDownloadName);
            Assert.Equal(header, controller.Response.Headers[DataQueryExport.LimitedHeader].ToString());
        }

        [Fact]
        public async Task StaffAccess_ComesFromStaffMastersOwnRule_AndNothingElse()
        {
            await Controller(TestAccess.Scope(5).Object, "query-builder", "staff-master").Run(Ask("staff"), default);
            Assert.Equal(new[] { "query-builder", "staff-master", DataQueryCatalog.NotTheDemoGuest }.Order(), _ran!.ViewablePages.Order());
        }

        [Theory]
        [InlineData(new PrivateData[0], "Staff from the Query Builder (2 rows)")]
        [InlineData(new[] { PrivateData.Contact }, "Staff from the Query Builder (2 rows, with contact details)")]
        [InlineData(new[] { PrivateData.Messages }, "Staff from the Query Builder (2 rows, with activity messages)")]
        [InlineData(new[] { PrivateData.Contact, PrivateData.Notes }, "Staff from the Query Builder (2 rows, with contact details and guest notes)")]
        public async Task Export_SaysInTheActivityLog_ThatItHasPrivateData_WithoutTheData(PrivateData[] kinds, string expected)
        {
            Exports(new DataQueryExport("staff", "Staff", "Email\r\nann@example.com\r\n", 2, false) { Private = kinds });
            var activity = new ActivityDetails();
            await Controller(TestAccess.Scope(5).Object, "query-builder", "staff-master").Export(Ask("staff"), activity, default);

            var said = activity.Target!;
            Assert.Equal(expected, said);
            Assert.DoesNotContain("example.com", said);
        }

        // ----- Saved queries -----

        [Fact]
        public async Task Saved_UsesTheUserOfTheToken_AndAnswers404ForAnotherUsersQuery()
        {
            UpdateSavedDataQuery? update = null;
            DeleteSavedDataQuery? delete = null;
            _mediator.Setup(m => m.Send(It.IsAny<UpdateSavedDataQuery>(), It.IsAny<CancellationToken>()))
                .Callback((IRequest<SaveDataQueryResult> q, CancellationToken _) => update = (UpdateSavedDataQuery)q).ReturnsAsync(new SaveDataQueryResult(SaveDataQueryOutcome.NotFound));
            _mediator.Setup(m => m.Send(It.IsAny<DeleteSavedDataQuery>(), It.IsAny<CancellationToken>()))
                .Callback((IRequest<bool> q, CancellationToken _) => delete = (DeleteSavedDataQuery)q).ReturnsAsync(false);
            var controller = Controller(TestAccess.Scope(5).Object, "query-builder");
            controller.ControllerContext.HttpContext.User = User("42");

            Assert.Equal(404, Status(await controller.UpdateSaved("abc", new SaveDataQueryRequest { Name = "x" }, default)));
            Assert.Equal(404, Status(await controller.DeleteSaved("abc", default)));
            Assert.Equal((42, 42), (update!.User.UserId, delete!.UserId));
        }

        [Fact]
        public async Task Saved_NeedsTheQueryBuilderPage_AndAUser()
        {
            var controller = Controller(TestAccess.Scope(5).Object, "rooms-master");
            Assert.Equal(403, Status(await controller.ListSaved(default)));
            Assert.Equal(403, Status(await controller.CreateSaved(new SaveDataQueryRequest(), default)));
            controller.ControllerContext.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity("test"));
            Assert.IsType<UnauthorizedResult>(await controller.ListSaved(default));
        }

        [Theory]
        [InlineData(SaveDataQueryOutcome.NameTaken, "nameTaken")]
        [InlineData(SaveDataQueryOutcome.LimitReached, "limitReached")]
        public async Task Saved_Answers409_WithTheReason(SaveDataQueryOutcome outcome, string reason)
        {
            _mediator.Setup(m => m.Send(It.IsAny<CreateSavedDataQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(new SaveDataQueryResult(outcome));
            var result = await Controller(TestAccess.Scope(5).Object, "query-builder").CreateSaved(new SaveDataQueryRequest(), default);
            Assert.Equal(409, Status(result));
            Assert.Equal(reason, Property(result, "reason"));
        }

        [Theory]
        [InlineData(nameof(DataQueriesController.CreateSaved))]
        [InlineData(nameof(DataQueriesController.UpdateSaved))]
        [InlineData(nameof(DataQueriesController.DeleteSaved))]
        public void DemoGuest_CannotSave(string action)
        {
            var filter = Assert.IsType<NotForDemoGuestAttribute>(Assert.Single(typeof(DataQueriesController).GetMethod(action)!.GetCustomAttributes(typeof(NotForDemoGuestAttribute), false)));
            var http = new DefaultHttpContext { User = User("9", guest: true) };
            var context = new Microsoft.AspNetCore.Mvc.Filters.AuthorizationFilterContext(
                new ActionContext(http, new Microsoft.AspNetCore.Routing.RouteData(), new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor()),
                new List<Microsoft.AspNetCore.Mvc.Filters.IFilterMetadata>());
            filter.OnAuthorization(context);
            Assert.Equal(403, Status(context.Result));
        }

        // ----- Sentences -----

        private static readonly SuggestDataQueryRequest Sentence = new() { Text = "arrivals today" };

        private void Assistant(bool on, string reason = "ok", string? message = null)
        {
            _features.Setup(f => f.IsEnabledAsync(AssistantFeature.Name, It.IsAny<CancellationToken>())).ReturnsAsync(on);
            _mediator.Setup(m => m.Send(It.IsAny<AssistantStatusQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(new AssistantStatus(on, reason, 0, message));
        }

        private void Suggests(DataQuerySuggestResult result) =>
            _mediator.Setup(m => m.Send(It.IsAny<SuggestDataQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(result);

        private static object? Property(IActionResult result, string name)
        {
            var value = ((ObjectResult)result).Value!;
            return value.GetType().GetProperty(name)!.GetValue(value);
        }

        [Fact]
        public async Task Suggest_NeedsTheQueryBuilderPage()
        {
            Assistant(on: true);
            Assert.Equal(403, Status(await Controller(TestAccess.Scope(5).Object, "rooms-master").Suggest(Sentence, default)));
            _mediator.Verify(m => m.Send(It.IsAny<SuggestDataQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData("notEnabled", AssistantMessages.NotEnabled, 403)]
        [InlineData("limitReached", AssistantMessages.LimitReached, 429)]
        [InlineData("guestLimitReached", AssistantMessages.GuestLimitReached, 429)]
        public async Task Suggest_FollowsTheAssistantFeature(string reason, string message, int expected)
        {
            Assistant(on: false, reason, message);
            var result = await Controller(TestAccess.Scope(5).Object, "query-builder", "rooms-master").Suggest(Sentence, default);
            Assert.Equal(expected, Status(result));
            Assert.Equal(message, Property(result, "message"));
            Assert.Equal(reason, Property(result, "reason"));
            _mediator.Verify(m => m.Send(It.IsAny<SuggestDataQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData(DataQuerySuggestOutcome.Suggested, 200)]
        [InlineData(DataQuerySuggestOutcome.Invalid, 400)]
        [InlineData(DataQuerySuggestOutcome.Forbidden, 403)]
        [InlineData(DataQuerySuggestOutcome.LimitReached, 429)]
        [InlineData(DataQuerySuggestOutcome.Unusable, 422)]
        [InlineData(DataQuerySuggestOutcome.ProviderUnavailable, 503)]
        public async Task Suggest_NeverSendsTheRunCommand_AndUsesTheAssistantsStatusCodes(DataQuerySuggestOutcome outcome, int expected)
        {
            Assistant(on: true);
            Suggests(new DataQuerySuggestResult(outcome));
            Assert.Equal(expected, Status(await Controller(TestAccess.Scope(5).Object, "query-builder", "rooms-master").Suggest(Sentence, default)) ?? 200);
            Assert.Null(_ran);
        }

        // ----- Rate limit -----

        private static ClaimsPrincipal User(string id, bool guest = false)
        {
            var claims = new List<Claim> { new("sub", id) };
            if (guest) claims.Add(new Claim("role", "Guest"));
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        }

        [Fact]
        public async Task RateLimit_Is30AMinutePerUser_AndPerAddressForDemoGuests()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddMyAccountEmailRateLimit();
            builder.Services.AddMyDataQueryRateLimit(new ConfigurationBuilder().Build());
            await using var app = builder.Build();
            app.Use((http, next) =>
            {
                http.User = User(http.Request.Headers["X-User"].ToString(), http.Request.Headers.ContainsKey("X-Guest"));
                return next(http);
            });
            app.UseRateLimiter();
            app.MapGet("/run", () => "ok").RequireRateLimiting(DataQueryRateLimit.PolicyName);
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

            async Task<HttpStatusCode> Get(string user, string ip, bool guest = false)
            {
                var request = new HttpRequestMessage(HttpMethod.Get, "/run");
                request.Headers.Add("X-User", user);
                request.Headers.Add("X-Forwarded-For", ip);
                if (guest) request.Headers.Add("X-Guest", "1");
                return (await client.SendAsync(request)).StatusCode;
            }

            for (var i = 0; i < 30; i++)
            {
                Assert.Equal(HttpStatusCode.OK, await Get("1", "203.0.113.1"));
                Assert.Equal(HttpStatusCode.OK, await Get("9", "203.0.113.1", guest: true));
            }
            Assert.Equal(HttpStatusCode.TooManyRequests, await Get("1", "203.0.113.2"));   // another address does not help a user
            Assert.Equal(HttpStatusCode.OK, await Get("2", "203.0.113.1"));
            Assert.Equal(HttpStatusCode.TooManyRequests, await Get("9", "203.0.113.1", guest: true));
            Assert.Equal(HttpStatusCode.OK, await Get("9", "203.0.113.2", guest: true));
        }

        [Theory]
        [InlineData(nameof(DataQueriesController.Run))]
        [InlineData(nameof(DataQueriesController.Export))]
        public void RunAndExport_ShareTheRateLimit(string action) => Assert.Equal(DataQueryRateLimit.PolicyName, Assert.IsType<EnableRateLimitingAttribute>(
            Assert.Single(typeof(DataQueriesController).GetMethod(action)!
                .GetCustomAttributes(typeof(EnableRateLimitingAttribute), false))).PolicyName);
    }
}
