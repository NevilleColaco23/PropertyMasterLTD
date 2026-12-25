using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.Menus.MenuQueries;
using System.Data;
using PropertyMaster.Application.Common.Menus.DTO;
using PropertyMaster.Application.Common.MenuPermissions;

namespace PropertyMaster.Application.Common.Menus
{
    public class GetInitialDataForLandingPageQuery : ListQueryModel<GetMenuPermissionMappingListDTO>
    {
        /// <summary>Set by the controller from the signed-in user's token; a value sent by the client is overwritten.</summary>
        public int userId { get; set; }
    }

    public class GetInitialDataForLandingPageQueryHandler : IRequestHandler<GetInitialDataForLandingPageQuery, IListResponseModel<GetMenuPermissionMappingListDTO>>
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly PropertyMaster.Application.UserAccounts.ISystemAdminStore? _systemAdmins;
        private readonly TimeProvider? _clock;

        public GetInitialDataForLandingPageQueryHandler(IUnitOfWork unitOfWork,
            PropertyMaster.Application.UserAccounts.ISystemAdminStore? systemAdmins = null, TimeProvider? clock = null)
        {
            _unitOfWork = unitOfWork;
            _systemAdmins = systemAdmins;
            _clock = clock;
        }

        public async Task<IListResponseModel<GetMenuPermissionMappingListDTO>> Handle(GetInitialDataForLandingPageQuery request,
            CancellationToken cancellationToken)
        {
            DataTable templateTable = new();

            var menuList = _unitOfWork.MenuPermissions?.GetListBy<GetMenuPermissionMappingListDTO>(MongoCollections.MenuPermissionsCollection
            , new GetMenuListQueryByUserId(request.userId, await MenuPermissionRule.AsOfAsync(_systemAdmins, _clock, request.userId, cancellationToken)));

            // System-admin-only menus (User Account Master) are hidden from everyone else, whatever Menu Access Mapping says
            if (menuList != null && menuList.Any(m => PropertyMaster.Application.UserAccounts.SystemAdminMenus.IsAdminOnly(m.path))
                && !(_systemAdmins != null && await _systemAdmins.IsSystemAdminAsync(request.userId, cancellationToken)))
            {
                menuList = menuList.Where(m => !PropertyMaster.Application.UserAccounts.SystemAdminMenus.IsAdminOnly(m.path)).ToList();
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
