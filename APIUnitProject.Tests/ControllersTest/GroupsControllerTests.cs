using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.Groups.CreateGroup;
using PropertyMaster.Application.Groups.DeleteGroup;
using PropertyMaster.Application.Groups.GetGroupsList;
using PropertyMaster.Application.Groups.SetGroupMembers;
using PropertyMaster.Application.Groups.UpdateGroup;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Infrastructure.API.V1;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    /// <summary>Changing groups needs "write" access to Group Master; the guest demo gets no members and changes nothing.</summary>
    public class GroupsControllerTests
    {
        private static readonly PageAccess ReadOnly = new(true, false);
        private readonly Mock<IMediator> _mediator = new();

        private GroupsController Controller(IPageAccessGuard guard, bool guest = false)
        {
            var controller = TestAccess.SignedIn(new GroupsController(_mediator.Object, guard), "7");
            if (guest) ((ClaimsIdentity)controller.User.Identity!).AddClaim(new Claim("role", "Guest"));
            controller.Request.Headers["X-Selected-Property"] = "3";
            return controller;
        }

        /// <summary>The real guard, for a user whose menu permission is "write".</summary>
        private static IPageAccessGuard RealGuard()
        {
            var menus = new Mock<IMenuPageAccess>();
            menus.Setup(m => m.ForUser(7, "group-master", It.IsAny<CancellationToken>())).ReturnsAsync(PageAccess.Full);
            return new PageAccessGuard(menus.Object, Mock.Of<ISystemAdminStore>());
        }

        private static async Task<List<IActionResult>> AllChanges(GroupsController c) => new()
        {
            (await c.Create(new CreateGroupCommand { Name = "A" })).Result!,
            await c.Update(5, new UpdateGroupCommand { Id = 5, Name = "B" }),
            await c.SetMembers(5, new SetGroupMembersCommand { GroupId = 5, UserIds = new() { 1 } }),
            await c.Delete(5)
        };

        private void NothingWasSent() => Assert.Empty(_mediator.Invocations);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task WithoutWriteAccess_EveryChangeIsRefused(bool canView)
        {
            var results = await AllChanges(Controller(TestAccess.Guard(canView ? ReadOnly : PageAccess.None).Object));

            Assert.All(results, r => Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(r).StatusCode));
            NothingWasSent();
        }

        [Fact]
        public async Task DemoGuest_CannotChangeGroups_EvenWithAWritePermission()
        {
            var results = await AllChanges(Controller(RealGuard(), guest: true));

            Assert.All(results, r => Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(r).StatusCode));
            NothingWasSent();
        }

        [Fact]
        public async Task WithWriteAccessToGroupMaster_ChangesAreSent_ForTheSelectedProperty()
        {
            _mediator.Setup(m => m.Send(It.IsAny<CreateGroupCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(9);
            _mediator.Setup(m => m.Send(It.IsAny<UpdateGroupCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _mediator.Setup(m => m.Send(It.IsAny<SetGroupMembersCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _mediator.Setup(m => m.Send(It.IsAny<DeleteGroupCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

            var results = await AllChanges(Controller(RealGuard()));

            Assert.Equal(9, Assert.IsType<OkObjectResult>(results[0]).Value);
            Assert.All(results.Skip(1), r => Assert.IsType<NoContentResult>(r));
            _mediator.Verify(m => m.Send(It.Is<CreateGroupCommand>(c => c.PropertyId == 3), It.IsAny<CancellationToken>()), Times.Once);
            _mediator.Verify(m => m.Send(It.Is<DeleteGroupCommand>(c => c.PropertyId == 3 && c.Id == 5), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(true, 0)]
        [InlineData(false, 1)]
        public async Task List_HasNoMembersForTheDemoGuest(bool guest, int members)
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetGroupsListQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(new List<GroupDto>
            {
                new() { Id = 1, Name = "Front desk", IsMember = true, Members = new() { new GroupMemberDto { Id = 2, UserName = "jane@example.com" } } }
            });

            var result = await Controller(TestAccess.Guard(PageAccess.None).Object, guest).GetList();

            var group = Assert.Single(Assert.IsType<List<GroupDto>>(Assert.IsType<OkObjectResult>(result.Result).Value));
            Assert.Equal("Front desk", group.Name);
            Assert.True(group.IsMember);
            Assert.Equal(members, group.Members.Count);
        }

        [Fact]
        public async Task Access_IsWhatTheGuardSays()
        {
            Assert.Equal(PageAccess.Full, Assert.IsType<OkObjectResult>((await Controller(RealGuard()).GetAccess()).Result).Value);
            Assert.Equal(PageAccess.None, Assert.IsType<OkObjectResult>((await Controller(RealGuard(), guest: true).GetAccess()).Result).Value);
        }
    }
}
