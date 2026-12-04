using MyWarehouse.Application.Common.Dependencies.DataAccess.Repositories.Common;
using MyWarehouse.Application.Common.Dependencies.DataAccess;
using MyWarehouse.Application.Common.Menus.MenuQueries;
using System.Data;
using MyWarehouse.Application.Common.Menus.DTO;

namespace MyWarehouse.Application.Common.Menus
{
    public class GetInitialDataForLandingPageQuery : ListQueryModel<GetMenuPermissionMappingListDTO>
    {
        public int userId { get; init; }
    }

    public class GetInitialDataForLandingPageQueryHandler : IRequestHandler<GetInitialDataForLandingPageQuery, IListResponseModel<GetMenuPermissionMappingListDTO>>
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly MyWarehouse.Application.UserAccounts.ISystemAdminStore? _systemAdmins;

        public GetInitialDataForLandingPageQueryHandler(IUnitOfWork unitOfWork,
            MyWarehouse.Application.UserAccounts.ISystemAdminStore? systemAdmins = null)
        {
            _unitOfWork = unitOfWork;
            _systemAdmins = systemAdmins;
        }

        public async Task<IListResponseModel<GetMenuPermissionMappingListDTO>> Handle(GetInitialDataForLandingPageQuery request,
            CancellationToken cancellationToken)
        {
            DataTable templateTable = new();

            var menuList = _unitOfWork.MenuPermissions?.GetListBy<GetMenuPermissionMappingListDTO>(MongoCollections.MenuPermissionsCollection
            , new GetMenuListQueryByUserId(request.userId));

            // System-admin-only menus (User Account Master) are hidden from everyone else, whatever Menu Access Mapping says
            if (menuList != null && menuList.Any(m => MyWarehouse.Application.UserAccounts.SystemAdminMenus.IsAdminOnly(m.path))
                && !(_systemAdmins != null && await _systemAdmins.IsSystemAdminAsync(request.userId, cancellationToken)))
            {
                menuList = menuList.Where(m => !MyWarehouse.Application.UserAccounts.SystemAdminMenus.IsAdminOnly(m.path)).ToList();
            }

            var response = new ListResponseModel<GetMenuPermissionMappingListDTO>
            {
                PageIndex = 1,
                PageSize = request.PageSize,
                PageCount = 1,
                RowCount = 1,
                ActiveFilter = request.Filter,
                ActiveOrderBy = request.OrderBy,
                FirstRowOnPage = 1,
                LastRowOnPage = 1,
                Results = MenuNesting.NestChildMenus(menuList ?? new List<GetMenuPermissionMappingListDTO>())
            };

            return await Task.FromResult(response);
        }
    }

}
