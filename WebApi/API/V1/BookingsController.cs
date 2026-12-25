
using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.Bookings;
using PropertyMaster.Application.Common.Bookings;
using PropertyMaster.Application.Bookings.Commands;
using PropertyMaster.Application.Bookings.Queries;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Application.UserActivity.Attributes;

namespace PropertyMaster.WebApi.API.V1
{
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/Bookings")]
    [BookingWriteAccess]
    [DemoGuestChangesDemoPropertyOnly]
    [UserPropertyOnly]
    public class BookingsController : ControllerBase
    {
        private readonly IMediator _mediator;

        public BookingsController(IMediator mediator) => _mediator = mediator;

        /// <summary>Replaces the requested property ids with those the user may see; false when that leaves none.</summary>
        private async Task<bool> LimitToAllowedProperties(List<int> propertyIds, IUserPropertyScope scope)
        {
            var allowed = await scope.PropertyIdsAsync(User, this.ActingUserId(0), HttpContext.RequestAborted);
            var ids = PropertyScope.Narrow(allowed, propertyIds);
            propertyIds.Clear();
            propertyIds.AddRange(ids);
            return ids.Count > 0;
        }

        /// <summary>Whether the signed-in user may change bookings, so the app only offers what the API accepts.</summary>
        [HttpGet("access")]
        public async Task<IActionResult> Access([FromServices] IBookingWriteAccess access) =>
            Ok(new { canChange = await access.CanChangeAsync(this.ActingUserId(0), User.IsDemoGuest(), HttpContext.RequestAborted) });

        /// <summary>
        /// The bookings report. Only bookings of properties the user has access to (the demo property for the guest
        /// login): the PropertyIds sent by the property selector can narrow that, never widen it.
        /// </summary>
        [HttpGet("GetBookings")]
        public async Task<ActionResult<IListResponseModel<GetBookingsListDTO>>> GetBookings([FromQuery] GetBookingsListQuery query,
            [FromServices] IUserPropertyScope scope)
        {
            // An empty PropertyIds means "every property" to the query, so no accessible property must never reach it
            if (!await LimitToAllowedProperties(query.PropertyIds, scope))
                return Ok(new ListResponseModel<GetBookingsListDTO> { PageIndex = query.PageIndex, PageSize = query.PageSize, Results = new List<GetBookingsListDTO>() });
            return Ok(await _mediator.Send(query));
        }

