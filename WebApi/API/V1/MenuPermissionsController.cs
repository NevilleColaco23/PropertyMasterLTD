using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.UserActivity.Attributes;

namespace PropertyMaster.WebApi.API.V1
{
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiVersion}/menupermissions")]
    /// <summary>
    /// Menu Access Mapping: who may open which menu. Only system admins and users whose Menu Access Mapping menu
    /// permission allows it may use this API ("read" to see the permissions, "write" to change them); the guest demo
    /// login never. Without this anyone signed in could grant themselves any menu.
    /// </summary>
    public class MenuPermissionsController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly IPageAccessGuard _pageAccess;

        public MenuPermissionsController(IMediator mediator, IPageAccessGuard pageAccess)
        {
            _mediator = mediator;
            _pageAccess = pageAccess;
        }

        private Task<PageAccess> Access() =>
            _pageAccess.ForAsync(User, this.ActingUserId(0), AppPages.MenuAccessMapping, HttpContext.RequestAborted);

        private ObjectResult Denied() =>
            StatusCode(StatusCodes.Status403Forbidden, new { message = "You do not have access to Menu Access Mapping." });

        [HttpGet]
        [LogList("Menu Permissions")]
        public async Task<ActionResult<IListResponseModel<GetMenuPermissionDTO>>> GetMenuPermissions([FromQuery] GetMenuPermissionsQuery query)
        {
            if (!(await Access()).CanView)
                return Denied();
            return Ok(await _mediator.Send(query));
        }

        [HttpGet("{id}")]
        [LogView("Menu Permission")]
        public async Task<ActionResult<GetMenuPermissionDTO>> GetMenuPermissionById(int id)
        {
            if (!(await Access()).CanView)
                return Denied();

            var result = await _mediator.Send(new GetMenuPermissionByIdQuery { Id = id });
            if (result == null)
                return NotFound();
            return Ok(result);
        }

        [HttpPost]
        [LogCreate("Menu Permission")]
        public async Task<ActionResult<int>> CreateMenuPermission([FromBody] CreateMenuPermissionCommand command)
        {
            if (!(await Access()).CanEdit)
                return Denied();

            var id = await _mediator.Send(command);
            return CreatedAtAction(nameof(GetMenuPermissionById), new { id }, id);
        }

        [HttpPut("{id}")]
        [LogUpdate("Menu Permission")]
        public async Task<ActionResult> UpdateMenuPermission(int id, [FromBody] UpdateMenuPermissionCommand command)
        {
            if (!(await Access()).CanEdit)
                return Denied();

            if (id != command.Id)
                return BadRequest("ID mismatch");

            await _mediator.Send(command);
            return NoContent();
        }

        [HttpDelete("{id}")]
        [LogDelete("Menu Permission")]
        public async Task<ActionResult> DeleteMenuPermission(int id)
        {
            if (!(await Access()).CanEdit)
                return Denied();

            await _mediator.Send(new DeleteMenuPermissionCommand { Id = id });
            return NoContent();
        }
    }
}
