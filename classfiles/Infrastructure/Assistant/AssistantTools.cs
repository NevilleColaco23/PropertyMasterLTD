using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using MediatR;
using Microsoft.SemanticKernel;
using PropertyMaster.Application.Assistant;
using PropertyMaster.Application.Bookings;
using PropertyMaster.Application.Bookings.Commands;
using PropertyMaster.Application.Common.Bookings;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Guests;
using PropertyMaster.Application.Property.GetProperty;

namespace PropertyMaster.Infrastructure.Assistant;

/// <summary>
/// What the assistant can do. Every tool goes through the same MediatR queries and commands the controllers use, as
/// the signed-in user, limited to the properties that user may work with (the demo property for the demo guest), so the
/// assistant can never see or change more than the user could themselves. Changing a booking needs the same write access
/// as in the booking screens (<see cref="IBookingWriteAccess"/>), when it is prepared and again when it is confirmed.
///
/// Changes (create / cancel a booking) are two steps: a Prepare… tool only describes the change and stores it; it runs
/// when <see cref="ConfirmPendingAction"/> is called in a LATER request that carries the user's explicit confirmation
/// (see <see cref="AssistantActionGate"/>). Tools return JSON text; failures are returned as {"error": "..."} so the model can explain them.
/// </summary>
public class AssistantTools
{
    /// <summary>Master-data ids the Angular booking screen also uses: payment "Pending", source "Phone".</summary>
    public const long PendingPaymentStatusId = 50000000000000012;
    public const long PhoneBookingSourceId = 50000000000000003;
    public const int MaxStayNights = 60;
    public const int MaxRows = 15;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly IMediator _mediator;
    private readonly IAssistantCallerContext _caller;
    private readonly IAssistantPendingActions _pending;
    private readonly AssistantTurnContext _turn;
    private readonly IGuestMasterAccess _guestAccess;
    private readonly IBookingWriteAccess _bookingAccess;
    private readonly TimeProvider _clock;

    public AssistantTools(IMediator mediator, IAssistantCallerContext caller, IAssistantPendingActions pending,
        AssistantTurnContext turn, IGuestMasterAccess guestAccess, IBookingWriteAccess bookingAccess, TimeProvider clock)
    {
        _mediator = mediator;
        _caller = caller;
        _pending = pending;
        _turn = turn;
        _guestAccess = guestAccess;
        _bookingAccess = bookingAccess;
        _clock = clock;
    }

    private int UserId => _caller.Caller.UserId;

    // ----- Read tools -----