        /// <summary>
        /// Download every booking that matches the report's filters (not just the current page) as a CSV file,
        /// with the chosen columns in the chosen order. Limited to the user's properties like the report.
        /// </summary>
        [HttpGet("ExportBookings")]
        [LogExport("Bookings")]
        public async Task<IActionResult> ExportBookings([FromQuery] ExportBookingsQuery query, [FromServices] IUserPropertyScope scope)
        {
            if (!await LimitToAllowedProperties(query.PropertyIds, scope))
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "You do not have access to any of these properties." });
            var csv = await _mediator.Send(query);
            // The byte-order mark makes Excel read accented names correctly
            var bytes = System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray();
            return File(bytes, "text/csv; charset=utf-8", $"bookings_{DateTime.UtcNow:yyyyMMdd_HHmm}.csv");
        }

        /// <summary>
        /// Create a new booking
        /// </summary>
        /// <param name="request">Booking details</param>
        /// <returns>The created booking</returns>
        [HttpPost("CreateBooking")]
        public async Task<ActionResult> CreateBooking([FromBody] CreateBookingRequest request)
        {
            try
            {
                var command = new CreateBookingCommand(
                    request.PropertyId ?? 0,
                    request.GuestId,
                    request.RoomNumber,
                    request.CheckInDate,
                    request.CheckOutDate,
                    request.NumberOfGuests,
                    request.TotalPrice,
                    request.PaymentStatusId,
                    request.BookingSourceId,
                    request.SpecialRequests,
                    request.IsConfirmed,
                    this.ActingUserId(request.UserId))
                {
                    Adults = request.Adults,
                    Children = request.Children,
                    Remarks = request.Remarks,
                    RoomPreferences = request.RoomPreferences,
                    TaxAmount = request.TaxAmount,
                    Currency = request.Currency,
                    Guest = request.Guest
                };

                var result = await _mediator.Send(command);
                return Ok(new { success = true, message = "Booking created successfully", data = result });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"BookingsController: creating the booking failed: {ex}");
                return StatusCode(500, new { success = false, message = "An error occurred while creating the booking" });
            }
        }

        /// <summary>
        /// Get a booking with its guest, for the Edit &amp; confirm screen
        /// </summary>
        [HttpGet("{bookingId}/details")]
        public async Task<ActionResult> GetBookingDetails([FromRoute] string bookingId)
        {
            var result = await _mediator.Send(new GetBookingForEditQuery(bookingId));
            return result == null
                ? NotFound(new { success = false, message = $"Booking '{bookingId}' not found" })
                : Ok(result);
        }

        /// <summary>
        /// Save the details staff add to a booking and optionally confirm it
        /// </summary>
        [HttpPut("{bookingId}/details")]
        [LogUpdate("Bookings", "Update Details", LogOnFailure = true)]
        public async Task<ActionResult> UpdateBookingDetails(
            [FromRoute] string bookingId,
            [FromBody] UpdateBookingDetailsRequest request)
        {
            try
            {
                await _mediator.Send(new UpdateBookingDetailsCommand(bookingId, request));
                return Ok(new
                {
                    success = true,
                    message = request.IsConfirmed ? "Booking confirmed" : "Booking details saved"
                });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"BookingsController: saving the booking failed: {ex}");
                return StatusCode(500, new { success = false, message = "An error occurred while saving the booking" });
            }
        }

        /// <summary>
        /// Move a booking to a different room
        /// </summary>
        /// <param name="bookingId">The booking ID to move</param>
        /// <param name="request">Request containing new room number and user ID</param>
        /// <returns>Updated booking details</returns>
        [HttpPut("{bookingId}/move-room")]
        public async Task<ActionResult> MoveBookingToRoom(
            [FromRoute] string bookingId,
            [FromBody] MoveBookingRequest request)
        {
            try
            {
                var command = new MoveBookingCommand(bookingId, request.NewRoomNumber, this.ActingUserId(request.UserId));
                var result = await _mediator.Send(command);
                return Ok(new { success = true, message = "Booking moved successfully", data = result });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"BookingsController: moving the booking failed: {ex}");
                return StatusCode(500, new { success = false, message = "An error occurred while moving the booking" });
            }
        }

        /// <summary>
        /// Update booking check-in and check-out dates
        /// </summary>
        /// <param name="bookingId">The booking ID to update</param>
        /// <param name="request">Request containing new dates and user ID</param>
        /// <returns>Updated booking details</returns>
        [HttpPut("{bookingId}/update-dates")]
        public async Task<ActionResult> UpdateBookingDates(
            [FromRoute] string bookingId,
            [FromBody] UpdateBookingDatesRequest request)
        {
            try
            {
                var command = new UpdateBookingDatesCommand(
                    bookingId, 
                    request.NewCheckInDate, 
                    request.NewCheckOutDate, 
                    this.ActingUserId(request.UserId),
                    request.Reason
                );
                var result = await _mediator.Send(command);
                return Ok(new { success = true, message = "Booking dates updated successfully", data = result });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"BookingsController: updating booking dates failed: {ex}");
                return StatusCode(500, new { success = false, message = "An error occurred while updating booking dates" });
            }
        }

        /// <summary>
        /// Check a guest in: saves their details and ID, confirms the booking, records any payment, sets status "checkedin".
        /// </summary>
        [HttpPut("{bookingId}/checkin")]
        [LogUpdate("Bookings", "CheckIn", LogOnFailure = true)]
        public async Task<ActionResult> CheckInBooking(
            [FromRoute] string bookingId,
            [FromBody] CheckInBookingRequest request)
        {
            try
            {
                request.UserId = this.ActingUserId(request.UserId);
                await _mediator.Send(new CheckInBookingCommand(bookingId, request));
                return Ok(new { success = true, message = "Guest checked in" });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        /// <summary>
        /// Check a guest out: records any payment, sets status "checkedout", and shortens the stay if they leave early.
        /// </summary>
        [HttpPut("{bookingId}/checkout")]
        [LogUpdate("Bookings", "CheckOut", LogOnFailure = true)]
        public async Task<ActionResult> CheckOutBooking(
            [FromRoute] string bookingId,
            [FromBody] CheckOutBookingRequest request)
        {
            try
            {
                request.UserId = this.ActingUserId(request.UserId);
                await _mediator.Send(new CheckOutBookingCommand(bookingId, request));
                return Ok(new { success = true, message = "Guest checked out" });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        /// <summary>
        /// Reprice the room bill: a new nightly rate (x nights), a discount, or a new total, with a reason. The payment
        /// status follows (a higher price on a Paid booking leaves the difference owed) and the change goes in the history.
        /// </summary>
        [HttpPut("{bookingId}/reprice")]
        [LogUpdate("Bookings", "Reprice", LogOnFailure = true)]
        public async Task<ActionResult> RepriceBooking([FromRoute] string bookingId, [FromBody] RepriceBookingRequest request)
        {
            try
            {
                request.UserId = this.ActingUserId(request.UserId);
                var result = await _mediator.Send(new RepriceBookingCommand(bookingId, request));
                return Ok(new { success = true, message = "Booking repriced", result.TotalPrice, result.AmountPaid, result.BalanceDue, result.Overpaid });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        /// <summary>Undo a check-in (a mistake): the booking goes back to confirmed.</summary>
        [HttpPut("{bookingId}/undo-checkin")]
        [LogUpdate("Bookings", "UndoCheckIn", LogOnFailure = true)]
        public async Task<ActionResult> UndoCheckIn([FromRoute] string bookingId, [FromBody] UndoRequest request)
        {
            try
            {
                await _mediator.Send(new UndoCheckInCommand(bookingId, this.ActingUserId(request.UserId)));
                return Ok(new { success = true, message = "Check-in undone" });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        /// <summary>Undo a check-out (a mistake): the guest is back in the house, and an early check-out's stay is restored when the room is free.</summary>
        [HttpPut("{bookingId}/undo-checkout")]
        [LogUpdate("Bookings", "UndoCheckOut", LogOnFailure = true)]
        public async Task<ActionResult> UndoCheckOut([FromRoute] string bookingId, [FromBody] UndoRequest request)
        {
            try
            {
                var result = await _mediator.Send(new UndoCheckOutCommand(bookingId, this.ActingUserId(request.UserId)));
                return Ok(new { success = true, message = "Check-out undone", stayRestored = result.StayRestored, warning = result.Warning });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        /// <summary>
        /// Cancel a booking
        /// </summary>
        /// <param name="bookingId">The booking ID to cancel</param>
        /// <param name="request">Request containing user ID and optional cancellation reason</param>
        /// <returns>Cancelled booking details</returns>
        [HttpPut("{bookingId}/cancel")]
        public async Task<ActionResult> CancelBooking(
            [FromRoute] string bookingId,
            [FromBody] CancelBookingRequest request)
        {
            try
            {
                var command = new CancelBookingCommand(bookingId, this.ActingUserId(request.UserId), request.CancellationReason);
                var result = await _mediator.Send(command);
                return Ok(new { success = true, message = "Booking cancelled successfully", data = result });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"BookingsController: cancelling the booking failed: {ex}");
                return StatusCode(500, new { success = false, message = "An error occurred while cancelling the booking" });
            }
        }
    }
}

