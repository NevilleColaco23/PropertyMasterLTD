using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Moq;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    public class DemoGuestChangesDemoPropertyOnlyTests
    {
        private const int Demo = -1;
        private readonly Mock<IDemoWriteTargets> _targets = new();
        private readonly DemoGuestChangesDemoPropertyOnlyFilter _filter;

        public DemoGuestChangesDemoPropertyOnlyTests()
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["GuestSettings:DemoPropertyId"] = Demo.ToString() })
                .Build();
            _filter = new DemoGuestChangesDemoPropertyOnlyFilter(_targets.Object, configuration);
        }

        private class BodyWithProperty { public int? PropertyId { get; set; } public long GuestId { get; set; } }

        private static ActionExecutingContext Context(bool demoGuest, string method, Dictionary<string, object?> args)
        {
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, "5") };
            if (demoGuest) claims.Add(new Claim("role", "Guest"));
            var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) };
            http.Request.Method = method;
            var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
            return new ActionExecutingContext(action, new List<IFilterMetadata>(), args, controller: new object());
        }

        // Runs the filter; returns whether the action ran, and the context (for its Result)
        private async Task<(bool ran, ActionExecutingContext ctx)> Run(bool demoGuest, string method, Dictionary<string, object?> args)
        {
            var ctx = Context(demoGuest, method, args);
            var ran = false;
            await _filter.OnActionExecutionAsync(ctx, () =>
            {
                ran = true;
                return Task.FromResult(new ActionExecutedContext(ctx, new List<IFilterMetadata>(), new object()));
            });
            return (ran, ctx);
        }

        private static void AssertForbidden(ActionExecutingContext ctx, string message)
        {
            var result = Assert.IsType<ObjectResult>(ctx.Result);
            Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
            Assert.Contains(message, result.Value!.ToString());
        }

        [Fact]
        public async Task Staff_AreNeverChecked()
        {
            var (ran, _) = await Run(false, "POST", new() { ["request"] = new BodyWithProperty { PropertyId = 7 } });

            Assert.True(ran);
            _targets.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task DemoGuest_CanRead()
        {
            var (ran, _) = await Run(true, "GET", new() { ["bookingId"] = "REAL-1" });

            Assert.True(ran);
            _targets.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task DemoGuest_CanCreateOnTheDemoProperty_ForADemoGuest()
        {
            _targets.Setup(t => t.GuestBelongsToPropertyAsync(42, Demo, It.IsAny<CancellationToken>())).ReturnsAsync(true);

            var (ran, _) = await Run(true, "POST", new() { ["request"] = new BodyWithProperty { PropertyId = Demo, GuestId = 42 } });

            Assert.True(ran);
        }

        [Fact]
        public async Task DemoGuest_CannotCreateOnAnotherProperty()
        {
            var (ran, ctx) = await Run(true, "POST", new() { ["request"] = new BodyWithProperty { PropertyId = 7 } });

            Assert.False(ran);
            AssertForbidden(ctx, DemoGuestChangesDemoPropertyOnlyFilter.OtherPropertyMessage);
        }

        [Fact]
        public async Task DemoGuest_CannotCreateWithoutAProperty()
        {
            var (ran, ctx) = await Run(true, "POST", new() { ["request"] = new BodyWithProperty { PropertyId = null } });

            Assert.False(ran);
            AssertForbidden(ctx, DemoGuestChangesDemoPropertyOnlyFilter.OtherPropertyMessage);
        }

        [Fact]
        public async Task DemoGuest_CannotAttachARealGuestToADemoBooking()
        {
            _targets.Setup(t => t.GuestBelongsToPropertyAsync(42, Demo, It.IsAny<CancellationToken>())).ReturnsAsync(false);

            var (ran, ctx) = await Run(true, "POST", new() { ["request"] = new BodyWithProperty { PropertyId = Demo, GuestId = 42 } });

            Assert.False(ran);
            AssertForbidden(ctx, DemoGuestChangesDemoPropertyOnlyFilter.OtherGuestMessage);
        }

        [Theory]
        [InlineData(Demo, true)]
        [InlineData(7, false)]
        public async Task DemoGuest_ChangingABooking_DependsOnTheBookingsProperty(int bookingProperty, bool allowed)
        {
            _targets.Setup(t => t.PropertyOfBookingAsync("B-1", It.IsAny<CancellationToken>())).ReturnsAsync(bookingProperty);

            var (ran, ctx) = await Run(true, "PUT", new() { ["bookingId"] = "B-1", ["request"] = new object() });

            Assert.Equal(allowed, ran);
            if (!allowed) AssertForbidden(ctx, DemoGuestChangesDemoPropertyOnlyFilter.OtherPropertyMessage);
        }

        [Fact]
        public async Task DemoGuest_CannotChangeABookingThatDoesNotExist()
        {
            _targets.Setup(t => t.PropertyOfBookingAsync("NOPE", It.IsAny<CancellationToken>())).ReturnsAsync((int?)null);

            var (ran, _) = await Run(true, "PUT", new() { ["bookingId"] = "NOPE" });

            Assert.False(ran);
        }

        [Theory]
        [InlineData(Demo, true)]
        [InlineData(7, false)]
        public async Task DemoGuest_RemovingARoomBlock_DependsOnTheBlocksProperty(int blockProperty, bool allowed)
        {
            _targets.Setup(t => t.PropertyOfRoomBlockAsync("BL-1", It.IsAny<CancellationToken>())).ReturnsAsync(blockProperty);

            var (ran, _) = await Run(true, "PUT", new() { ["blockId"] = "BL-1" });

            Assert.Equal(allowed, ran);
        }
    }
}
