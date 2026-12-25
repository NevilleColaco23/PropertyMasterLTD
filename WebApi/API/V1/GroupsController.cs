using PropertyMaster.Application.Groups.CreateGroup;
using PropertyMaster.Application.Groups.DeleteGroup;
using PropertyMaster.Application.Groups.GetGroupsList;
using PropertyMaster.Application.Groups.SetGroupMembers;
using PropertyMaster.Application.Groups.UpdateGroup;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.UserActivity.Attributes;
using PropertyMaster.WebApi.API.V1;

namespace PropertyMaster.Infrastructure.API.V1;

/// <summary>
/// Team Feed groups. Each group belongs to the property selected in the app (X-Selected-Property header). Everyone at the
/// property can read them (the Team Feed needs them); changing them needs "write" access to the Group Master page.
/// The guest demo login never changes groups and never gets their members.
/// </summary>
[Authorize]
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{v:apiVersion}/groups")]
public class GroupsController : ControllerBase
{
    private readonly IMediator _mediator;

    private readonly IPageAccessGuard _pageAccess;

    public GroupsController(IMediator mediator, IPageAccessGuard pageAccess)
    {
        _mediator = mediator;
        _pageAccess = pageAccess;
    }

    private Task<PageAccess> GroupMasterAccess() =>
        _pageAccess.ForAsync(User, this.ActingUserId(0), AppPages.GroupMaster, HttpContext.RequestAborted);

    private ObjectResult Denied() =>
        StatusCode(StatusCodes.Status403Forbidden, new { message = "You do not have access to change groups." });

    [HttpGet]
    public async Task<ActionResult<List<GroupDto>>> GetList()
    {
        var groups = await _mediator.Send(new GetGroupsListQuery { PropertyId = this.SelectedPropertyId() });
        if (User.IsDemoGuest())
            groups = groups.Select(g => new GroupDto { Id = g.Id, Name = g.Name, Description = g.Description, IsMember = g.IsMember }).ToList();

        return Ok(groups);
    }

    /// <summary>What the signed-in user may do in Group Master, so the page can hide its change buttons.</summary>
    [HttpGet("access")]
    public async Task<ActionResult<PageAccess>> GetAccess() => Ok(await GroupMasterAccess());

    [HttpPost]
    [LogCreate("Group")]
    public async Task<ActionResult<int>> Create(CreateGroupCommand command)
    {
        if (!(await GroupMasterAccess()).CanEdit) return Denied();

        command.PropertyId = this.SelectedPropertyId();
        return Ok(await _mediator.Send(command));
    }

    [HttpPut("{id}")]
    [LogUpdate("Group")]
    public async Task<ActionResult> Update(int id, UpdateGroupCommand command)
    {
        if (!(await GroupMasterAccess()).CanEdit) return Denied();

        if (id != command.Id)
        {
            return BadRequest();
        }

        command.PropertyId = this.SelectedPropertyId();
        var updated = await _mediator.Send(command);

        return updated ? NoContent() : NotFound();
    }

    [HttpPut("{id}/members")]
    [LogUpdate("Group Members")]
    public async Task<ActionResult> SetMembers(int id, SetGroupMembersCommand command)
    {
        if (!(await GroupMasterAccess()).CanEdit) return Denied();

        if (id != command.GroupId)
        {
            return BadRequest();
        }

        command.PropertyId = this.SelectedPropertyId();
        var updated = await _mediator.Send(command);

        return updated ? NoContent() : NotFound();
    }

    [HttpDelete("{id}")]
    [LogDelete("Group")]
    public async Task<ActionResult> Delete(int id)
    {
        if (!(await GroupMasterAccess()).CanEdit) return Denied();

        var deleted = await _mediator.Send(new DeleteGroupCommand { PropertyId = this.SelectedPropertyId(), Id = id });

        return deleted ? NoContent() : NotFound();
    }
}
