using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Posts;
using PropertyMaster.Domain.Posts;

namespace APIUnitProject.Tests.ApplicationTests.Posts
{
    public class TeamFeedAccessTests
    {
        private readonly TeamFeedFixture _feed = new();

        private Task<FeedViewer> Viewer(int userId, int? propertyId = TeamFeedFixture.Property)
        {
            _feed.SignInAs(userId);
            return TeamFeedAccess.ResolveViewerAsync(_feed.UnitOfWork.Object, _feed.CurrentUser.Object, propertyId);
        }

        [Fact]
        public async Task Viewer_HasOnlyTheirGroupsOfThatProperty()
        {
            var alice = await Viewer(1);

            Assert.Equal(new[] { TeamFeedFixture.FrontDesk }, alice.GroupIds);
            Assert.Equal("alice", alice.UserName);
        }

        [Fact]
        public async Task Viewer_WithoutAccessToTheProperty_IsRefused()
            => await Assert.ThrowsAsync<InputValidationException>(() => Viewer(4, TeamFeedFixture.Property));

        [Fact]
        public async Task Viewer_WithInactiveAccess_IsRefused()
        {
            _feed.AddUser(5, "erin", TeamFeedFixture.Property, active: false);
            await Assert.ThrowsAsync<InputValidationException>(() => Viewer(5));
        }

        [Fact]
        public async Task Viewer_WithNoPropertySelected_IsRefused()
            => await Assert.ThrowsAsync<InputValidationException>(() => Viewer(1, null));

        [Fact]
        public async Task PropertyPost_IsSeenByEveryoneInTheProperty_AndNobodyElse()
        {
            var post = new Post { UserId = 1, PropertyId = TeamFeedFixture.Property };

            Assert.True((await Viewer(2)).CanSee(post));
            Assert.True((await Viewer(3)).CanSee(post));
            Assert.False((await Viewer(4, TeamFeedFixture.OtherProperty)).CanSee(post));
        }

        [Fact]
        public async Task GroupPost_IsSeenByGroupMembersAndTheAuthorOnly()
        {
            var post = new Post { UserId = 1, PropertyId = TeamFeedFixture.Property, TargetGroupId = TeamFeedFixture.FrontDesk };

            Assert.True((await Viewer(1)).CanSee(post));
            Assert.True((await Viewer(2)).CanSee(post));
            Assert.False((await Viewer(3)).CanSee(post));
        }

        [Fact]
        public async Task OldPostWithoutProperty_IsSeenByNobody()
            => Assert.False((await Viewer(1)).CanSee(new Post { UserId = 1, PropertyId = 0 }));

        [Fact]
        public void Mentions_AreOnlyRecordedForPeopleInTheAudience()
        {
            var audience = new[] { new FeedMember(2, "bob", "bobby"), new FeedMember(3, "Carol Smith", null) };

            var mentions = TeamFeedAccess.ResolveMentions("Hi @BOB, @Carol Smith. and @dave, see bob@example.com", audience);

            Assert.Equal(new[] { "bob", "Carol Smith" }, mentions);
        }

        [Fact]
        public void Mentions_MatchAliasesAndNotLongerNames()
        {
            var audience = new[] { new FeedMember(2, "bob", "bobby"), new FeedMember(3, "jo", null) };

            Assert.Equal(new[] { "bob" }, TeamFeedAccess.ResolveMentions("thanks @bobby and @john", audience));
        }

        [Fact]
        public async Task GroupAudience_IsTheGroupsMembers()
        {
            var audience = await TeamFeedAccess.AudienceAsync(_feed.UnitOfWork.Object, TeamFeedFixture.Property, TeamFeedFixture.FrontDesk);

            Assert.Equal(new[] { "alice", "bob" }, audience.Select(m => m.UserName).OrderBy(n => n));
        }
    }
}
