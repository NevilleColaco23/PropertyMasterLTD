using PropertyMaster.Application.Posts;
using PropertyMaster.Application.Posts.AcknowledgeComment;
using PropertyMaster.Application.Posts.AcknowledgePost;
using PropertyMaster.Application.Posts.AddComment;
using PropertyMaster.Application.Posts.CreatePost;
using PropertyMaster.Application.Posts.DeletePost;
using PropertyMaster.Application.Posts.GetFeedPeople;
using PropertyMaster.Application.Posts.GetPostsList;
using PropertyMaster.Application.Posts.PostFiles;
using PropertyMaster.Application.UserActivity.Attributes;
using PropertyMaster.WebApi.API.V1;

namespace PropertyMaster.Infrastructure.API.V1;

/// <summary>
/// The Team Feed. Everything is scoped to the property selected in the app (X-Selected-Property header): a post is
/// seen by everyone with access to that property, or only by one of the author's groups there.
/// </summary>
[Authorize]
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{v:apiVersion}/posts")]
public class PostsController : ControllerBase
{
    // Room for the multipart envelope around a file of the largest allowed size
    private const int MaxUploadRequestBytes = PostFileRules.MaxBytes + 64 * 1024;

    private readonly IMediator _mediator;

    public PostsController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<ActionResult<List<PostDto>>> GetList([FromQuery] int? limit = null)
        => Ok(await _mediator.Send(new GetPostsListQuery { PropertyId = this.SelectedPropertyId(), Limit = limit ?? 100 }));

    /// <summary>The people of the selected property: who can be @mentioned and added to its groups.</summary>
    [HttpGet("people")]
    public async Task<ActionResult<List<FeedMember>>> GetPeople()
    {
        // The guest login is open to anyone, so it gets no names of the people who have access to the demo property
        if (User.IsDemoGuest()) return Ok(new List<FeedMember>());

        return Ok(await _mediator.Send(new GetFeedPeopleQuery { PropertyId = this.SelectedPropertyId() }));
    }

    [HttpPost]
    [LogCreate("Post")]
    public async Task<ActionResult<int>> Create(CreatePostCommand command)
    {
        command.PropertyId = this.SelectedPropertyId();
        return Ok(await _mediator.Send(command));
    }

    /// <summary>Uploads a photo (JPEG, PNG, WebP) or PDF to attach to the post being written. Send its id in AttachmentFileIds.</summary>
    [HttpPost("files")]
    [RequestSizeLimit(MaxUploadRequestBytes)]
    [LogCreate("Post Attachment")]
    public async Task<ActionResult<PostFileInfo>> UploadFile(IFormFile file, CancellationToken ct)
    {
        // No anonymous file hosting: everyone who tries the demo would see what another visitor uploaded
        if (User.IsDemoGuest())
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Attachments are turned off in the guest demo." });

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        return Ok(await _mediator.Send(new UploadPostFileCommand(this.SelectedPropertyId(), file.FileName, buffer.ToArray()), ct));
    }

    /// <summary>A post's attachment, for someone who can see the post. Not activity-logged: the feed asks for one per photo.</summary>
    [HttpGet("{id}/files/{fileId}")]
    public async Task<IActionResult> GetFile(int id, string fileId, CancellationToken ct)
    {
        var file = await _mediator.Send(new GetPostFileQuery(this.SelectedPropertyId(), id, fileId), ct);

        // Files never change, so the browser may keep them; "private" keeps shared caches out. Never sniffed into another type.
        Response.Headers["Cache-Control"] = "private, max-age=86400";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(file.Data, file.ContentType);
    }

    [HttpDelete("{id}")]
    [LogDelete("Post")]
    public async Task<ActionResult> Delete(int id)
    {
        await _mediator.Send(new DeletePostCommand { Id = id });

        return NoContent();
    }

    [HttpPost("{id}/comments")]
    [LogCreate("PostComment")]
    public async Task<ActionResult<int>> AddComment(int id, AddCommentCommand command)
    {
        if (id != command.PostId) return BadRequest();

        command.PropertyId = this.SelectedPropertyId();
        return Ok(await _mediator.Send(command));
    }

    [HttpPost("{id}/acknowledge")]
    [LogUpdate("Post")]
    public async Task<ActionResult> AcknowledgePost(int id, AcknowledgePostCommand command)
    {
        if (id != command.PostId) return BadRequest();

        command.PropertyId = this.SelectedPropertyId();
        await _mediator.Send(command);

        return NoContent();
    }

    [HttpPost("{id}/comments/{commentId}/acknowledge")]
    [LogUpdate("PostComment")]
    public async Task<ActionResult> AcknowledgeComment(int id, int commentId, AcknowledgeCommentCommand command)
    {
        if (id != command.PostId || commentId != command.CommentId) return BadRequest();

        command.PropertyId = this.SelectedPropertyId();
        await _mediator.Send(command);

        return NoContent();
    }
}
