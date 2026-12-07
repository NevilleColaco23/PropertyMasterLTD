using Moq;
using PropertyMaster.Application.Posts;
using PropertyMaster.Application.Posts.GetFeedPeople;
using PropertyMaster.Application.Posts.GetPostsList;
using PropertyMaster.Application.StaffMaster;
using PropertyMaster.Domain.Posts;

namespace APIUnitProject.Tests.ApplicationTests.Posts
{
    /// <summary>People linked to a staff record show in the Team Feed with their real name and position.</summary>
    public class TeamFeedStaffTests
    {
        private readonly TeamFeedFixture _feed = new();
        private readonly Mock<IStaffDirectory> _staff = new();

        public TeamFeedStaffTests()
        {
            // bob (user 2) is Bob Stone, Night Auditor; alice and carol have no staff record
            _staff.Setup(s => s.ForUsersAsync(It.IsAny<IEnumerable<int>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((IEnumerable<int> ids, CancellationToken _) =>
                    ids.Contains(2)
                        ? new Dictionary<int, StaffProfile> { [2] = new(7, "Bob Stone", "Night Auditor", "Front Office") }
                        : new Dictionary<int, StaffProfile>());
        }

        [Fact]
        public async Task People_CarryTheLinkedStaffNameAndPosition()
        {
            _feed.SignInAs(1);
            var people = await new GetFeedPeopleQueryHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object, _staff.Object)
                .Handle(new GetFeedPeopleQuery { PropertyId = TeamFeedFixture.Property }, default);

            var bob = people.Single(p => p.Id == 2);
            Assert.Equal("Bob Stone", bob.FullName);
            Assert.Equal("Night Auditor", bob.Position);
            Assert.Null(people.Single(p => p.Id == 3).FullName);
        }

        [Fact]
        public async Task People_WorkWithoutAStaffDirectory()
        {
            _feed.SignInAs(1);
            var people = await new GetFeedPeopleQueryHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object)
                .Handle(new GetFeedPeopleQuery { PropertyId = TeamFeedFixture.Property }, default);

            Assert.All(people, p => Assert.Null(p.FullName));
        }

        [Fact]
        public async Task Posts_AndComments_ShowTheAuthorsStaffName()
        {
            var post = _feed.AddPost(1, authorId: 2, TeamFeedFixture.Property);
            post.Comments.Add(new PostComment { Id = 1, UserId = 1, AuthorName = "alice", Text = "ok" });
            post.Comments.Add(new PostComment { Id = 2, UserId = 2, AuthorName = "bob", Text = "thanks" });

            _feed.SignInAs(1);
            var dto = (await new GetPostsListQueryHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object, _staff.Object)
                .Handle(new GetPostsListQuery { PropertyId = TeamFeedFixture.Property, Limit = 50 }, default)).Single();

            Assert.Equal("Bob Stone", dto.AuthorFullName);
            Assert.Equal("Night Auditor", dto.AuthorPosition);
            Assert.Null(dto.Comments[0].AuthorFullName);
            Assert.Equal("Bob Stone", dto.Comments[1].AuthorFullName);
        }
    }
}
