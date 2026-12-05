using PropertyMaster.Application.Common.Menus;
using PropertyMaster.Application.Common.Menus.DTO;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class MenuNestingTests
    {
        private static GetMenuPermissionMappingListDTO Menu(int id, string label, string path, int order = 0, int? parentId = null,
            List<SubMenuItemDTO>? subItems = null) => new()
        {
            MenuID = id, label = label, path = path, order = order, parentMenuId = parentId,
            hasDropdown = subItems?.Count > 0, subItems = subItems ?? new List<SubMenuItemDTO>(), isVisible = true
        };

        [Fact]
        public void ChildMenus_AreMovedIntoTheirParentsDropdown()
        {
            var reports = Menu(10, "Reports", "/propertyLanding/bookingsReport", 5,
                subItems: new() { new SubMenuItemDTO { subLabel = "Bookings report", subPath = "/propertyLanding/bookingsReport", subOrder = 1 } });
            var menus = new List<GetMenuPermissionMappingListDTO>
            {
                Menu(1, "Home", "/propertyLanding/home", 1),
                reports,
                Menu(11, "Revenue", "/propertyLanding/reports/revenue", 6, parentId: 10),
                Menu(12, "Occupancy", "/propertyLanding/reports/occupancy", 7, parentId: 10),
            };

            var result = MenuNesting.NestChildMenus(menus);

            Assert.Equal(new[] { "Home", "Reports" }, result.Select(m => m.label));
            Assert.True(reports.hasDropdown);
            Assert.Equal(new[] { "Bookings report", "Revenue", "Occupancy" }, reports.subItems.Select(s => s.subLabel));
            Assert.Equal(6, reports.subItems[1].subOrder);
        }

        [Fact]
        public void ParentThatWasAPlainLink_KeepsItsOwnLinkAsFirstDropdownEntry()
        {
            var reports = Menu(10, "Reports", "/propertyLanding/bookingsReport", 5);

            MenuNesting.NestChildMenus(new List<GetMenuPermissionMappingListDTO>
            {
                reports,
                Menu(11, "Revenue", "/propertyLanding/reports/revenue", 6, parentId: 10),
            });

            Assert.True(reports.hasDropdown);
            Assert.Equal(new[] { "/propertyLanding/bookingsReport", "/propertyLanding/reports/revenue" }, reports.subItems.Select(s => s.subPath));
        }

        [Fact]
        public void ChildrenWhoseParentTheUserHasNoPermissionOn_AreStillGroupedUnderTheParentsName()
        {
            GetMenuPermissionMappingListDTO Report(int id, string label, int order)
            {
                var m = Menu(id, label, $"/propertyLanding/reports/{label.ToLower()}", order, parentId: 10);
                m.parentLabel = "Reports";
                m.parentOrder = 5;
                return m;
            }

            var result = MenuNesting.NestChildMenus(new List<GetMenuPermissionMappingListDTO>
            {
                Menu(1, "Home", "/propertyLanding/home", 1),
                Report(11, "Revenue", 6),
                Menu(2, "Settings", "/propertyLanding/settings", 9),
                Report(12, "Occupancy", 7),
            });

            Assert.Equal(new[] { "Home", "Reports", "Settings" }, result.Select(m => m.label));
            var reports = result[1];
            Assert.True(reports.hasDropdown);
            Assert.Equal(5, reports.order);
            // Only the reports the user has; not the parent's own link, which needs access to the parent
            Assert.Equal(new[] { "Revenue", "Occupancy" }, reports.subItems.Select(s => s.subLabel));
        }

        [Fact]
        public void ChildWhoseParentMenuNoLongerExists_StaysTopLevel()
        {
            var result = MenuNesting.NestChildMenus(new List<GetMenuPermissionMappingListDTO>
            {
                Menu(1, "Home", "/propertyLanding/home", 1),
                Menu(11, "Revenue", "/propertyLanding/reports/revenue", 6, parentId: 10),
            });

            Assert.Equal(new[] { "Home", "Revenue" }, result.Select(m => m.label));
        }

        [Fact]
        public void ChildIsNotAddedTwice_WhenParentAlreadyHasThatPathAsSubItem()
        {
            var reports = Menu(10, "Reports", "", 5,
                subItems: new() { new SubMenuItemDTO { subLabel = "Revenue", subPath = "/propertyLanding/reports/revenue", subOrder = 1 } });

            MenuNesting.NestChildMenus(new List<GetMenuPermissionMappingListDTO>
            {
                reports,
                Menu(11, "Revenue", "/propertyLanding/reports/revenue", 6, parentId: 10),
            });

            Assert.Single(reports.subItems);
        }
    }
}
