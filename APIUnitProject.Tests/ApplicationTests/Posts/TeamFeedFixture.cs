using System.Linq.Expressions;
using Moq;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.Posts;
using PropertyMaster.Domain.Groups;
using PropertyMaster.Domain.Posts;
using PropertyMaster.Domain.Users;
using UserEntity = PropertyMaster.Domain.Users.Users;

namespace APIUnitProject.Tests.ApplicationTests.Posts
{
    /// <summary>
    /// An in-memory Team Feed: users with property access, groups and posts behind mocked repositories.
    /// Property 1 has alice (author), bob and carol; property 2 has dave. Alice and bob are in group 10 ("Front Desk") of property 1.
    /// </summary>
    public class TeamFeedFixture
    {
        public const int Property = 1;
        public const int OtherProperty = 2;
        public const int FrontDesk = 10;
        public const int OtherPropertyGroup = 20;

        public List<UserEntity> Users { get; } = new();
        public List<Group> Groups { get; } = new();
        public List<Post> Posts { get; } = new();

        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public Mock<IPostsRepository> PostsRepo { get; } = new();
        public Mock<IPostFileStore> Files { get; } = new();
        public Mock<ICurrentUserService> CurrentUser { get; } = new();

        public TeamFeedFixture()
        {
            AddUser(1, "alice", Property);
            AddUser(2, "bob", Property);
            AddUser(3, "carol", Property);
            AddUser(4, "dave", OtherProperty);

            Groups.Add(new Group("Front Desk", "") { Id = FrontDesk, PropertyId = Property, MemberUserIds = new() { 1, 2 } });
            Groups.Add(new Group("Elsewhere", "") { Id = OtherPropertyGroup, PropertyId = OtherProperty, MemberUserIds = new() { 4, 1 } });

            var users = new Mock<IUsersRepository>();
            users.Setup(r => r.GetByIdAsync(It.IsAny<int>())).ReturnsAsync((int id) => Users.FirstOrDefault(u => u.Id == id));
            users.Setup(r => r.GetFiltered(It.IsAny<Expression<Func<UserEntity, bool>>>(), It.IsAny<bool>()))
                .ReturnsAsync((Expression<Func<UserEntity, bool>> filter, bool _) => Users.Where(filter.Compile()).ToList());

            var groups = new Mock<IGroupRepository>();
            groups.Setup(r => r.GetByIdAsync(It.IsAny<int>())).ReturnsAsync((int id) => Groups.FirstOrDefault(g => g.Id == id));
            groups.Setup(r => r.GetByPropertyAsync(It.IsAny<int>())).ReturnsAsync((int p) => Groups.Where(g => g.PropertyId == p).ToList());
            groups.Setup(r => r.Update(It.IsAny<Group>(), It.IsAny<CancellationToken>())).ReturnsAsync((Group g, CancellationToken _) => g);
            groups.Setup(r => r.Add(It.IsAny<Group>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Group g, CancellationToken _) => { g.Id = 99; Groups.Add(g); return g; });

            PostsRepo.Setup(r => r.GetByIdAsync(It.IsAny<int>())).ReturnsAsync((int id) => Posts.FirstOrDefault(p => p.Id == id));
            PostsRepo.Setup(r => r.Update(It.IsAny<Post>(), It.IsAny<CancellationToken>())).ReturnsAsync((Post p, CancellationToken _) => p);
            PostsRepo.Setup(r => r.Add(It.IsAny<Post>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Post p, CancellationToken _) => { p.Id = 500 + Posts.Count; Posts.Add(p); return p; });
            // Same rule as the Mongo query: property, then whole-property / own / the user's groups
            PostsRepo.Setup(r => r.GetFeedAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<int>()))
                .ReturnsAsync((int prop, int user, IReadOnlyCollection<int> groupIds, int limit) => Posts
                    .Where(p => p.PropertyId == prop && (p.TargetGroupId == null || p.UserId == user || groupIds.Contains(p.TargetGroupId.Value)))
                    .OrderByDescending(p => p.CreatedAt).Take(limit).ToList());

            UnitOfWork.Setup(u => u.Users).Returns(users.Object);
            UnitOfWork.Setup(u => u.Groups).Returns(groups.Object);
            UnitOfWork.Setup(u => u.Posts).Returns(PostsRepo.Object);

            SignInAs(1);
        }

        public UserEntity AddUser(int id, string name, int propertyId, bool active = true)
        {
            var user = new UserEntity(name, $"{name}@example.com", "P@ssw0rd", "1234567890")
            {
                Id = id,
                EmailConfirmed = true,
                PropertyAccessList = new List<PropertyAccessList> { new() { Id = propertyId, IsActive = active } }
            };
            Users.Add(user);
            return user;
        }

        public void SignInAs(int userId) => CurrentUser.Setup(s => s.UserId).Returns(userId.ToString());

        public Post AddPost(int id, int authorId, int propertyId, int? groupId = null)
        {
            var post = new Post(authorId, Users.First(u => u.Id == authorId).UserName, $"post {id}")
            {
                Id = id,
                PropertyId = propertyId,
                TargetGroupId = groupId,
                CreatedAt = DateTime.UtcNow.AddMinutes(-id)
            };
            Posts.Add(post);
            return post;
        }
    }
}
