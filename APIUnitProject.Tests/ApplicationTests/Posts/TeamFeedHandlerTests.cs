using Moq;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Posts;
using PropertyMaster.Application.Posts.AcknowledgePost;
using PropertyMaster.Application.Posts.AddComment;
using PropertyMaster.Application.Posts.CreatePost;
using PropertyMaster.Application.Posts.DeletePost;
using PropertyMaster.Application.Posts.GetPostsList;
using PropertyMaster.Application.Posts.PostFiles;
using PropertyMaster.Domain.Posts;

namespace APIUnitProject.Tests.ApplicationTests.Posts
{
    public class TeamFeedHandlerTests
    {
        private readonly TeamFeedFixture _feed = new();

        private CreatePostCommandHandler CreateHandler() => new(_feed.UnitOfWork.Object, _feed.CurrentUser.Object, _feed.Files.Object);

        private Task<List<PostDto>> FeedOf(int userId, int propertyId = TeamFeedFixture.Property)
        {
            _feed.SignInAs(userId);
            return new GetPostsListQueryHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object)
                .Handle(new GetPostsListQuery { PropertyId = propertyId, Limit = 50 }, default);
        }

        [Fact]
        public async Task CreatePost_UsesTheSelectedPropertyAndTheSignedInUsersName()
        {
            var id = await CreateHandler().Handle(new CreatePostCommand { PropertyId = TeamFeedFixture.Property, Text = "  Hello @bob and @dave  " }, default);

            var post = _feed.Posts.Single(p => p.Id == id);
            Assert.Equal(TeamFeedFixture.Property, post.PropertyId);
            Assert.Equal(1, post.UserId);
            Assert.Equal("alice", post.AuthorName);
            Assert.Equal("Hello @bob and @dave", post.Text);
            Assert.Null(post.TargetGroupId);
            Assert.Equal(new[] { "bob" }, post.Mentions); // dave is in another property
        }

        [Fact]
        public async Task CreatePost_InAPropertyTheUserCannotAccess_IsRefused()
            => await Assert.ThrowsAsync<InputValidationException>(() =>
                CreateHandler().Handle(new CreatePostCommand { PropertyId = TeamFeedFixture.OtherProperty, Text = "hi" }, default));

        [Fact]
        public async Task CreatePost_ToOwnGroup_MentionsOnlyGroupMembers()
        {
            var id = await CreateHandler().Handle(new CreatePostCommand
            {
                PropertyId = TeamFeedFixture.Property, TargetGroupId = TeamFeedFixture.FrontDesk, Text = "@bob @carol shift change"
            }, default);

            var post = _feed.Posts.Single(p => p.Id == id);
            Assert.Equal(TeamFeedFixture.FrontDesk, post.TargetGroupId);
            Assert.Equal(new[] { "bob" }, post.Mentions);
        }

        [Theory]
        [InlineData(3, TeamFeedFixture.FrontDesk)]          // carol is not in Front Desk
        [InlineData(1, TeamFeedFixture.OtherPropertyGroup)] // alice is in it, but it belongs to another property
        public async Task CreatePost_ToAGroupTheAuthorCannotUse_IsRefused(int author, int groupId)
        {
            _feed.SignInAs(author);
            await Assert.ThrowsAsync<InputValidationException>(() => CreateHandler().Handle(new CreatePostCommand
            {
                PropertyId = TeamFeedFixture.Property, TargetGroupId = groupId, Text = "hi"
            }, default));
        }

        [Fact]
        public async Task CreatePost_AttachesTheAuthorsUploadsInOrder()
        {
            var files = new List<PostFileInfo> { new("b", "b.pdf", "application/pdf", 20), new("a", "a.jpg", "image/jpeg", 10) };
            _feed.Files.Setup(f => f.FindUnattachedAsync(It.IsAny<IReadOnlyCollection<string>>(), TeamFeedFixture.Property, 1, It.IsAny<CancellationToken>()))
                .ReturnsAsync(files);

            var id = await CreateHandler().Handle(new CreatePostCommand
            {
                PropertyId = TeamFeedFixture.Property, Text = "photos", AttachmentFileIds = new() { "a", "b" }
            }, default);

            Assert.Equal(new[] { "a", "b" }, _feed.Posts.Single(p => p.Id == id).Attachments.Select(a => a.FileId));
            _feed.Files.Verify(f => f.AttachAsync(It.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { "a", "b" })), id, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task CreatePost_WithSomeoneElsesOrUsedUpload_IsRefused()
        {
            _feed.Files.Setup(f => f.FindUnattachedAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<PostFileInfo>());

            await Assert.ThrowsAsync<InputValidationException>(() => CreateHandler().Handle(new CreatePostCommand
            {
                PropertyId = TeamFeedFixture.Property, Text = "x", AttachmentFileIds = new() { "not-mine" }
            }, default));
            Assert.Empty(_feed.Posts);
        }

        [Fact]
        public void CreatePost_Validator_LimitsTextAndAttachments()
        {
            var validator = new CreatePostCommandValidator();

            Assert.True(validator.Validate(new CreatePostCommand { Text = new string('a', 1000) }).IsValid);
            Assert.False(validator.Validate(new CreatePostCommand { Text = new string('a', 1001) }).IsValid);
            Assert.False(validator.Validate(new CreatePostCommand { Text = "  " }).IsValid);
            Assert.True(validator.Validate(new CreatePostCommand { Text = "", AttachmentFileIds = new() { "photo" } }).IsValid);
            Assert.False(validator.Validate(new CreatePostCommand { Text = "x", AttachmentFileIds = new() { "1", "2", "3", "4", "5" } }).IsValid);
        }

        [Fact]
        public async Task Feed_ShowsPropertyPostsAndOwnGroupsOnly()
        {
            _feed.AddPost(1, 2, TeamFeedFixture.Property);                              // bob, everyone
            _feed.AddPost(2, 2, TeamFeedFixture.Property, TeamFeedFixture.FrontDesk);   // bob, Front Desk
            _feed.AddPost(3, 4, TeamFeedFixture.OtherProperty);                         // dave, other property

            var carol = await FeedOf(3);
            var alice = await FeedOf(1);

            Assert.Equal(new[] { 1 }, carol.Select(p => p.Id));
            Assert.Equal(new[] { 1, 2 }, alice.Select(p => p.Id));
            Assert.Equal("Front Desk", alice.Single(p => p.Id == 2).TargetGroupName);
            Assert.False(alice.Single(p => p.Id == 1).IsMine);
        }

        [Fact]
        public async Task Comment_OnAPostTheUserCannotSee_IsNotFound()
        {
            _feed.AddPost(1, 1, TeamFeedFixture.Property, TeamFeedFixture.FrontDesk);
            _feed.SignInAs(3);

            await Assert.ThrowsAsync<EntityNotFoundException>(() => new AddCommentCommandHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object)
                .Handle(new AddCommentCommand { PropertyId = TeamFeedFixture.Property, PostId = 1, Text = "hi" }, default));
        }

