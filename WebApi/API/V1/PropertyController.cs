using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Application.Property.CreateProperty;
using PropertyMaster.Application.Property.GetProperty;
using PropertyMaster.Application.Property.UpdateProperty;
using PropertyMaster.Application.Property.DeleteProperty;
using PropertyMaster.Application.UserActivity.Attributes;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.WebApi.API.V1;

namespace PropertyMaster.Infrastructure.API.V1;

[Authorize]
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{v:apiVersion}/property")]
public class PropertyController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly IPageAccessGuard _pageAccess;

    public PropertyController(IMediator mediator, IPageAccessGuard pageAccess)
    {
        _mediator = mediator;
        _pageAccess = pageAccess;
    }

    /// <summary>
    /// Property Master access for the signed-in user: system admins, or the Property Master menu permission
    /// ("read" to list, "write" to create, change or delete); never the guest demo login.
    /// </summary>
    private Task<PageAccess> PropertyMasterAccess() =>
        _pageAccess.ForAsync(User, this.ActingUserId(0), AppPages.PropertyMaster, HttpContext.RequestAborted);

    private ObjectResult Denied() =>
        StatusCode(StatusCodes.Status403Forbidden, new { message = "You do not have access to Property Master." });

    /// <summary>
    /// Get ALL properties - Used by Property Master admin page
    /// Returns every property in the database for management purposes
    /// </summary>
    [HttpGet]
    [LogList("Properties")]
    public async Task<ActionResult<IListResponseModel<GetPropertyDto>>> GetList([FromQuery] GetPropertyListQuery query)
    {
        if (!(await PropertyMasterAccess()).CanView)
            return Denied();

        try
        {
            var result = await _mediator.Send(query);
            return Ok(result);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"PropertyController.GetList failed: {ex}");
            return BadRequest(new { error = "The properties could not be loaded." });
        }
    }

    /// <summary>
    /// Get ONLY properties user has access to - Used by Property Selector
    /// Filters based on User.PropertyAccessList
    /// </summary>
    [HttpGet("accessible")]
    [LogList("Properties", Description = "User accessed their property list")]
    public async Task<ActionResult<IListResponseModel<GetPropertyDto>>> GetAccessibleProperties([FromQuery] GetUserAccessiblePropertiesQuery query)
    {
        try
        {
            var result = await _mediator.Send(query);
            return Ok(result);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"PropertyController.GetAccessibleProperties failed: {ex}");
            return BadRequest(new { error = "Your properties could not be loaded." });
        }
    }

    [HttpGet("{id}")]
    [LogView("Property")]
    public async Task<ActionResult<GetPropertyDto>> GetById(int id)
    {
        if (!(await PropertyMasterAccess()).CanView)
            return Denied();

        var result = await _mediator.Send(new GetPropertyListQuery());
        var property = result.Results?.FirstOrDefault(p => p.Id == id);

        if (property == null)
            return NotFound();

        return Ok(property);
    }

    [HttpPost]
    [LogCreate("Property")]
    public async Task<ActionResult<int>> Create(CreatePropertyCommand command)
    {
        if (!(await PropertyMasterAccess()).CanEdit)
            return Denied();

        var id = await _mediator.Send(command);
        return CreatedAtAction(nameof(GetById), new { id }, id);
    }

    [HttpPut("{id}")]
    [LogUpdate("Property")]
    public async Task<ActionResult> Update(int id, [FromBody] UpdatePropertyCommand command)
    {
        if (!(await PropertyMasterAccess()).CanEdit)
            return Denied();

        if (id != command.Id)
            return BadRequest("ID mismatch");

        await _mediator.Send(command);
        return NoContent();
    }

    [HttpDelete("{id}")]
    [LogDelete("Property")]
    public async Task<ActionResult> Delete(int id)
    {
        if (!(await PropertyMasterAccess()).CanEdit)
            return Denied();

        await _mediator.Send(new DeletePropertyCommand { Id = id });
        return NoContent();
    }

    /// <summary>
    /// Log property selection - When user selects which property(ies) to work with
    /// This creates an audit trail of property context switches
    /// </summary>
    [HttpPost("selection/log")]
    [LogCreate("Property Selection", Description = "User selected property context")]
    public ActionResult LogPropertySelection([FromBody] PropertySelectionLogRequest request)
    {
        // The ActivityLoggingActionFilter does the logging; this action only has to succeed
        return Ok(new { success = true, message = "Property selection logged" });
    }
}

/// <summary>
/// Request model for property selection logging
/// </summary>
public class PropertySelectionLogRequest
{
    public List<int>? PropertyIds { get; set; }
    public string? PropertyNames { get; set; }
}
