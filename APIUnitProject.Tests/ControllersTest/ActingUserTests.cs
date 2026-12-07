using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.Bookings.Commands;
using PropertyMaster.WebApi.API.V1;
using Xunit;

namespace APIUnitProject.Tests.ControllersTest
{
    /// <summary>
    /// Who an action is attributed to comes from the signed-in user, not from the id the browser sends.
    /// (The browser once sent a default id of 1 for everyone, so check-ins were logged against the wrong user.)
    /// </summary>
    public class ActingUserTests
    {
        private class Probe : ControllerBase { }

        private static Probe ControllerFor(params Claim[] claims)
        {
            var identity = claims.Length == 0 ? new ClaimsIdentity() : new ClaimsIdentity(claims, "Bearer");
            return new Probe
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
                }
            };
        }

        [Fact]
        public void UsesTheSignedInUser_NotTheIdTheClientSent()
            => Assert.Equal(19, ControllerFor(new Claim(ClaimTypes.NameIdentifier, "19")).ActingUserId(requestedUserId: 1));

        [Fact]
        public void UsesTheSubjectClaimToo()
            => Assert.Equal(19, ControllerFor(new Claim(JwtRegisteredClaimNames.Sub, "19")).ActingUserId(1));

        [Fact]
        public void FallsBackToTheClientsId_WhenThereIsNoIdentity()
            => Assert.Equal(7, ControllerFor().ActingUserId(7));

        [Fact]
        public void FallsBackToTheClientsId_WhenTheClaimIsNotANumber()
            => Assert.Equal(7, ControllerFor(new Claim(ClaimTypes.NameIdentifier, "System")).ActingUserId(7));

        [Fact]
        public void FallsBackToTheClientsId_WhenThereIsNoHttpContext()
            => Assert.Equal(7, new Probe().ActingUserId(7));

        [Fact]
        public async Task CheckIn_IsAttributedToTheSignedInUser()
        {
            var mediator = new Mock<IMediator>();
            CheckInBookingCommand? sent = null;
            mediator.Setup(m => m.Send(It.IsAny<CheckInBookingCommand>(), default))
                .Callback<IRequest<bool>, CancellationToken>((c, _) => sent = (CheckInBookingCommand)c)
                .ReturnsAsync(true);
            var controller = new BookingsController(mediator.Object)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "19") }, "Bearer"))
                    }
                }
            };

            await controller.CheckInBooking("DUMMY-0023", new CheckInBookingRequest { UserId = 1 });   // the browser said 1

            Assert.Equal(19, sent!.Request.UserId);
        }

        [Fact]
        public async Task Undo_IsAttributedToTheSignedInUser()
        {
            var mediator = new Mock<IMediator>();
            UndoCheckInCommand? sent = null;
            mediator.Setup(m => m.Send(It.IsAny<UndoCheckInCommand>(), default))
                .Callback<IRequest<bool>, CancellationToken>((c, _) => sent = (UndoCheckInCommand)c)
                .ReturnsAsync(true);
            var controller = new BookingsController(mediator.Object)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(JwtRegisteredClaimNames.Sub, "19") }, "Bearer"))
                    }
                }
            };

            await controller.UndoCheckIn("DUMMY-0023", new UndoRequest { UserId = 1 });

            Assert.Equal(19, sent!.UserId);
        }
    }
}
