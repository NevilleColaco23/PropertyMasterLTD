using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.StaffMaster;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    /// <summary>Signed-in requests, page access and property scopes for controller tests.</summary>
    internal static class TestAccess
    {
        /// <summary>Gives the controller a request signed in with the given "sub" claim (as the JWT arrives).</summary>
        public static T SignedIn<T>(T controller, string sub = "1") where T : ControllerBase
        {
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", sub) }, "test")) }
            };
            return controller;
        }

        /// <summary>A page-access guard that answers the given access for every page.</summary>
        public static Mock<IPageAccessGuard> Guard(PageAccess access)
        {
            var guard = new Mock<IPageAccessGuard>();
            guard.Setup(g => g.ForAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                 .ReturnsAsync(access);
            return guard;
        }

        /// <summary>Staff Master's own access rule, answering the same for every user.</summary>
        public static IStaffMasterAccess StaffPage(bool canView)
        {
            var staff = new Mock<IStaffMasterAccess>();
            staff.Setup(s => s.ForUser(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(new StaffAccess(canView, false, false, Array.Empty<int>()));
            return staff.Object;
        }

        /// <summary>A property scope that allows the given properties.</summary>
        public static Mock<IUserPropertyScope> Scope(params int[] allowed)
        {
            var scope = new Mock<IUserPropertyScope>();
            scope.Setup(s => s.PropertyIdsAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                 .ReturnsAsync(allowed);
            return scope;
        }
    }
}
