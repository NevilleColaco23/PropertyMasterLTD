using System.Net;
using System.Reflection;
using Messaging.Shared;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using PropertyMaster.Application.DataQueries;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.UserActivity.Attributes;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.UserActivity;
using PropertyMaster.Infrastructure.Filters;
using PropertyMaster.Infrastructure.Services;
using PropertyMaster.WebApi.API.V1;
using AccountController = PropertyMaster.Infrastructure.API.V1.AccountController;

namespace APIUnitProject.Tests.ControllersTest
{
    /// <summary>
    /// What the activity log records: changes, logins, exports and guest document views, but not ordinary list,
    /// detail, dashboard or report reads, and booking create/move/date change/cancel only once (in their handlers).
    /// </summary>
    public class ActivityLoggingScopeTests
    {
        private static readonly IEnumerable<MethodInfo> Actions = typeof(BookingsController).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly));

        private static ActivityLogAttribute? LogAttribute(Type controller, string action) =>
            controller.GetMethod(action)!.GetCustomAttribute<ActivityLogAttribute>(inherit: true);

        // ---------- which endpoints carry an attribute ----------

        [Fact]
        public void NoListOrViewEndpointIsLogged_ExceptGuestDocuments()
        {
            var logged = Actions
                .Where(m => m.GetCustomAttribute<LogListAttribute>() != null || m.GetCustomAttribute<LogViewAttribute>() != null)
                .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
                .ToList();

            Assert.Equal(new[] { $"{nameof(GuestMasterController)}.{nameof(GuestMasterController.Document)}" }, logged);
        }

        [Fact]
        public void NoGetEndpointIsLogged_ExceptExportsAndGuestDocuments()
        {
            var logged = Actions
                .Where(m => m.GetCustomAttribute<HttpGetAttribute>() != null && m.GetCustomAttribute<ActivityLogAttribute>(inherit: true) != null)
                .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
                .OrderBy(n => n)
                .ToList();

            Assert.Equal(new[]
            {
                $"{nameof(BookingsController)}.{nameof(BookingsController.ExportBookings)}",
                $"{nameof(GuestMasterController)}.{nameof(GuestMasterController.Document)}"
            }, logged);
        }

        [Theory]
        [InlineData(nameof(BookingsController.CreateBooking))]
        [InlineData(nameof(BookingsController.MoveBookingToRoom))]
        [InlineData(nameof(BookingsController.UpdateBookingDates))]
        [InlineData(nameof(BookingsController.CancelBooking))]
        public void BookingActionsLoggedByTheirHandler_HaveNoFilterAttribute(string action)
        {
            Assert.Null(LogAttribute(typeof(BookingsController), action));
        }

        [Fact]
        public void ExportsGuestDocumentsAndLoginsAreStillLogged()
        {
            Assert.IsType<LogExportAttribute>(LogAttribute(typeof(BookingsController), nameof(BookingsController.ExportBookings)));
            Assert.Equal("Guest Document", Assert.IsType<LogViewAttribute>(LogAttribute(typeof(GuestMasterController), nameof(GuestMasterController.Document))).EntityType);
            Assert.NotNull(LogAttribute(typeof(AccountController), nameof(AccountController.Login)));
            Assert.NotNull(LogAttribute(typeof(AccountController), nameof(AccountController.ExternalLogin)));
            Assert.NotNull(LogAttribute(typeof(AccountController), nameof(AccountController.GuestLogin)));
        }

        [Theory]
        [InlineData(nameof(DataQueriesController.Run))]
        [InlineData(nameof(DataQueriesController.ListSaved))]
        [InlineData(nameof(DataQueriesController.CreateSaved))]
        [InlineData(nameof(DataQueriesController.UpdateSaved))]
        [InlineData(nameof(DataQueriesController.DeleteSaved))]
        public void QueriesAndSavedQueries_AreNotLogged(string action) => Assert.Null(LogAttribute(typeof(DataQueriesController), action));

        [Fact]
        public async Task QueryExport_LogsTheDataSetAndTheNumberOfRows_ButNoCondition()
        {
            var condition = new DataQueryCondition { Field = "room", Comparison = "is", Values = new() { System.Text.Json.JsonSerializer.SerializeToElement("Ann Lee") } };
            await RunFilter(typeof(DataQueriesController), nameof(DataQueriesController.Export), new FileContentResult(Array.Empty<byte>(), "text/csv"),
                details => details.Describe("exported", "export", "Bookings", "", "Bookings from the Query Builder (1,234 rows)"),
                arguments: new() { ["request"] = new DataQueryRequest { DataSet = "bookings", Columns = new() { "room" }, Conditions = new() { condition } } });

            var log = Assert.Single(_written);
            Assert.Contains("exported Bookings from the Query Builder (1,234 rows)", log.DisplayMessage);
            Assert.Equal("Exported bookings", log.Action);
            var everything = System.Text.Json.JsonSerializer.Serialize(log);
            Assert.DoesNotContain("Ann Lee", everything);
            Assert.DoesNotContain("room", everything, StringComparison.OrdinalIgnoreCase);
        }

        // ---------- what the filter actually writes ----------

        private readonly List<UserActivityLog> _written = new();

        private async Task RunFilter(Type controller, string action, IActionResult result,
            Action<ActivityDetails>? handlerDescribes = null, string? propertyName = null, Action<HttpContext>? request = null,
            Dictionary<string, object?>? arguments = null)
        {
            var writer = new Mock<IActivityLogWriter>();
            writer.Setup(w => w.WriteAsync(It.IsAny<UserActivityLog>(), It.IsAny<CancellationToken>()))
                .Callback<UserActivityLog, CancellationToken>((log, _) => _written.Add(log))
                .Returns(Task.CompletedTask);

            var properties = new Mock<IPropertyRepository>();
            if (propertyName != null)
                properties.Setup(p => p.GetByIdAsync(12)).ReturnsAsync(new PropertyMaster.Domain.Property.Property(propertyName, true));

            var filter = new ActivityLoggingActionFilter(
                new UserActivityService(writer.Object),
                new ActivityDisplayMessageBuilder(properties.Object));   // every record goes through the writer

            var method = controller.GetMethod(action)!;
            var http = new DefaultHttpContext();
            http.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.5");
            http.Request.Headers["X-Selected-Property"] = "12";
            request?.Invoke(http);
            var details = new ActivityDetails();   // what the request's handler fills in (one per request)
            http.RequestServices = new ServiceCollection().AddSingleton(details).BuildServiceProvider();
            var descriptor = new ControllerActionDescriptor
            {
                MethodInfo = method,
                ControllerTypeInfo = controller.GetTypeInfo(),
                ActionName = action,
                ControllerName = controller.Name.Replace("Controller", ""),
                RouteValues = new Dictionary<string, string?> { ["controller"] = controller.Name.Replace("Controller", ""), ["action"] = action },
                EndpointMetadata = method.GetCustomAttributes(inherit: true).ToList()
            };
            var actionContext = new ActionContext(http, new RouteData(), descriptor);
            var filters = new List<IFilterMetadata>();
            var executing = new ActionExecutingContext(actionContext, filters, arguments ?? new Dictionary<string, object?>(), controller: new object());

            await filter.OnActionExecutionAsync(executing, () =>
            {
                handlerDescribes?.Invoke(details);   // the action runs here, as the handler would
                return Task.FromResult(new ActionExecutedContext(actionContext, filters, new object()) { Result = result });
            });
        }

        [Fact]
        public async Task Filter_BookingUpdate_NamesTheBookingAndRecordsTheChanges()
        {
            await RunFilter(typeof(BookingsController), nameof(BookingsController.CheckInBooking), new OkObjectResult(new { }),
                d =>
                {
                    d.Describe("checked in", "check in", "Booking", "K7Q2M9XP4A", "booking K7Q2M9XP4A (John Smith, Room 101)");
                    d.Changes = "Status: confirmed → checkedin; Price: (none) → 3000";
                },
                propertyName: "The Grand Meredian");

            var log = Assert.Single(_written);
            Assert.EndsWith("checked in booking K7Q2M9XP4A (John Smith, Room 101) in The Grand Meredian", log.DisplayMessage);
            Assert.Equal("Checked in booking K7Q2M9XP4A", log.Action);
            Assert.Equal("Booking", log.EntityType);
            Assert.Equal("Status: confirmed → checkedin; Price: (none) → 3000", log.Metadata![ActivityDetails.ChangesKey]);
            Assert.Equal("K7Q2M9XP4A", log.Metadata[ActivityDetails.EntityRefKey]);
            Assert.Equal(12, log.PropertyId);
            Assert.True(log.IsSuccess);
        }

        [Theory]
        [InlineData(nameof(BookingsController.UpdateBookingDetails))]
        [InlineData(nameof(BookingsController.CheckInBooking))]
        [InlineData(nameof(BookingsController.CheckOutBooking))]
        [InlineData(nameof(BookingsController.RepriceBooking))]
        [InlineData(nameof(BookingsController.UndoCheckIn))]
        [InlineData(nameof(BookingsController.UndoCheckOut))]
        public void BookingEdits_LogTheirFailuresToo(string action)
            => Assert.True(LogAttribute(typeof(BookingsController), action)?.LogOnFailure, $"{action} should log failed attempts");

        [Fact]
        public async Task Filter_FailedBookingEdit_WritesOneFailedRecord_WithTheReason_AndNoChanges()
        {
            await RunFilter(typeof(BookingsController), nameof(BookingsController.CheckInBooking),
                new BadRequestObjectResult(new { success = false, message = "Guest name is required" }),
                d =>
                {
                    d.Describe("checked in", "check in", "Booking", "K7Q2M9XP4A", "booking K7Q2M9XP4A (John Smith, Room 101)");
                    d.Changes = "Status: confirmed → checkedin";   // worked out, but never saved
                });

            var log = Assert.Single(_written);
            Assert.False(log.IsSuccess);
            Assert.Contains(" tried to check in booking K7Q2M9XP4A (John Smith, Room 101) in Property #12", log.DisplayMessage);
            Assert.Equal("Guest name is required", log.ErrorMessage);
            Assert.False(log.Metadata!.ContainsKey(ActivityDetails.ChangesKey));
            Assert.Equal("K7Q2M9XP4A", log.Metadata[ActivityDetails.EntityRefKey]);
        }

        [Fact]
        public void ErrorText_TakesTheMessageOutOfTheResponse()
        {
            Assert.Equal("Guest name is required", ActivityLoggingActionFilter.ErrorText(new { success = false, message = "Guest name is required" }));
            Assert.Equal("Not allowed", ActivityLoggingActionFilter.ErrorText("Not allowed"));
            Assert.Equal("Bad dates", ActivityLoggingActionFilter.ErrorText(new ProblemDetails { Title = "Invalid", Detail = "Bad dates" }));
            Assert.Null(ActivityLoggingActionFilter.ErrorText(null));
        }

        [Fact]
        public async Task Filter_ActionThatDoesNotDescribeItself_KeepsTheGenericMessage_WithOneIn()
        {
            await RunFilter(typeof(BookingsController), nameof(BookingsController.CheckInBooking), new OkObjectResult(new { }),
                propertyName: "The Grand Meredian");

            var log = Assert.Single(_written);
            Assert.EndsWith(" in The Grand Meredian", log.DisplayMessage);
            Assert.DoesNotContain("in in", log.DisplayMessage);
            Assert.False(log.Metadata!.ContainsKey(ActivityDetails.ChangesKey));
        }

        [Fact]
        public async Task Filter_ListEndpoint_WritesNothing()
        {
            await RunFilter(typeof(BookingsController), nameof(BookingsController.GetBookings), new OkObjectResult(new { }));
            Assert.Empty(_written);
        }

        [Fact]
        public async Task Filter_GuestDocumentView_WritesOneRecord()
        {
            await RunFilter(typeof(GuestMasterController), nameof(GuestMasterController.Document), new FileContentResult(new byte[] { 1 }, "image/png"));

            var log = Assert.Single(_written);
            Assert.Equal(ActivityType.View, log.ActivityType);
            Assert.Equal("Guest Document", log.EntityType);
            Assert.Equal(12, log.PropertyId);
            Assert.Equal("203.0.113.5", log.IPAddress);
            Assert.True(log.IsSuccess);
        }

        [Fact]
        public async Task Filter_BookingsExport_WritesOneRecord()
        {
            await RunFilter(typeof(BookingsController), nameof(BookingsController.ExportBookings), new FileContentResult(new byte[] { 1 }, "text/csv"));

            var log = Assert.Single(_written);
            Assert.Equal(ActivityType.Export, log.ActivityType);
            Assert.Equal("Bookings", log.EntityType);
            Assert.Equal(12, log.PropertyId);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Filter_TheClientsMessage_IsNeverTheDisplayMessage(bool described)
        {
            await RunFilter(typeof(BookingsController), nameof(BookingsController.CheckInBooking), new OkObjectResult(new { }),
                d => { if (described) d.Describe("checked in", "check in", "Booking", "K7", "booking K7"); },
                request: http => http.Request.Headers["X-Activity-Message"] = "the admin deleted everything");

            var log = Assert.Single(_written);
            Assert.False(string.IsNullOrWhiteSpace(log.DisplayMessage));
            Assert.DoesNotContain("deleted everything", log.DisplayMessage);
            if (described) Assert.Contains("checked in booking K7", log.DisplayMessage);
            Assert.Equal("Server", log.Origin);
        }

        [Fact]
        public async Task Filter_StoresTheRealClientIp()
        {
            await RunFilter(typeof(BookingsController), nameof(BookingsController.CheckInBooking), new OkObjectResult(new { }),
                request: http => http.Request.Headers["X-Forwarded-For"] = "10.9.9.9, 198.51.100.7:4321");

            Assert.Equal("198.51.100.7", Assert.Single(_written).IPAddress);
        }

        [Fact]
        public async Task Filter_EmailConfirmation_DoesNotStoreTheToken()
        {
            await RunFilter(typeof(AccountController), nameof(AccountController.ConfirmEmail), new OkObjectResult(new { success = true }),
                request: http => http.Request.QueryString = new QueryString("?userId=7&Token=secret-value"),
                arguments: new() { ["userId"] = 7, ["token"] = "secret-value" });

            var metadata = Assert.Single(_written).Metadata!;
            Assert.Equal("7", metadata["query_userId"]);
            Assert.DoesNotContain(metadata, m => m.Key.Contains("token", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(metadata, m => m.Value?.ToString()?.Contains("secret-value") == true);
        }

        // ---------- the writer ----------

        private static (ActivityLogWriter writer, Mock<IUserActivityRepository> repository, DefaultHttpContext http) Writer()
        {
            var repository = new Mock<IUserActivityRepository>();
            var http = new DefaultHttpContext();
            http.Connection.RemoteIpAddress = IPAddress.Parse("198.51.100.9");
            http.Request.Headers["User-Agent"] = "test-agent";
            http.Request.Headers["X-Selected-Property"] = "4";
            var accessor = new HttpContextAccessor { HttpContext = http };
            var publisher = new Mock<IServiceBusPublisher>();   // not configured: the writer saves directly
            return (new ActivityLogWriter(repository.Object, accessor, publisher.Object, Options.Create(new ServiceBusOptions()),
                NullLogger<ActivityLogWriter>.Instance), repository, http);
        }

        [Fact]
        public async Task Writer_FillsRequestDetailsTheCallerLeftEmpty()
        {
            var (writer, repository, _) = Writer();
            var log = new UserActivityLog { Action = "Moved booking", DisplayMessage = "jane moved booking" };

            await writer.WriteAsync(log);

            repository.Verify(r => r.LogActivityAsync(log), Times.Once);
            Assert.Equal("198.51.100.9", log.IPAddress);
            Assert.Equal("test-agent", log.UserAgent);
            Assert.Equal(4, log.PropertyId);
            Assert.Equal("Server", log.Origin);
            Assert.NotEqual(default, log.Timestamp);
        }

        [Fact]
        public async Task Writer_KeepsWhatTheCallerSet()
        {
            var (writer, _, http) = Writer();
            http.Request.Headers["X-Activity-Message"] = "Moved the Smith booking";
            var log = new UserActivityLog { Action = "Moved booking", DisplayMessage = "jane moved booking", PropertyId = 12, IPAddress = "10.0.0.1" };

            await writer.WriteAsync(log);

            Assert.Equal(12, log.PropertyId);
            Assert.Equal("10.0.0.1", log.IPAddress);
            Assert.Equal("jane moved booking", log.DisplayMessage);
            Assert.Equal("Moved the Smith booking", log.Metadata!["ClientDisplayMessage"]);
        }

        [Fact]
        public async Task Writer_KeepsAtMost200CharactersOfTheClientsMessage_AndOnlyAsMetadata()
        {
            var (writer, _, http) = Writer();
            http.Request.Headers["X-Activity-Message"] = new string('x', 500);
            var log = new UserActivityLog { Action = "Moved booking" }; // even with no message of its own

            await writer.WriteAsync(log);

            Assert.Equal(new string('x', 200), log.Metadata!["ClientDisplayMessage"]);
            Assert.True(string.IsNullOrEmpty(log.DisplayMessage));
            Assert.Equal("Server", log.Origin);
        }

        [Fact]
        public async Task Writer_StoresTheRealClientIp()
        {
            var (writer, _, http) = Writer();
            http.Request.Headers["X-Forwarded-For"] = "10.9.9.9, 203.0.113.77:50123";
            var log = new UserActivityLog { Action = "Moved booking" };

            await writer.WriteAsync(log);

            Assert.Equal("203.0.113.77", log.IPAddress);
        }

        [Fact]
        public async Task Writer_RepositoryFailure_DoesNotThrow()
        {
            var (writer, repository, _) = Writer();
            repository.Setup(r => r.LogActivityAsync(It.IsAny<UserActivityLog>())).ThrowsAsync(new TimeoutException("database unreachable"));

            var ex = await Record.ExceptionAsync(() => writer.WriteAsync(new UserActivityLog { Action = "x" }));

            Assert.Null(ex);
        }
    }
}
