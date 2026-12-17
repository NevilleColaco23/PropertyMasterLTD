using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.FeatureManagement;
using Moq;
using PropertyMaster.Application.Assistant;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.AssistantTests
{
    /// <summary>The chat panel's Cancel button: DELETE Assistant/pending/{id}?conversationId=..., and the conversation id rules.</summary>
    public class AssistantDiscardPendingTests
    {
        private readonly FakePendingActions _pending = new();

        private Task<PendingAssistantAction> Stage(int userId, string conversation = Convo.A) =>
            _pending.StageAsync(userId, conversation, AssistantActionKinds.CancelBooking, "{}", "Cancel booking X", "turn-1");

        private Task<bool> Discard(int userId, string? conversation, string id) =>
            new DiscardPendingActionHandler(_pending).Handle(new DiscardPendingActionCommand(userId, conversation, id), default);

        [Fact]
        public async Task The_owner_can_discard_their_waiting_action_and_it_is_gone()
        {
            var action = await Stage(7);

            Assert.True(await Discard(7, Convo.A, action.Id));
            Assert.Empty(_pending.Items);
        }

        [Fact]
        public async Task Somebody_elses_action_is_not_discarded()
        {
            var action = await Stage(7);

            Assert.False(await Discard(8, Convo.A, action.Id));
            Assert.Single(_pending.Items);
        }

        [Fact]
        public async Task Two_conversations_on_the_same_account_cannot_cancel_each_others_actions()
        {
            var a = await Stage(7, Convo.A);   // the shared demo guest: one user id, two visitors
            var b = await Stage(7, Convo.B);

            Assert.False(await Discard(7, Convo.B, a.Id));   // B tries A's id
            Assert.False(await Discard(7, Convo.A, b.Id));
            Assert.Equal(2, _pending.Items.Count);

            Assert.True(await Discard(7, Convo.A, a.Id));    // each can cancel their own
            Assert.Single(_pending.Items);
            Assert.True(await Discard(7, Convo.B, b.Id));
            Assert.Empty(_pending.Items);
        }

        [Fact]
        public async Task Conversation_ids_are_compared_whatever_their_letter_case()
        {
            var action = await Stage(7, Convo.A);

            Assert.True(await Discard(7, Convo.A.ToUpperInvariant(), action.Id));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("nope")]
        public async Task An_empty_or_unknown_id_discards_nothing(string id)
        {
            await Stage(7);

            Assert.False(await Discard(7, Convo.A, id));
            Assert.Single(_pending.Items);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not-a-guid")]
        [InlineData("00000000-0000-0000-0000-000000000000")]
        public async Task Without_a_valid_conversation_nothing_is_discarded(string? conversation)
        {
            var action = await Stage(7);

            Assert.False(await Discard(7, conversation, action.Id));
            Assert.Single(_pending.Items);
        }

        [Fact]
        public async Task A_discarded_action_can_no_longer_be_confirmed()
        {
            var action = await Stage(7);
            await Discard(7, Convo.A, action.Id);

            Assert.Null(await _pending.TakeAsync(7, Convo.A, action.Id));
        }

        [Fact]
        public void Action_ids_are_random_guids_that_cannot_be_guessed()
        {
            var ids = Enumerable.Range(0, 50).Select(_ => AssistantActionId.New()).ToList();

            Assert.Equal(50, ids.Distinct().Count());
            Assert.All(ids, id => Assert.True(Guid.TryParseExact(id, "N", out _)));
        }

        // ----- The endpoint -----

        private static (AssistantController Controller, Mock<IMediator> Mediator) Controller(bool discarded, int userId = 7)
        {
            var mediator = new Mock<IMediator>();
            mediator.Setup(m => m.Send(It.IsAny<DiscardPendingActionCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(discarded);
            return (new AssistantController(mediator.Object, new Mock<IFeatureManager>().Object, new FakeCallerContext { Caller = new AssistantCaller(userId, false) }), mediator);
        }

        [Fact]
        public async Task The_endpoint_is_204_when_discarded_and_404_when_not()
        {
            Assert.IsType<NoContentResult>(await Controller(true).Controller.DiscardPending("abc", Convo.A, default));
            Assert.IsType<NotFoundObjectResult>(await Controller(false).Controller.DiscardPending("abc", Convo.A, default));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not-a-guid")]
        public async Task The_endpoint_is_400_without_a_valid_conversation_id_and_asks_the_handler_nothing(string? conversation)
        {
            var (controller, mediator) = Controller(true);

            Assert.IsType<BadRequestObjectResult>(await controller.DiscardPending("abc", conversation, default));
            mediator.Verify(m => m.Send(It.IsAny<DiscardPendingActionCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task The_endpoint_uses_the_signed_in_user_never_one_from_the_request()
        {
            var (controller, mediator) = Controller(true);

            await controller.DiscardPending("abc", Convo.A, default);

            mediator.Verify(m => m.Send(It.Is<DiscardPendingActionCommand>(c => c.UserId == 7 && c.ActionId == "abc" && c.ConversationId == Convo.A), It.IsAny<CancellationToken>()), Times.Once);
        }
    }
}
