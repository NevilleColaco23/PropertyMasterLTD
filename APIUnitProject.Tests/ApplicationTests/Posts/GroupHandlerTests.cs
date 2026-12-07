using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Groups.CreateGroup;
using PropertyMaster.Application.Groups.DeleteGroup;
using PropertyMaster.Application.Groups.GetGroupsList;
using PropertyMaster.Application.Groups.SetGroupMembers;
using PropertyMaster.Application.Groups.UpdateGroup;

namespace APIUnitProject.Tests.ApplicationTests.Posts
{
    public class GroupHandlerTests
    {
        private readonly TeamFeedFixture _feed = new();

        [Fact]
        public async Task List_ShowsOnlyTheSelectedPropertysGroups_WithMembers()
        {
            var groups = await new GetGroupsListQueryHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object)
                .Handle(new GetGroupsListQuery { PropertyId = TeamFeedFixture.Property }, default);

            var group = Assert.Single(groups);
            Assert.Equal("Front Desk", group.Name);
            Assert.Equal(new[] { "alice", "bob" }, group.Members.Select(m => m.UserName));
            Assert.True(group.IsMember);
        }

        [Fact]
        public async Task Create_PutsTheGroupInTheSelectedProperty()
        {
            await new CreateGroupCommandHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object)
                .Handle(new CreateGroupCommand { PropertyId = TeamFeedFixture.Property, Name = " Housekeeping " }, default);

            var group = _feed.Groups.Single(g => g.Id == 99);
            Assert.Equal(TeamFeedFixture.Property, group.PropertyId);
            Assert.Equal("Housekeeping", group.Name);
        }

        [Fact]
        public async Task UpdateAndDelete_OfAnotherPropertysGroup_AreNotFound()
        {
            Assert.False(await new UpdateGroupCommandHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object)
                .Handle(new UpdateGroupCommand { PropertyId = TeamFeedFixture.Property, Id = TeamFeedFixture.OtherPropertyGroup, Name = "x" }, default));
            Assert.False(await new DeleteGroupCommandHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object)
                .Handle(new DeleteGroupCommand { PropertyId = TeamFeedFixture.Property, Id = TeamFeedFixture.OtherPropertyGroup }, default));
        }

        [Fact]
        public async Task SetMembers_AcceptsOnlyPeopleOfTheProperty()
        {
            var handler = new SetGroupMembersCommandHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object);

            Assert.True(await handler.Handle(new SetGroupMembersCommand { PropertyId = TeamFeedFixture.Property, GroupId = TeamFeedFixture.FrontDesk, UserIds = new() { 3, 3, 1 } }, default));
            Assert.Equal(new[] { 3, 1 }, _feed.Groups.Single(g => g.Id == TeamFeedFixture.FrontDesk).MemberUserIds);

            await Assert.ThrowsAsync<InputValidationException>(() =>
                handler.Handle(new SetGroupMembersCommand { PropertyId = TeamFeedFixture.Property, GroupId = TeamFeedFixture.FrontDesk, UserIds = new() { 4 } }, default));
        }
    }
}
