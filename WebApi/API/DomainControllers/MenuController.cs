using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Application.Common.Menus;
using PropertyMaster.Application.Common.Menus.DTO;

namespace PropertyMaster.WebApi.API.DomainControllers
{
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiVersion}/menu")]
    public class MenuController : ControllerBase
    {
        private readonly IMediator _mediator;

        public MenuController(IMediator mediator) => _mediator = mediator;

        [HttpGet("GetListByUserId")]
        public async Task<ActionResult<IListResponseModel<GetMenuListDTO>>> GetListByUserId([FromQuery] GetMenuListQuery query)
            =>      Ok(await _mediator.Send(query));

        [HttpGet("GetinitialData")]
        public async Task<ActionResult<IListResponseModel<GetMenuListDTO>>> GetinitialData([FromQuery] GetInitialDataForLandingPageQuery query)
            => Ok(await _mediator.Send(query));

        [HttpGet("getall")]
        public async Task<ActionResult<IListResponseModel<GetAllMenusDTO>>> GetAllMenus([FromQuery] GetAllMenusQuery query)
            => Ok(await _mediator.Send(query));
    }
}