    [KernelFunction, Description("Finds the properties (hotels) the current user has access to. Optionally filter by part of the name or code.")]
    public async Task<string> SearchProperties([Description("Part of the property name or code; empty lists all")] string? text = null, CancellationToken ct = default)
    {
        var allowed = await _caller.AllowedPropertyIdsAsync(ct);
        var all = await _mediator.Send(new GetUserAccessiblePropertiesQuery { PageSize = 100 }, ct);
        var rows = all.Results
            .Where(p => !p.IsDeleted && allowed.Contains(p.Id))
            .Where(p => string.IsNullOrWhiteSpace(text)
                        || (p.Name ?? "").Contains(text.Trim(), StringComparison.OrdinalIgnoreCase)
                        || (p.PropertyCode ?? "").Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))
            .Take(MaxRows)
            .Select(p => new { propertyId = p.Id, name = p.Name, code = p.PropertyCode })
            .ToList();
        return Ok(new { count = rows.Count, properties = rows });
    }

    [KernelFunction, Description("Lists the rooms of one property that are free for a stay (not booked and not blocked), with their price per night.")]
    public async Task<string> CheckRoomAvailability(
        [Description("The property id from SearchProperties")] int propertyId,
        [Description("Check-in date, yyyy-MM-dd")] string checkIn,
        [Description("Check-out date, yyyy-MM-dd (the morning the guest leaves)")] string checkOut,
        CancellationToken ct = default)
    {
        if (await RefusePropertyAsync(propertyId, ct) is { } refused) return refused;
        if (!TryStay(checkIn, checkOut, out var from, out var to, out var problem)) return Error(problem);

        var rooms = await _mediator.Send(new GetRoomAvailabilityQuery(propertyId, from, to), ct);
        return Ok(new
        {
            propertyId, checkIn = Date(from), checkOut = Date(to), nights = (to - from).Days, availableCount = rooms.Count,
            rooms = rooms.Take(MaxRows).Select(r => new { roomNumber = r.RoomCode, r.RoomName, r.RoomType, r.Capacity, r.PricePerNight })
        });
    }

    [KernelFunction, Description("Lists bookings of the properties the current user has access to (the same bookings as the Bookings report), 15 per page. The result says how many there are in total and whether there is another page.")]
    public async Task<string> GetMyBookings(
        [Description("Only bookings checking in on or after this date, yyyy-MM-dd (optional)")] string? fromDate = null,
        [Description("Only bookings checking in on or before this date, yyyy-MM-dd (optional)")] string? toDate = null,
        [Description("Only this property (optional)")] int? propertyId = null,
        [Description("Page number, starting at 1 (15 bookings per page)")] int page = 1,
        CancellationToken ct = default)
    {
        var allowed = await _caller.AllowedPropertyIdsAsync(ct);
        var ids = propertyId is int one ? allowed.Where(a => a == one).ToList() : allowed.ToList();
        if (ids.Count == 0) return Ok(new { count = 0, bookings = Array.Empty<object>(), note = "No accessible property." });

        DateTime? start = null, end = null;
        if (!string.IsNullOrWhiteSpace(fromDate))
        {
            if (!TryDate(fromDate, out var s)) return Error("fromDate must be yyyy-MM-dd.");
            start = s;
        }
        if (!string.IsNullOrWhiteSpace(toDate))
        {
            if (!TryDate(toDate, out var e)) return Error("toDate must be yyyy-MM-dd.");
            end = e;
        }

        var result = await _mediator.Send(new GetBookingsListQuery
        {
            PropertyIds = ids, StartDate = start, EndDate = end, PageIndex = Math.Max(1, page), PageSize = MaxRows
        }, ct);

        var rows = result.Results.Select(b => Describe(b)).ToList();
        var total = Math.Max(result.RowCount, rows.Count);
        return Ok(new { count = rows.Count, totalCount = total, page = Math.Max(1, page), hasMore = Math.Max(1, page) * MaxRows < total, bookings = rows });
    }

    [KernelFunction, Description("Finds existing guests of one property by name, email or phone. Use it before booking, to get the guest id.")]
    public async Task<string> FindGuests(
        [Description("The property id")] int propertyId,
        [Description("Part of the guest's name, email or phone (at least 2 characters)")] string text,
        CancellationToken ct = default)
    {
        if (await RefusePropertyAsync(propertyId, ct) is { } refused) return refused;
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length < 2) return Error("Give at least 2 characters to search for.");

        var access = await GuestAccessForAsync(propertyId, ct);
        if (!access.CanView) return Error("You do not have access to guests of this property.");

        var guests = await _mediator.Send(new GetGuestsQuery(access, text.Trim(), null, 1, 10), ct);
        return Ok(new
        {
            count = guests.Items.Count,
            guests = guests.Items.Select(g => new { guestId = g.GuestId, name = $"{g.FirstName} {g.LastName}".Trim(), email = g.Email, phone = g.PhoneNumber })
        });
    }

    // ----- Write tools: they only describe the change and store it for confirmation -----

    [KernelFunction, Description(
        "Prepares a booking. It does NOT create anything: it returns a summary that you must show the user and ask them to confirm. " +
        "Use guestId from FindGuests for an existing guest; for a new guest leave guestId 0 and give the first name.")]
    public async Task<string> PrepareCreateBooking(
        [Description("The property id")] int propertyId,
        [Description("Room number from CheckRoomAvailability")] string roomNumber,
        [Description("Check-in date, yyyy-MM-dd")] string checkIn,
        [Description("Check-out date, yyyy-MM-dd")] string checkOut,
        [Description("Number of guests, 1 to 20")] int numberOfGuests,
        [Description("Existing guest id from FindGuests, or 0 for a new guest")] long guestId = 0,
        [Description("New guest only: first name")] string? newGuestFirstName = null,
        [Description("New guest only: last name")] string? newGuestLastName = null,
        [Description("New guest only: phone number")] string? newGuestPhone = null,
        [Description("New guest only: set true ONLY after the user has said this is a different person from the possible matches that were listed")] bool confirmNewGuest = false,
        CancellationToken ct = default)
    {
        if (await RefuseChangeAsync(ct) is { } readOnly) return readOnly;
        if (await RefusePropertyAsync(propertyId, ct) is { } refused) return refused;
        if (!TryStay(checkIn, checkOut, out var from, out var to, out var problem)) return Error(problem);
        if (from.Date < _clock.GetUtcNow().UtcDateTime.Date) return Error("The check-in date is in the past.");
        if (numberOfGuests is < 1 or > 20) return Error("The number of guests must be from 1 to 20.");
        if (string.IsNullOrWhiteSpace(roomNumber)) return Error("A room number is required.");

        var free = await _mediator.Send(new GetRoomAvailabilityQuery(propertyId, from, to), ct);
        var room = free.FirstOrDefault(r => string.Equals(r.RoomCode, roomNumber.Trim(), StringComparison.OrdinalIgnoreCase));
        if (room == null) return Error($"Room {roomNumber} is not available for those dates. Check availability again.");
        if (room.Capacity is int capacity && numberOfGuests > capacity) return Error($"Room {room.RoomCode} sleeps at most {capacity} guests.");

        var access = await GuestAccessForAsync(propertyId, ct);
        string guestText;
        NewGuest? newGuest = null;
        if (guestId > 0)
        {
            if (!access.CanView) return Error("You do not have access to guests of this property.");
            try
            {
                var guest = await _mediator.Send(new GetGuestDetailsQuery(access, guestId), ct);
                guestText = $"{guest.FirstName} {guest.LastName}".Trim();
            }
            catch (EntityNotFoundException)
            {
                return Error("That guest was not found for this property. Search for the guest again.");
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(newGuestFirstName))
                return Error("Search for an existing guest first. If there is none, ask the user for the new guest's first name (last name and phone are optional).");
            if (!access.CanEdit) return Error("You do not have permission to add new guests. Ask the user to pick an existing guest.");
            newGuest = new NewGuest(newGuestFirstName.Trim(), newGuestLastName?.Trim(), newGuestPhone?.Trim());

            // The search-first rule is enforced here, not left to the prompt: if someone like this already exists, the user must say it is a different person
            if (!confirmNewGuest && access.CanView)
            {
                var matches = await PossibleMatchesAsync(access, newGuest, ct);
                if (matches.Count > 0)
                    return Json_(new
                    {
                        error = "Guests that may be the same person already exist. Show them to the user and ask whether to use one (then call again with its guestId), or whether this is a different person (then call again with confirmNewGuest true).",
                        possibleMatches = matches
                    });
            }

            var details = string.Join(", ", new[] { string.IsNullOrWhiteSpace(newGuest.Phone) ? null : $"phone {newGuest.Phone}" }.Where(d => d != null));
            guestText = $"{newGuest.FirstName} {newGuest.LastName}".Trim() + $" (NEW guest will be added{(details.Length > 0 ? ": " + details : "")})";
        }

        var nights = (to - from).Days;
        var total = room.PricePerNight is double price ? price * nights : 0;
        var payload = new CreateBookingPayload(propertyId, room.RoomCode, Date(from), Date(to), numberOfGuests, guestId, newGuest, total);
        var summary = $"Create a booking for {guestText}: room {room.RoomCode}, {Date(from)} to {Date(to)} ({nights} night{(nights == 1 ? "" : "s")}), " +
                      $"{numberOfGuests} guest{(numberOfGuests == 1 ? "" : "s")}" + (total > 0 ? $", estimated total {total.ToString("0.##", CultureInfo.InvariantCulture)}" : "") +
                      ". It is saved as an unconfirmed booking with payment pending.";
        return await StageAsync(AssistantActionKinds.CreateBooking, JsonSerializer.Serialize(payload, Json), summary, ct);
    }

    [KernelFunction, Description("Prepares cancelling a booking. It does NOT cancel anything: it returns a summary that you must show the user and ask them to confirm.")]
    public async Task<string> PrepareCancelBooking(
        [Description("The booking id (from GetMyBookings)")] string bookingId,
        [Description("Why it is cancelled (optional)")] string? reason = null,
        CancellationToken ct = default)
    {
        if (await RefuseChangeAsync(ct) is { } readOnly) return readOnly;
        var booking = await FindVisibleBookingAsync(bookingId, ct);
        if (booking == null) return Error($"Booking '{bookingId}' was not found.");
        if (string.Equals(booking.status, "cancelled", StringComparison.OrdinalIgnoreCase)) return Error("That booking is already cancelled.");

        var payload = new CancelBookingPayload(booking.bookingId, string.IsNullOrWhiteSpace(reason) ? null : reason.Trim());
        var summary = $"Cancel booking {booking.bookingId}: room {booking.roomNumber}, {Date(booking.CheckInDate)} to {Date(booking.CheckOutDate)}" +
                      (payload.Reason != null ? $", reason: {payload.Reason}" : "") + ".";
        return await StageAsync(AssistantActionKinds.CancelBooking, JsonSerializer.Serialize(payload, Json), summary, ct);
    }

    [KernelFunction, Description(
        "Runs the change you prepared. Call it ONLY after the user has replied to your summary with an explicit confirmation. " +
        "If the user has not confirmed in their latest message, it refuses and nothing happens.")]
    public async Task<string> ConfirmPendingAction([Description("The action id you were given (optional)")] string? actionId = null, CancellationToken ct = default)
    {
        var action = await _pending.PeekAsync(UserId, _turn.ConversationId, actionId, ct);
        if (action == null) return Error("There is nothing waiting for confirmation (it may have expired). Prepare the change again.");
        if (!AssistantActionGate.CanRun(action, _turn))
            return Json_(new { status = "not_confirmed", message = "The user has not confirmed yet. Show them the summary and ask them to confirm. Do not call this again until they reply." });

        // Once only: two confirmations cannot both run it
        var taken = await _pending.TakeAsync(UserId, _turn.ConversationId, action.Id, ct);
        if (taken == null) return Error("That action was already used or has expired.");
        // Again, because the access may have ended since the change was prepared
        if (await RefuseChangeAsync(ct) is { } readOnly) return readOnly;

        try
        {
            return taken.Kind switch
            {
                AssistantActionKinds.CreateBooking => await RunCreateAsync(JsonSerializer.Deserialize<CreateBookingPayload>(taken.PayloadJson, Json)!, ct),
                AssistantActionKinds.CancelBooking => await RunCancelAsync(JsonSerializer.Deserialize<CancelBookingPayload>(taken.PayloadJson, Json)!, ct),
                _ => Error("Unknown action.")
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or InputValidationException or EntityNotFoundException)
        {
            // Business rules (room taken meanwhile, already cancelled, ...): tell the user why, in the rule's own words
            return Error(ex.Message);
        }
    }

    // ----- Running a confirmed action: scope is checked again, because time has passed -----

    private async Task<string> RunCreateAsync(CreateBookingPayload p, CancellationToken ct)
    {
        if (await RefusePropertyAsync(p.PropertyId, ct) is { } refused) return refused;

        var guestId = p.GuestId;
        if (guestId <= 0)
        {
            var access = await GuestAccessForAsync(p.PropertyId, ct);
            if (!access.CanEdit || p.NewGuest == null) return Error("You do not have permission to add new guests.");
            guestId = await _mediator.Send(new CreateGuestCommand(access, UserId, new SaveGuestRequest
            {
                FirstName = p.NewGuest.FirstName, LastName = p.NewGuest.LastName, PhoneNumber = p.NewGuest.Phone, PropertyId = p.PropertyId
            }), ct);
        }

        var booking = await _mediator.Send(new CreateBookingCommand(
            p.PropertyId, guestId, p.RoomNumber, DateTime.Parse(p.CheckIn, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal),
            DateTime.Parse(p.CheckOut, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal),
            p.NumberOfGuests, p.TotalPrice, PendingPaymentStatusId, PhoneBookingSourceId, "Booked with the AI assistant", false, UserId), ct);
        return Ok(new { status = "done", message = "The booking was created (unconfirmed, payment pending).", bookingId = booking.BookingId, room = booking.RoomNumber });
    }

    private async Task<string> RunCancelAsync(CancelBookingPayload p, CancellationToken ct)
    {
        // The cancel command does not check the property: only a booking of the user's own properties may reach it
        if (await FindVisibleBookingAsync(p.BookingId, ct) == null) return Error($"Booking '{p.BookingId}' was not found.");
        await _mediator.Send(new CancelBookingCommand(p.BookingId, UserId, p.Reason), ct);
        return Ok(new { status = "done", message = "The booking was cancelled.", bookingId = p.BookingId });
    }

    // ----- Helpers -----

    private async Task<string> StageAsync(string kind, string payloadJson, string summary, CancellationToken ct)
    {
        var action = await _pending.StageAsync(UserId, _turn.ConversationId, kind, payloadJson, summary, _turn.RequestId, ct);
        _turn.StagedActionId = action.Id;
        return Ok(new
        {
            status = "awaiting_confirmation", actionId = action.Id, summary,
            instruction = "Nothing has been changed yet. Show this summary to the user and ask them to confirm. After they confirm in their NEXT message, call ConfirmPendingAction."
        });
    }

    /// <summary>An error JSON when the user may only view bookings; otherwise null.</summary>
    private async Task<string?> RefuseChangeAsync(CancellationToken ct) =>
        await _bookingAccess.CanChangeAsync(UserId, _caller.Caller.IsDemoGuest, ct) ? null : Error(BookingWriteAccess.RefusalMessage);

    /// <summary>An error JSON when the property is not one the user may work with; otherwise null.</summary>
    private async Task<string?> RefusePropertyAsync(int propertyId, CancellationToken ct) =>
        await _caller.IsAllowedAsync(propertyId, ct) ? null : Error(AssistantPropertyAccess.RefusalMessage);

    /// <summary>Existing guests of the property that share the new guest's first name, last name or phone.</summary>
    private async Task<List<object>> PossibleMatchesAsync(GuestAccess access, NewGuest guest, CancellationToken ct)
    {
        var terms = new[] { guest.FirstName, guest.LastName, guest.Phone }
            .Where(t => !string.IsNullOrWhiteSpace(t) && t.Trim().Length >= 2).Select(t => t!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase);

        var found = new Dictionary<long, object>();
        foreach (var term in terms)
        {
            var list = await _mediator.Send(new GetGuestsQuery(access, term, null, 1, 5), ct);
            foreach (var g in list?.Items ?? new List<GuestListItem>())
                found[g.GuestId] = new { guestId = g.GuestId, name = $"{g.FirstName} {g.LastName}".Trim(), phone = g.PhoneNumber, email = g.Email };
        }
        return found.Values.Take(5).ToList();
    }

    private async Task<GuestAccess> GuestAccessForAsync(int propertyId, CancellationToken ct)
    {
        var access = await _guestAccess.ForUser(UserId, ct);
        // Only the property being booked, and only if it is one of the user's
        return access.PropertyIds.Contains(propertyId) ? access with { PropertyIds = new[] { propertyId } } : GuestAccess.None;
    }

    private async Task<GetBookingsListDTO?> FindVisibleBookingAsync(string bookingId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(bookingId)) return null;
        var allowed = (await _caller.AllowedPropertyIdsAsync(ct)).ToList();
        if (allowed.Count == 0) return null;
        var found = await _mediator.Send(new GetBookingsListQuery { BookingId = bookingId.Trim(), PropertyIds = allowed, PageIndex = 1, PageSize = 5 }, ct);
        return found.Results.FirstOrDefault(b => string.Equals(b.bookingId, bookingId.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static object Describe(GetBookingsListDTO b) => new
    {
        bookingId = b.bookingId, room = b.roomNumber, checkIn = Date(b.CheckInDate), checkOut = Date(b.CheckOutDate),
        guests = b.numberOfGuests, totalPrice = b.totalPrice, status = b.status ?? "confirmed", guestId = b.guestId
    };

    private bool TryStay(string checkIn, string checkOut, out DateTime from, out DateTime to, out string problem)
    {
        from = to = default;
        problem = "";
        if (!TryDate(checkIn, out from) || !TryDate(checkOut, out to)) { problem = "Dates must be yyyy-MM-dd."; return false; }
        if (to <= from) { problem = "The check-out date must be after the check-in date."; return false; }
        if ((to - from).Days > MaxStayNights) { problem = $"A stay can be at most {MaxStayNights} nights."; return false; }
        return true;
    }

    private static bool TryDate(string? text, out DateTime date) =>
        DateTime.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out date);

    private static string Date(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Ok(object value) => Json_(value);

    private static string Error(string message) => Json_(new { error = message });

    private static string Json_(object value) => JsonSerializer.Serialize(value, Json);

    public sealed record NewGuest(string FirstName, string? LastName, string? Phone);

    public sealed record CreateBookingPayload(
        int PropertyId, string RoomNumber, string CheckIn, string CheckOut, int NumberOfGuests, long GuestId, NewGuest? NewGuest, double TotalPrice);

    public sealed record CancelBookingPayload(string BookingId, string? Reason);
}