        [Fact]
        public async Task Comment_UsesTheSignedInUserAndRecordsMentions()
        {
            var post = _feed.AddPost(1, 1, TeamFeedFixture.Property);
            _feed.SignInAs(2);

            await new AddCommentCommandHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object)
                .Handle(new AddCommentCommand { PropertyId = TeamFeedFixture.Property, PostId = 1, Text = "on it @alice" }, default);

            var comment = Assert.Single(post.Comments);
            Assert.Equal("bob", comment.AuthorName);
            Assert.Equal(new[] { "alice" }, comment.Mentions);
        }

        [Fact]
        public async Task Acknowledge_IsRecordedOncePerUser_AndOnlyForVisiblePosts()
        {
            var post = _feed.AddPost(1, 1, TeamFeedFixture.Property);
            var handler = new AcknowledgePostCommandHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object);
            _feed.SignInAs(2);

            await handler.Handle(new AcknowledgePostCommand { PropertyId = TeamFeedFixture.Property, PostId = 1 }, default);
            await handler.Handle(new AcknowledgePostCommand { PropertyId = TeamFeedFixture.Property, PostId = 1 }, default);

            Assert.Equal("bob", Assert.Single(post.Acknowledgements).UserName);

            _feed.SignInAs(4);
            await Assert.ThrowsAsync<EntityNotFoundException>(() =>
                handler.Handle(new AcknowledgePostCommand { PropertyId = TeamFeedFixture.OtherProperty, PostId = 1 }, default));
        }

        [Fact]
        public async Task Delete_ByTheAuthor_RemovesThePostAndItsFiles()
        {
            var post = _feed.AddPost(1, 1, TeamFeedFixture.Property);

            await new DeletePostCommandHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object, _feed.Files.Object)
                .Handle(new DeletePostCommand { Id = 1 }, default);

            _feed.PostsRepo.Verify(r => r.Remove(post), Times.Once);
            _feed.Files.Verify(f => f.DeleteForPostAsync(1, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Delete_BySomeoneElse_IsNotFound()
        {
            _feed.AddPost(1, 1, TeamFeedFixture.Property);
            _feed.SignInAs(2);

            await Assert.ThrowsAsync<EntityNotFoundException>(() =>
                new DeletePostCommandHandler(_feed.UnitOfWork.Object, _feed.CurrentUser.Object, _feed.Files.Object)
                    .Handle(new DeletePostCommand { Id = 1 }, default));
        }

        [Fact]
        public async Task File_IsServedOnlyToPeopleWhoCanSeeThePost()
        {
            var post = _feed.AddPost(1, 1, TeamFeedFixture.Property, TeamFeedFixture.FrontDesk);
            post.Attachments.Add(new PostAttachment { FileId = "f1", FileName = "a.jpg", ContentType = "image/jpeg" });
            _feed.Files.Setup(f => f.GetAsync("f1", 1, It.IsAny<CancellationToken>())).ReturnsAsync(new PostFileContent("a.jpg", "image/jpeg", new byte[] { 1 }));
            var handler = new PostFileHandlers(_feed.UnitOfWork.Object, _feed.CurrentUser.Object, _feed.Files.Object);

            _feed.SignInAs(2);
            Assert.Equal("a.jpg", (await handler.Handle(new GetPostFileQuery(TeamFeedFixture.Property, 1, "f1"), default)).FileName);

            _feed.SignInAs(3);
            await Assert.ThrowsAsync<EntityNotFoundException>(() => handler.Handle(new GetPostFileQuery(TeamFeedFixture.Property, 1, "f1"), default));
        }

        [Fact]
        public async Task Upload_RejectsFilesThatAreNotPhotosOrPdfs()
        {
            var handler = new PostFileHandlers(_feed.UnitOfWork.Object, _feed.CurrentUser.Object, _feed.Files.Object);

            await Assert.ThrowsAsync<InputValidationException>(() =>
                handler.Handle(new UploadPostFileCommand(TeamFeedFixture.Property, "evil.html", "<html>"u8.ToArray()), default));
            _feed.Files.Verify(f => f.AddAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
