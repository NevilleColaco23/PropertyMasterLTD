using PropertyMaster.Application.Common.Menus.DTO;

namespace PropertyMaster.Application.Common.Menus
{
    /// <summary>
    /// A menu can name a parent menu (parentMenuId) so it is shown inside the parent's dropdown while still
    /// having its own MenuPermissions row (e.g. each report under "Reports"): a user sees exactly the reports
    /// they have access to, all under the parent. When the user has no permission on the parent menu itself,
    /// the dropdown is still built from the parent's label, holding only the children they can see (the
    /// parent's own sub-items need access to the parent).
    /// </summary>
    public static class MenuNesting
    {
        public static List<GetMenuPermissionMappingListDTO> NestChildMenus(IList<GetMenuPermissionMappingListDTO> menus)
        {
            var byMenuId = menus
                .Where(m => m.MenuID != 0)
                .GroupBy(m => m.MenuID)
                .ToDictionary(g => g.Key, g => g.First());

            var result = new List<GetMenuPermissionMappingListDTO>();
            foreach (var menu in menus)
            {
                if (menu.parentMenuId is not int parentId || parentId == menu.MenuID)
                {
                    result.Add(menu);
                    continue;
                }

                if (!byMenuId.TryGetValue(parentId, out var parent))
                {
                    if (string.IsNullOrWhiteSpace(menu.parentLabel))
                    {
                        // Parent menu no longer exists: keep the child reachable as its own tab
                        result.Add(menu);
                        continue;
                    }

                    // The user can't see the parent itself: a dropdown with the parent's name, holding only children
                    parent = new GetMenuPermissionMappingListDTO
                    {
                        MenuID = parentId,
                        label = menu.parentLabel,
                        path = string.Empty,
                        order = menu.parentOrder ?? menu.order,
                        isVisible = true,
                        subItems = new List<SubMenuItemDTO>()
                    };
                    byMenuId[parentId] = parent;
                    result.Add(parent);
                }

                parent.subItems ??= new List<SubMenuItemDTO>();

                // A parent that was a plain link keeps that link as the first entry of its new dropdown
                if (parent.subItems.Count == 0 && !string.IsNullOrWhiteSpace(parent.path))
                    parent.subItems.Add(new SubMenuItemDTO { subLabel = parent.label, subPath = parent.path, subOrder = 0 });

                if (!parent.subItems.Any(s => s.subPath == menu.path))
                    parent.subItems.Add(new SubMenuItemDTO { subLabel = menu.label, subPath = menu.path, subOrder = menu.order });

                parent.hasDropdown = true;
            }

            return result;
        }
    }
}
