using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Moq;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    /// <summary>Bookings can only be read or changed for the signed-in user's own properties.</summary>
    public class UserPropertyOnlyTests
    {
        private readonly Mock<IDemoWriteTargets> _targets = new();
        private readonly UserPropertyOnlyFilter _filter;

        public UserPropertyOnlyTests()
        {
            // The user has access to properties 1 and 2
            _filter = new UserPropertyOnlyFilter(TestAccess.Scope(1, 2).Object, _targets.Object);
            _targets.Setup(t => t.PropertyOfBookingAsync("MINE-1", It.IsAny<CancellationToken>())).ReturnsAsync(2);
            _targets.Setup(t => t.PropertyOfBookingAsync("OTHER-1", It.IsAny<CancellationToken>())).ReturnsAsync(99);
            _targets.Setup(t => t.PropertyOfBookingAsync("UNKNOWN", It.IsAny<CancellationToken>())).ReturnsAsync((int?)null);
        }

        private class BodyWithProperty { public int? PropertyId { get; set; } public long GuestId { get; set; } }
        private class BodyWithoutProperty { public string? NewRoomNumber { get; set; } }

        private async Task<(bool ran, ActionExecutingContext ctx)> Run(string method, Dictionary<string, object?> args)
        {
            var http = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", "5") }, "test"))
            };
            http.Request.Method = method;
            var ctx = new ActionExecutingContext(new ActionContext(http, new RouteData(), new ActionDescriptor()),
                new List<IFilterMetadata>(), args, controller: new object());
            var ran = false;
            await _filter.OnActionExecutionAsync(ctx, () =>
            {
                ran = true;
                return Task.FromResult(new ActionExecutedContext(ctx, new List<IFilterMetadata>(), new object()));
            });
            return (ran, ctx);
        }

        [Theory]
        [InlineData("GET")]
        [InlineData("PUT")]
        [InlineData("POST")]
        public async Task BookingOfTheUsersProperty_IsAllowed(string method)
        {
            var (ran, _) = await Run(method, new() { ["bookingId"] = "MINE-1", ["request"] = new BodyWithoutProperty() });
            Assert.True(ran);
        }

        [Theory]
        [InlineData("GET", "OTHER-1")]
        [InlineData("PUT", "OTHER-1")]
        [InlineData("POST", "OTHER-1")]
        [InlineData("PUT", "UNKNOWN")]
        public async Task BookingOfAnotherProperty_OrUnknown_IsNotFound(string method, string bookingId)
        {
            var (ran, ctx) = await Run(method, new() { ["bookingId"] = bookingId, ["request"] = new BodyWithoutProperty() });

            Assert.False(ran);
            Assert.IsType<NotFoundObjectResult>(ctx.Result);
        }

        [Fact]
        public async Task Create_ForTheUsersProperty_IsAllowed()
        {
            var (ran, _) = await Run("POST", new() { ["request"] = new BodyWithProperty { PropertyId = 1, GuestId = 42 } });
            Assert.True(ran);
        }

        [Theory]
        [InlineData(99)]
        [InlineData(null)]
        public async Task Create_ForAnotherProperty_OrNoProperty_IsForbidden(int? propertyId)
        {
            var (ran, ctx) = await Run("POST", new() { ["request"] = new BodyWithProperty { PropertyId = propertyId } });

            Assert.False(ran);
            Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(ctx.Result).StatusCode);
        }

        [Fact]
        public async Task ReportRequests_WithoutBookingOrPropertyId_ArePassedThrough()
        {
            var (ran, _) = await Run("GET", new() { ["query"] = new BodyWithoutProperty() });

            Assert.True(ran);
            _targets.Verify(t => t.PropertyOfBookingAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
