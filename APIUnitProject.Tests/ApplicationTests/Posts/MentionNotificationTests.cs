using Moq;
using PropertyMaster.Application.Notifications;
using PropertyMaster.Application.Posts;
using PropertyMaster.Application.Posts.AddComment;
using PropertyMaster.Application.Posts.CreatePost;
using PropertyMaster.Application.Posts.DeletePost;

namespace APIUnitProject.Tests.ApplicationTests.Posts
{
    /// <summary>
    /// People @mentioned in a Team Feed post or comment get an in-app notification; the author never does, and nobody
    /// outside the post's audience can be notified (the mention is only resolved inside the audience).
    /// Property 1 has alice (1), bob (2) and carol (3); dave (4) is in property 2; group 10 is alice and bob.
    /// </summary>
    public class MentionNotificationTests
    {
        private readonly TeamFeedFixture _feed = new();
        private readonly Mock<INotificationStore> _notifications = new();

        private void VerifyMentioned(int[] recipients, int postId, int? commentId, int actor, string actorName) =>
            _notifications.Verify(n => n.AddMentionsAsync(
                It.Is<IReadOnlyCollection<int>>(ids => ids.OrderBy(i => i).SequenceEqual(recipients.OrderBy(i => i))),
                TeamFeedFixture.Property, postId, commentId, actor, actorName, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);

        [Fact]
        public async Task Post_NotifiesTheMentionedPeople_ButNotTheAuthor()
        {
            var id = await new CreatePostCommandHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object, _feed.Files.Object, _notifications.Object)
                .Handle(new CreatePostCommand { PropertyId = TeamFeedFixture.Property, Text = "@bob @carol @alice please check room 12" }, default);

            VerifyMentioned(new[] { 2, 3 }, id, null, actor: 1, actorName: "alice");
        }

        [Fact]
        public async Task Post_MentioningSomeoneOutsideTheAudience_NotifiesNobody()
        {
            // dave is in another property; carol is not in the Front Desk group
            await new CreatePostCommandHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object, _feed.Files.Object, _notifications.Object)
                .Handle(new CreatePostCommand { PropertyId = TeamFeedFixture.Property, TargetGroupId = TeamFeedFixture.FrontDesk, Text = "@dave @carol hi" }, default);

            _notifications.Verify(n => n.AddMentionsAsync(It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<int>(), It.IsAny<int>(),
                It.IsAny<int?>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Post_WithoutMentions_NotifiesNobody()
        {
            await new CreatePostCommandHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object, _feed.Files.Object, _notifications.Object)
                .Handle(new CreatePostCommand { PropertyId = TeamFeedFixture.Property, Text = "Lobby is being cleaned" }, default);

            _notifications.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task Comment_NotifiesTheMentionedPeople_WithTheCommentId()
        {
            _feed.AddPost(1, authorId: 1, TeamFeedFixture.Property);
            _feed.SignInAs(2);

            var commentId = await new AddCommentCommandHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object, _notifications.Object)
                .Handle(new AddCommentCommand { PropertyId = TeamFeedFixture.Property, PostId = 1, Text = "done @alice, thanks @bob" }, default);

            VerifyMentioned(new[] { 1 }, postId: 1, commentId, actor: 2, actorName: "bob");
        }

        [Fact]
        public async Task DeletingAPost_RemovesItsNotifications()
        {
            _feed.AddPost(1, authorId: 1, TeamFeedFixture.Property);

            await new DeletePostCommandHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object, _feed.Files.Object, _notifications.Object)
                .Handle(new DeletePostCommand { Id = 1 }, default);

            _notifications.Verify(n => n.DeleteForPostAsync(1, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public void MentionedUserIds_MatchesNamesIgnoringCase_AndLeavesOutTheAuthor()
        {
            var audience = new[] { new FeedMember(1, "alice", null), new FeedMember(2, "Bob", null), new FeedMember(3, "carol", null) };

            Assert.Equal(new[] { 2 }, TeamFeedAccess.MentionedUserIds(new[] { "bob", "alice", "zed" }, audience, authorId: 1));
        }

        [Theory]
        [InlineData("  short   text \n here ", "short text here")]
        [InlineData("", "")]
        public void Snippet_CollapsesWhitespace(string text, string expected)
            => Assert.Equal(expected, MongoNotificationStore.Snippet(text));

        [Fact]
        public void Snippet_CutsLongTextWithAnEllipsis()
        {
            var snippet = MongoNotificationStore.Snippet(new string('a', 500));

            Assert.Equal(MongoNotificationStore.SnippetLength, snippet.Length);
            Assert.EndsWith("…", snippet);
        }

        [Fact]
        public async Task MarkRead_OnlyEverActsForTheSignedInUser()
        {
            _feed.SignInAs(3);
            var handlers = new NotificationHandlers(_notifications.Object, _feed.CurrentUser.Object, Mock.Of<MongoDB.Driver.IMongoDatabase>());

            await handlers.Handle(new MarkNotificationReadCommand("abc"), default);
            await handlers.Handle(new MarkAllNotificationsReadCommand(), default);

            _notifications.Verify(n => n.MarkReadAsync(3, "abc", It.IsAny<CancellationToken>()), Times.Once);
            _notifications.Verify(n => n.MarkAllReadAsync(3, It.IsAny<CancellationToken>()), Times.Once);
        }
    }
}
