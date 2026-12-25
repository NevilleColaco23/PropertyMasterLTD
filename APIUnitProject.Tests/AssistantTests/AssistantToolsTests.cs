using Microsoft.SemanticKernel;
using MediatR;
using System.Text.Json;
using Moq;
using PropertyMaster.Application.Assistant;
using PropertyMaster.Application.Bookings;
using PropertyMaster.Application.Bookings.Commands;
using PropertyMaster.Application.Common.Bookings;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Application.Guests;
using PropertyMaster.Application.Property.GetProperty;
using PropertyMaster.Infrastructure.Assistant;
using BookingEntity = PropertyMaster.Domain.Bookings.Bookings;

namespace APIUnitProject.Tests.AssistantTests
{
    /// <summary>
    /// The assistant's tools: they go through MediatR as the signed-in user, stay inside that user's properties (the demo
    /// property for the demo guest), and never change anything until the user has confirmed in a later request.
    /// </summary>
    public class AssistantToolsTests
    {
        private const int OwnProperty = 1;
        private const int OtherProperty = 2;
        private const int DemoProperty = -1;

        private readonly Mock<IMediator> _mediator = new();
        private readonly FakeCallerContext _caller = new();
        private readonly FakePendingActions _pending = new();
        private readonly AssistantTurnContext _turn = new() { RequestId = "turn-1", ConversationId = Convo.A };
        private readonly Mock<IGuestMasterAccess> _guestAccess = new();
        private readonly Mock<IBookingWriteAccess> _bookingAccess = new();
        private readonly FakeClock _clock = new();

