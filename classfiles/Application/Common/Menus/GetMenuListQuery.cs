using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using System.Data;
using PropertyMaster.Application.Common.Menus.MenuQueries;
using PropertyMaster.Application.Common.Menus.DTO;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.UserAccounts;

namespace PropertyMaster.Application.Common.Menus
{
    public class GetMenuListQuery : ListQueryModel<GetMenuPermissionMappingListDTO>
    {
        /// <summary>Set by the controller from the signed-in user's token; a value sent by the client is overwritten.</summary>
        public int userId { get; set; }
    }

    public class GetMenuListQueryHandler : IRequestHandler<GetMenuListQuery, IListResponseModel<GetMenuPermissionMappingListDTO>>
    {
        private readonly IUnitOfWork _unitOfWork;

        private readonly ISystemAdminStore? _systemAdmins;
        private readonly TimeProvider? _clock;

        public GetMenuListQueryHandler(IUnitOfWork unitOfWork, ISystemAdminStore? systemAdmins = null, TimeProvider? clock = null)
        {
            _unitOfWork = unitOfWork;
            _systemAdmins = systemAdmins;
            _clock = clock;
        }

        public async Task<IListResponseModel<GetMenuPermissionMappingListDTO>> Handle(GetMenuListQuery request,
            CancellationToken cancellationToken)
        {
            DataTable templateTable = new();

            var menuList = _unitOfWork.MenuPermissions?.GetListBy<GetMenuPermissionMappingListDTO>(MongoCollections.MenuPermissionsCollection
            ,new GetMenuListQueryByUserId(request.userId, await MenuPermissionRule.AsOfAsync(_systemAdmins, _clock, request.userId, cancellationToken)));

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
