using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.Posts;
using PropertyMaster.Application.Posts.GetFeedPeople;
using PropertyMaster.Application.Posts.GetPostsList;
using PropertyMaster.Application.Posts.PostFiles;
using PropertyMaster.Infrastructure.API.V1;
using Xunit;

namespace APIUnitProject.Tests.ControllersTest
{
    public class GuestTeamFeedTests
    {
        private readonly Mock<IMediator> _mediator = new();

        private PostsController Controller(string selectedProperty, bool guest)
        {
            var http = new DefaultHttpContext();
            http.Request.Headers["X-Selected-Property"] = selectedProperty;
            if (guest)
                http.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "Guest") }, "test"));
            return new PostsController(_mediator.Object) { ControllerContext = new ControllerContext { HttpContext = http } };
        }

        [Theory]
        [InlineData("-1", -1)]
        [InlineData("7", 7)]
        [InlineData("0", null)]
        [InlineData("abc", null)]
        public async Task GetList_PassesTheSelectedProperty_IncludingTheDemoProperty(string header, int? expected)
        {
            await Controller(header, guest: false).GetList();

            _mediator.Verify(m => m.Send(It.Is<GetPostsListQuery>(q => q.PropertyId == expected), It.IsAny<CancellationToken>()));
        }

        [Fact]
        public async Task Guest_GetsNoPeople()
        {
            var result = await Controller("-1", guest: true).GetPeople();

            var ok = Assert.IsType<OkObjectResult>(result.Result);
            Assert.Empty(Assert.IsType<List<FeedMember>>(ok.Value));
            _mediator.Verify(m => m.Send(It.IsAny<GetFeedPeopleQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Guest_CannotUploadFiles()
        {
            var file = new FormFile(new MemoryStream(new byte[] { 1 }), 0, 1, "file", "a.png");

            var result = await Controller("-1", guest: true).UploadFile(file, CancellationToken.None);

            Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result.Result).StatusCode);
            _mediator.Verify(m => m.Send(It.IsAny<UploadPostFileCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
