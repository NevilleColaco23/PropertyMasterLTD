namespace PropertyMaster.Application.Common.Menus.DTO
{
    public class GetMenuPermissionMappingListDTO
    {
        public int Id { get; set; }
        public string label { get; set; }
        public string path { get; set; }
        public int order { get; set; }
        public string accessLevel { get; set; }
        public bool hasDropdown { get; set; }
        public List<SubMenuItemDTO> subItems { get; set; }
        public bool isVisible { get; set; }
        public int MenuID { get; set; }
        /// <summary>When set, this menu is shown inside that parent menu's dropdown (see MenuNesting).</summary>
        public int? parentMenuId { get; set; }
        /// <summary>Label and order of the parent menu, used to build its dropdown when the user cannot see the parent itself.</summary>
        public string? parentLabel { get; set; }
        public int? parentOrder { get; set; }
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public PropertyMaster.Domain.Property.Property property { get; set; }
    }

    public class SubMenuItemDTO
    {
        public string subLabel { get; set; }
        public string subPath { get; set; }
        public int subOrder { get; set; } = 0; // Priority for sorting sub-items
    }
}
