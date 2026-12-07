using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Application.Common.Menus;
using PropertyMaster.Application.Common.Menus.DTO;
using PropertyMaster.Application.Common.Messages;

namespace PropertyMaster.WebApi.API.V1
{
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/Messages")]
    public class MessagesController : Controller
    {
        private readonly IMediator _mediator;

        public MessagesController(IMediator mediator) => _mediator = mediator;

        [HttpGet("GetSnackbarmessages")]
        public async Task<ActionResult<IListResponseModel<GetMenuListDTO>>> GetSystemMessages([FromQuery] GetSystemMessagesForSnackbarQuery query)
            => Ok(await _mediator.Send(query));
    }
}
