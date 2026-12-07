using PropertyMaster.Application.Groups.CreateGroup;
using PropertyMaster.Application.Groups.DeleteGroup;
using PropertyMaster.Application.Groups.GetGroupsList;
using PropertyMaster.Application.Groups.SetGroupMembers;
using PropertyMaster.Application.Groups.UpdateGroup;
using PropertyMaster.Application.UserActivity.Attributes;
using PropertyMaster.WebApi.API.V1;

namespace PropertyMaster.Infrastructure.API.V1;

/// <summary>Team Feed groups. Each group belongs to the property selected in the app (X-Selected-Property header).</summary>
[Authorize]
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{v:apiVersion}/groups")]
public class GroupsController : ControllerBase
{
    private readonly IMediator _mediator;

    public GroupsController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    [LogList("Groups")]
    public async Task<ActionResult<List<GroupDto>>> GetList()
        => Ok(await _mediator.Send(new GetGroupsListQuery { PropertyId = this.SelectedPropertyId() }));

    [HttpPost]
    [LogCreate("Group")]
    public async Task<ActionResult<int>> Create(CreateGroupCommand command)
    {
        command.PropertyId = this.SelectedPropertyId();
        return Ok(await _mediator.Send(command));
    }

    [HttpPut("{id}")]
    [LogUpdate("Group")]
    public async Task<ActionResult> Update(int id, UpdateGroupCommand command)
    {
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
        var deleted = await _mediator.Send(new DeleteGroupCommand { PropertyId = this.SelectedPropertyId(), Id = id });

        return deleted ? NoContent() : NotFound();
    }
}
