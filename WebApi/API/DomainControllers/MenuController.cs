using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Application.Common.Menus;
using PropertyMaster.Application.Common.Menus.DTO;
using PropertyMaster.WebApi.API.V1;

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

        /// <summary>The signed-in user's menu. A userId in the request is ignored: the user comes from the token.</summary>
        [HttpGet("GetListByUserId")]
        public async Task<ActionResult<IListResponseModel<GetMenuListDTO>>> GetListByUserId([FromQuery] GetMenuListQuery query)
        {
            query.userId = this.ActingUserId(0);
            return Ok(await _mediator.Send(query));
        }

        /// <summary>The signed-in user's menu for the app shell. A userId in the request is ignored, as above.</summary>
        [HttpGet("GetinitialData")]
        public async Task<ActionResult<IListResponseModel<GetMenuListDTO>>> GetinitialData([FromQuery] GetInitialDataForLandingPageQuery query)
        {
            query.userId = this.ActingUserId(0);
            return Ok(await _mediator.Send(query));
        }

        [HttpGet("getall")]
        public async Task<ActionResult<IListResponseModel<GetAllMenusDTO>>> GetAllMenus([FromQuery] GetAllMenusQuery query)
            => Ok(await _mediator.Send(query));
    }
}
