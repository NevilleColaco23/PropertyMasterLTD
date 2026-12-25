using System.ComponentModel.DataAnnotations;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.Bookings.Queries;
using PropertyMaster.Infrastructure.Services;
using PropertyMaster.WebApi.Email;

namespace PropertyMaster.WebApi.API.V1
{
    public class EmailBookingRequest
    {
        /// <summary>Recipient. Defaults to the guest's email on file.</summary>
        [EmailAddress(ErrorMessage = "Enter a valid email address")]
        public string? To { get; set; }
    }

    /// <summary>Sends a booking's details to the guest by email.</summary>
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/Bookings")]
    [BookingWriteAccess]
    [UserPropertyOnly]
    public class BookingEmailController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly IEmailQueueService _emailQueue;

        public BookingEmailController(IMediator mediator, IEmailQueueService emailQueue)
        {
            _mediator = mediator;
            _emailQueue = emailQueue;
        }

        [HttpPost("{bookingId}/email")]
        public async Task<ActionResult> EmailBooking([FromRoute] string bookingId, [FromBody] EmailBookingRequest request)
        {
            // The guest demo is public: it must never send email to addresses typed into it
            if (User.IsDemoGuest())
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Emails aren't sent from the guest demo." });

            var booking = await _mediator.Send(new GetBookingForEditQuery(bookingId));
            if (booking == null)
                return NotFound(new { success = false, message = $"Booking '{bookingId}' not found" });

            var to = string.IsNullOrWhiteSpace(request.To) ? booking.Guest.Email : request.To.Trim();
            if (string.IsNullOrWhiteSpace(to))
                return BadRequest(new { success = false, message = "No email address on file for this guest" });

            await _emailQueue.QueueEmailAsync(to, BookingConfirmationEmail.Subject(booking), BookingConfirmationEmail.Build(booking), "booking");
            return Ok(new { success = true, message = $"Booking details emailed to {to}" });
        }
    }
}