        public AssistantToolsTests()
        {
            MayChangeBookings(true);
            _guestAccess.Setup(g => g.ForUser(It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new GuestAccess(true, true, new[] { OwnProperty, OtherProperty, DemoProperty }));
            _mediator.Setup(m => m.Send(It.IsAny<GetRoomAvailabilityQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<AvailableRoom> { new("101", "Sea view", "Double", 2, 80), new("102", "Garden", "Single", 1, 50) });
            _mediator.Setup(m => m.Send(It.IsAny<GetGuestsQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new GuestList(new List<GuestListItem>(), 0, true, new GuestCounts(0, 0, 0)));
            _mediator.Setup(m => m.Send(It.IsAny<GetGuestDetailsQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new GuestDetails { GuestId = 5, FirstName = "Ada", LastName = "Lovelace" });
            _mediator.Setup(m => m.Send(It.IsAny<CreateBookingCommand>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new BookingEntity { BookingId = "BK123", RoomNumber = "101" });
        }

        private AssistantTools Tools() =>
            new(_mediator.Object, _caller, _pending, _turn, _guestAccess.Object, _bookingAccess.Object, _clock);

        private void MayChangeBookings(bool allowed) =>
            _bookingAccess.Setup(b => b.CanChangeAsync(It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(allowed);

        // ----- Changing bookings needs the same write access as the booking screens -----

        [Fact]
        public async Task Without_write_access_neither_a_booking_nor_a_cancellation_can_be_prepared()
        {
            MayChangeBookings(false);
            BookingVisible("BK1");

            var create = Parse(await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, guestId: 5));
            var cancel = Parse(await Tools().PrepareCancelBooking("BK1"));

            Assert.Equal(BookingWriteAccess.RefusalMessage, create.GetProperty("error").GetString());
            Assert.Equal(BookingWriteAccess.RefusalMessage, cancel.GetProperty("error").GetString());
            Assert.Empty(_pending.Items);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Write_access_that_ended_after_preparing_stops_the_confirmation(bool create)
        {
            BookingVisible("BK1");
            var prepared = Parse(create
                ? await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, guestId: 5)
                : await Tools().PrepareCancelBooking("BK1"));
            Assert.Equal("awaiting_confirmation", prepared.GetProperty("status").GetString());
            MayChangeBookings(false);
            var nextTurn = new AssistantTurnContext { RequestId = "turn-2", ConversationId = Convo.A, LastUserMessage = "yes" };
            var tools = new AssistantTools(_mediator.Object, _caller, _pending, nextTurn, _guestAccess.Object, _bookingAccess.Object, _clock);

            var result = Parse(await tools.ConfirmPendingAction());

            Assert.Equal(BookingWriteAccess.RefusalMessage, result.GetProperty("error").GetString());
            _mediator.Verify(m => m.Send(It.IsAny<CreateBookingCommand>(), It.IsAny<CancellationToken>()), Times.Never);
            _mediator.Verify(m => m.Send(It.IsAny<CancelBookingCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task The_demo_guest_is_named_as_such_to_the_write_check()
        {
            _caller.Caller = new AssistantCaller(9, true);
            _caller.Allowed = new() { DemoProperty };

            await Tools().PrepareCreateBooking(DemoProperty, "101", "2026-12-20", "2026-12-22", 2, guestId: 5);

            _bookingAccess.Verify(b => b.CanChangeAsync(9, true, It.IsAny<CancellationToken>()), Times.Once);
            Assert.Single(_pending.Items);
        }

        private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

        private void BookingVisible(string bookingId, string status = "confirmed") =>
            _mediator.Setup(m => m.Send(It.Is<GetBookingsListQuery>(q => q.BookingId == bookingId), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ListResponseModel<GetBookingsListDTO>
                {
                    Results = new List<GetBookingsListDTO>
                    {
                        new() { bookingId = bookingId, roomNumber = "101", CheckInDate = new DateTime(2026, 12, 20), CheckOutDate = new DateTime(2026, 12, 22), status = status }
                    }
                });

        // ----- Read tools stay inside the user's properties -----

        [Fact]
        public async Task Availability_is_refused_for_a_property_the_user_cannot_use_and_never_queried()
        {
            var result = Parse(await Tools().CheckRoomAvailability(OtherProperty, "2026-12-20", "2026-12-22"));

            Assert.Equal("You do not have access to this property.", result.GetProperty("error").GetString());
            _mediator.Verify(m => m.Send(It.IsAny<GetRoomAvailabilityQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Availability_lists_free_rooms_of_an_allowed_property()
        {
            var result = Parse(await Tools().CheckRoomAvailability(OwnProperty, "2026-12-20", "2026-12-22"));

            Assert.Equal(2, result.GetProperty("availableCount").GetInt32());
            Assert.Equal(2, result.GetProperty("nights").GetInt32());
            Assert.Equal("101", result.GetProperty("rooms")[0].GetProperty("roomNumber").GetString());
        }

        [Theory]
        [InlineData("20/12/2026", "2026-12-22")]
        [InlineData("2026-12-22", "2026-12-20")]
        [InlineData("2026-12-20", "2027-03-20")]
        public async Task Bad_dates_are_an_error_not_a_query(string checkIn, string checkOut)
        {
            var result = Parse(await Tools().CheckRoomAvailability(OwnProperty, checkIn, checkOut));

            Assert.True(result.TryGetProperty("error", out _));
            _mediator.Verify(m => m.Send(It.IsAny<GetRoomAvailabilityQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task My_bookings_only_asks_for_the_users_properties_even_if_the_model_names_another()
        {
            GetBookingsListQuery? sent = null;
            _mediator.Setup(m => m.Send(It.IsAny<GetBookingsListQuery>(), It.IsAny<CancellationToken>()))
                .Callback<IRequest<IListResponseModel<GetBookingsListDTO>>, CancellationToken>((q, _) => sent = q as GetBookingsListQuery)
                .ReturnsAsync(new ListResponseModel<GetBookingsListDTO> { Results = new List<GetBookingsListDTO>() });

            await Tools().GetMyBookings(propertyId: OtherProperty);
            Assert.Null(sent); // no accessible property matched: nothing was asked at all

            await Tools().GetMyBookings();
            Assert.Equal(new[] { OwnProperty }, sent!.PropertyIds);
        }

        [Fact]
        public async Task Properties_search_only_returns_the_users_properties()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetUserAccessiblePropertiesQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ListResponseModel<GetPropertyDto>
                {
                    Results = new List<GetPropertyDto>
                    {
                        new() { Id = OwnProperty, Name = "Sea Hotel" }, new() { Id = OtherProperty, Name = "Other Hotel" }
                    }
                });

            var result = Parse(await Tools().SearchProperties("hotel"));

            Assert.Equal(1, result.GetProperty("count").GetInt32());
            Assert.Equal("Sea Hotel", result.GetProperty("properties")[0].GetProperty("name").GetString());
        }

        // ----- The demo guest -----

        [Fact]
        public async Task The_demo_guest_can_only_use_the_demo_property()
        {
            _caller.Caller = new AssistantCaller(99, true);
            _caller.Allowed = new List<int> { DemoProperty };

            var other = Parse(await Tools().PrepareCreateBooking(OtherProperty, "101", "2026-12-20", "2026-12-22", 2, 5));
            var demo = Parse(await Tools().PrepareCreateBooking(DemoProperty, "101", "2026-12-20", "2026-12-22", 2, 5));

            Assert.True(other.TryGetProperty("error", out _));
            Assert.Equal("awaiting_confirmation", demo.GetProperty("status").GetString());
            Assert.Single(_pending.Items);
        }

        [Fact]
        public async Task The_demo_guest_cannot_cancel_a_booking_of_a_real_property()
        {
            _caller.Caller = new AssistantCaller(99, true);
            _caller.Allowed = new List<int> { DemoProperty };
            // Searching the demo property finds nothing for this id
            _mediator.Setup(m => m.Send(It.IsAny<GetBookingsListQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ListResponseModel<GetBookingsListDTO> { Results = new List<GetBookingsListDTO>() });

            var result = Parse(await Tools().PrepareCancelBooking("REALBOOKING"));

            Assert.True(result.TryGetProperty("error", out _));
            Assert.Empty(_pending.Items);
            _mediator.Verify(m => m.Send(It.Is<GetBookingsListQuery>(q => q.PropertyIds.SequenceEqual(new[] { DemoProperty })), It.IsAny<CancellationToken>()), Times.Once);
        }

        // ----- Write tools only stage -----

        [Fact]
        public async Task Preparing_a_booking_changes_nothing_and_asks_for_confirmation()
        {
            var result = Parse(await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, guestId: 5));

            Assert.Equal("awaiting_confirmation", result.GetProperty("status").GetString());
            Assert.Contains("Ada Lovelace", result.GetProperty("summary").GetString());
            Assert.Contains("160", result.GetProperty("summary").GetString()); // 2 nights x 80
            _mediator.Verify(m => m.Send(It.IsAny<CreateBookingCommand>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Equal(_pending.Items[0].Id, _turn.StagedActionId);
        }

        [Fact]
        public async Task A_room_that_is_not_free_cannot_be_prepared()
        {
            var result = Parse(await Tools().PrepareCreateBooking(OwnProperty, "999", "2026-12-20", "2026-12-22", 2, 5));

            Assert.Contains("not available", result.GetProperty("error").GetString());
            Assert.Empty(_pending.Items);
        }

        [Fact]
        public async Task A_stay_in_the_past_or_too_many_guests_for_the_room_cannot_be_prepared()
        {
            var past = Parse(await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-10", "2026-12-12", 2, 5));
            var tooMany = Parse(await Tools().PrepareCreateBooking(OwnProperty, "102", "2026-12-20", "2026-12-22", 3, 5));

            Assert.True(past.TryGetProperty("error", out _));
            Assert.Contains("sleeps at most", tooMany.GetProperty("error").GetString());
            Assert.Empty(_pending.Items);
        }

        [Fact]
        public async Task An_unknown_guest_is_refused_and_a_new_guest_needs_a_first_name()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetGuestsQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new GuestList(new List<GuestListItem>(), 0, true, new GuestCounts(0, 0, 0)));
            _mediator.Setup(m => m.Send(It.IsAny<GetGuestDetailsQuery>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new PropertyMaster.Application.Common.Exceptions.EntityNotFoundException("Guest", 5));

            var unknown = Parse(await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, guestId: 5));
            var noName = Parse(await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, guestId: 0));

            Assert.Contains("not found", unknown.GetProperty("error").GetString());
            Assert.Contains("first name", noName.GetProperty("error").GetString());
            Assert.Empty(_pending.Items);
        }

        [Fact]
        public async Task A_new_guest_is_part_of_the_confirmation_summary()
        {
            var result = Parse(await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 0, "Grace", "Hopper", "123"));
            Assert.Contains("NEW guest", result.GetProperty("summary").GetString());
            Assert.Contains("Grace Hopper", result.GetProperty("summary").GetString());
        }

        [Fact]
        public async Task The_new_guests_phone_is_in_the_confirmation_summary_and_in_what_will_run()
        {
            var result = Parse(await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 0, "Grace", "Hopper", "+49 170 1234"));

            Assert.Contains("phone +49 170 1234", result.GetProperty("summary").GetString());
            var payload = JsonSerializer.Deserialize<AssistantTools.CreateBookingPayload>(_pending.Items[0].PayloadJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            Assert.Equal("+49 170 1234", payload.NewGuest!.Phone);
        }

        [Fact]
        public async Task A_new_guest_who_may_already_exist_is_not_staged_until_the_user_says_it_is_someone_else()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetGuestsQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new GuestList(new List<GuestListItem>
                {
                    new(9, "Grace", "Hopper", "g@x.org", "123", "US", false, null, false)
                }, 1, true, new GuestCounts(1, 0, 0)));

            var blocked = Parse(await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 0, "Grace", "Hopper", "123"));

            Assert.Contains("may be the same person", blocked.GetProperty("error").GetString());
            Assert.Equal(9, blocked.GetProperty("possibleMatches")[0].GetProperty("guestId").GetInt64());
            Assert.Empty(_pending.Items);

            var allowed = Parse(await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 0, "Grace", "Hopper", "123", confirmNewGuest: true));
            Assert.Equal("awaiting_confirmation", allowed.GetProperty("status").GetString());
        }

        [Fact]
        public async Task The_duplicate_search_only_looks_at_the_booked_property()
        {
            GuestAccess? used = null;
            _mediator.Setup(m => m.Send(It.IsAny<GetGuestsQuery>(), It.IsAny<CancellationToken>()))
                .Callback<IRequest<GuestList>, CancellationToken>((q, _) => used = (q as GetGuestsQuery)?.Access)
                .ReturnsAsync(new GuestList(new List<GuestListItem>(), 0, true, new GuestCounts(0, 0, 0)));

            await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 0, "Grace");

            Assert.Equal(new[] { OwnProperty }, used!.PropertyIds);
        }

        [Fact]
        public async Task My_bookings_reports_the_total_and_can_page()
        {
            GetBookingsListQuery? sent = null;
            _mediator.Setup(m => m.Send(It.IsAny<GetBookingsListQuery>(), It.IsAny<CancellationToken>()))
                .Callback<IRequest<IListResponseModel<GetBookingsListDTO>>, CancellationToken>((q, _) => sent = q as GetBookingsListQuery)
                .ReturnsAsync(new ListResponseModel<GetBookingsListDTO>
                {
                    RowCount = 40, Results = Enumerable.Range(1, 15).Select(i => new GetBookingsListDTO { bookingId = $"B{i}", roomNumber = "1" }).ToList()
                });

            var result = Parse(await Tools().GetMyBookings(page: 2));

            Assert.Equal(2, sent!.PageIndex);
            Assert.Equal(40, result.GetProperty("totalCount").GetInt32());
            Assert.True(result.GetProperty("hasMore").GetBoolean());
        }

        [Fact]
        public async Task A_user_who_cannot_add_guests_cannot_stage_a_new_guest()
        {
            _guestAccess.Setup(g => g.ForUser(It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new GuestAccess(true, false, new[] { OwnProperty }));

            var result = Parse(await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 0, "Grace"));

            Assert.Contains("permission", result.GetProperty("error").GetString());
        }

        // ----- The confirmation gate -----

        [Fact]
        public async Task Confirming_in_the_same_request_that_staged_it_runs_nothing()
        {
            var tools = Tools();
            await tools.PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 5);
            _turn.LastUserMessage = "yes";   // even if the latest message looks like a yes: the model staged it in this same turn

            var result = Parse(await tools.ConfirmPendingAction());

            Assert.Equal("not_confirmed", result.GetProperty("status").GetString());
            _mediator.Verify(m => m.Send(It.IsAny<CreateBookingCommand>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Single(_pending.Items); // still waiting
        }

        [Theory]
        [InlineData("no")]
        [InlineData("make it three nights instead")]
        [InlineData("what is the price?")]
        [InlineData("")]
        public async Task A_later_message_that_is_not_a_confirmation_runs_nothing(string message)
        {
            await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 5);
            _turn.RequestId = "turn-2";
            _turn.LastUserMessage = message;

            var result = Parse(await Tools().ConfirmPendingAction());

            Assert.Equal("not_confirmed", result.GetProperty("status").GetString());
            _mediator.Verify(m => m.Send(It.IsAny<CreateBookingCommand>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Single(_pending.Items);
        }

        [Theory]
        [InlineData("yes")]
        [InlineData("Yes, please!")]
        [InlineData("Confirm")]
        [InlineData("go ahead.")]
        [InlineData("ja")]
        public async Task An_explicit_yes_in_a_later_request_creates_the_booking_once_as_the_signed_in_user(string message)
        {
            await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 5);
            _turn.RequestId = "turn-2";
            _turn.LastUserMessage = message;

            var done = Parse(await Tools().ConfirmPendingAction());
            var again = Parse(await Tools().ConfirmPendingAction());

            Assert.Equal("done", done.GetProperty("status").GetString());
            Assert.Equal("BK123", done.GetProperty("bookingId").GetString());
            Assert.True(again.TryGetProperty("error", out _)); // single use
            _mediator.Verify(m => m.Send(It.Is<CreateBookingCommand>(c =>
                c.PropertyId == OwnProperty && c.GuestId == 5 && c.RoomNumber == "101" && c.UserId == 7 && !c.IsConfirmed
                && c.CheckInDate == new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc)
                && c.CheckOutDate == new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc)
                && c.NumberOfGuests == 2 && c.TotalPrice == 160), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task The_confirm_buttons_action_id_confirms_even_without_typing_yes()
        {
            await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 5);
            var id = _pending.Items[0].Id;
            _turn.RequestId = "turn-2";
            _turn.LastUserMessage = "Confirm the booking";
            _turn.ConfirmActionId = id;

            var done = Parse(await Tools().ConfirmPendingAction());

            Assert.Equal("done", done.GetProperty("status").GetString());
        }

        [Fact]
        public async Task Somebody_elses_action_id_does_nothing()
        {
            await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 5);
            var id = _pending.Items[0].Id;
            _caller.Caller = new AssistantCaller(8, false); // another user
            _turn.RequestId = "turn-2";
            _turn.ConfirmActionId = id;
            _turn.LastUserMessage = "yes";

            var result = Parse(await Tools().ConfirmPendingAction(id));

            Assert.True(result.TryGetProperty("error", out _));
            _mediator.Verify(m => m.Send(It.IsAny<CreateBookingCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        // ----- Two conversations on one account (the shared demo guest) -----

        private async Task StageInConversationA()
        {
            await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 5);
            _turn.RequestId = "turn-2";
        }

        [Fact]
        public async Task A_plain_yes_in_another_conversation_does_not_confirm_the_action_waiting_in_this_one()
        {
            await StageInConversationA();
            _turn.ConversationId = Convo.B;   // same account, another visitor
            _turn.LastUserMessage = "yes";

            var result = Parse(await Tools().ConfirmPendingAction());

            Assert.True(result.TryGetProperty("error", out _));
            _mediator.Verify(m => m.Send(It.IsAny<CreateBookingCommand>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Single(_pending.Items);   // A's action is untouched
        }

        [Fact]
        public async Task Another_conversations_action_id_does_not_confirm_even_with_the_right_id()
        {
            await StageInConversationA();
            var id = _pending.Items[0].Id;
            _turn.ConversationId = Convo.B;
            _turn.ConfirmActionId = id;
            _turn.LastUserMessage = "Yes, confirm.";

            var result = Parse(await Tools().ConfirmPendingAction(id));

            Assert.True(result.TryGetProperty("error", out _));
            _mediator.Verify(m => m.Send(It.IsAny<CreateBookingCommand>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Single(_pending.Items);
        }

        [Fact]
        public async Task Staging_in_another_conversation_leaves_the_first_ones_action_alone()
        {
            await StageInConversationA();
            var idA = _pending.Items[0].Id;
            _turn.ConversationId = Convo.B;
            var staged = await Tools().PrepareCreateBooking(OwnProperty, "102", "2026-12-24", "2026-12-26", 1, 5);
            Assert.Contains("awaiting_confirmation", staged);
            Assert.Equal(2, _pending.Items.Count);

            _turn.ConversationId = Convo.A;
            _turn.RequestId = "turn-3";
            _turn.LastUserMessage = "yes";
            var done = Parse(await Tools().ConfirmPendingAction());

            Assert.Equal("done", done.GetProperty("status").GetString());
            Assert.DoesNotContain(_pending.Items, a => a.Id == idA);
            Assert.Single(_pending.Items);   // B's is still waiting
        }

        [Fact]
        public async Task The_same_user_in_the_same_conversation_can_still_confirm()
        {
            await StageInConversationA();
            _turn.LastUserMessage = "yes";

            Assert.Equal("done", Parse(await Tools().ConfirmPendingAction()).GetProperty("status").GetString());
        }

        [Fact]
        public async Task Access_is_checked_again_when_the_action_runs()
        {
            await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 5);
            _caller.Allowed = new List<int>(); // access removed in between
            _turn.RequestId = "turn-2";
            _turn.LastUserMessage = "yes";

            var result = Parse(await Tools().ConfirmPendingAction());

            Assert.True(result.TryGetProperty("error", out _));
            _mediator.Verify(m => m.Send(It.IsAny<CreateBookingCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task A_new_guest_is_created_only_after_confirmation_and_then_booked()
        {
            _mediator.Setup(m => m.Send(It.IsAny<CreateGuestCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(77L);
            await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 0, "Grace", "Hopper", "123");
            _mediator.Verify(m => m.Send(It.IsAny<CreateGuestCommand>(), It.IsAny<CancellationToken>()), Times.Never);

            _turn.RequestId = "turn-2";
            _turn.LastUserMessage = "yes";
            await Tools().ConfirmPendingAction();

            _mediator.Verify(m => m.Send(It.Is<CreateGuestCommand>(c => c.Guest.FirstName == "Grace" && c.Guest.PropertyId == OwnProperty), It.IsAny<CancellationToken>()), Times.Once);
            _mediator.Verify(m => m.Send(It.Is<CreateBookingCommand>(c => c.GuestId == 77), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task A_business_rule_failure_is_explained_not_thrown()
        {
            _mediator.Setup(m => m.Send(It.IsAny<CreateBookingCommand>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Room '101' is not available for the selected dates"));
            await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 5);
            _turn.RequestId = "turn-2";
            _turn.LastUserMessage = "yes";

            var result = Parse(await Tools().ConfirmPendingAction());

            Assert.Contains("not available", result.GetProperty("error").GetString());
        }

        // ----- Cancel -----

        [Fact]
        public async Task Cancelling_is_staged_then_runs_after_a_later_yes()
        {
            BookingVisible("BK9");
            var staged = Parse(await Tools().PrepareCancelBooking("BK9", "guest asked"));
            Assert.Equal("awaiting_confirmation", staged.GetProperty("status").GetString());
            _mediator.Verify(m => m.Send(It.IsAny<CancelBookingCommand>(), It.IsAny<CancellationToken>()), Times.Never);

            _turn.RequestId = "turn-2";
            _turn.LastUserMessage = "yes";
            var done = Parse(await Tools().ConfirmPendingAction());

            Assert.Equal("done", done.GetProperty("status").GetString());
            _mediator.Verify(m => m.Send(It.Is<CancelBookingCommand>(c => c.BookingId == "BK9" && c.UserId == 7 && c.CancellationReason == "guest asked"), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task A_booking_of_another_property_is_not_found_so_it_cannot_be_cancelled()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetBookingsListQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ListResponseModel<GetBookingsListDTO> { Results = new List<GetBookingsListDTO>() });

            var result = Parse(await Tools().PrepareCancelBooking("OTHERS"));

            Assert.Contains("not found", result.GetProperty("error").GetString());
            Assert.Empty(_pending.Items);
        }

        [Fact]
        public async Task An_already_cancelled_booking_is_not_staged()
        {
            BookingVisible("BK9", status: "cancelled");
            Assert.Contains("already cancelled", Parse(await Tools().PrepareCancelBooking("BK9")).GetProperty("error").GetString());
        }

        [Fact]
        public async Task Cancel_looks_the_booking_up_again_when_it_runs()
        {
            BookingVisible("BK9");
            await Tools().PrepareCancelBooking("BK9");
            _mediator.Setup(m => m.Send(It.IsAny<GetBookingsListQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ListResponseModel<GetBookingsListDTO> { Results = new List<GetBookingsListDTO>() });
            _turn.RequestId = "turn-2";
            _turn.LastUserMessage = "yes";

            var result = Parse(await Tools().ConfirmPendingAction());

            Assert.True(result.TryGetProperty("error", out _));
            _mediator.Verify(m => m.Send(It.IsAny<CancelBookingCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task A_new_prepare_replaces_the_one_that_was_waiting()
        {
            BookingVisible("BK9");
            await Tools().PrepareCancelBooking("BK9");
            await Tools().PrepareCreateBooking(OwnProperty, "101", "2026-12-20", "2026-12-22", 2, 5);

            Assert.Single(_pending.Items);
            Assert.Equal(AssistantActionKinds.CreateBooking, _pending.Items[0].Kind);
        }

        [Fact]
        public void The_tools_are_registered_as_kernel_functions_with_descriptions()
        {
            var kernel = new Microsoft.SemanticKernel.Kernel();
            var plugin = kernel.Plugins.AddFromObject(Tools(), "PropertyMaster");

            var names = plugin.Select(f => f.Name).ToList();
            foreach (var name in new[] { "SearchProperties", "CheckRoomAvailability", "GetMyBookings", "FindGuests", "PrepareCreateBooking", "PrepareCancelBooking", "ConfirmPendingAction" })
                Assert.Contains(name, names);
            Assert.All(plugin, f => Assert.False(string.IsNullOrWhiteSpace(f.Description)));
        }

        [Theory]
        [InlineData("yes", true)]
        [InlineData("  Yes!  ", true)]
        [InlineData("ok", true)]
        [InlineData("yes but make it 3 nights", false)]
        [InlineData("not yet", false)]
        [InlineData("no", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Only_a_plain_confirmation_counts(string? message, bool expected) =>
            Assert.Equal(expected, AssistantActionGate.IsExplicitConfirmation(message));
    }
}
