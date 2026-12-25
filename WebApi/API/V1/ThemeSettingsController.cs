using PropertyMaster.Application.ThemeSettings;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// The signed-in user's own theme (the picker on the Profile page and the dashboard). The guest demo is one shared
    /// account, so a guest's choice is not saved here: their browser remembers it.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiVersion}/theme-settings")]
    public class ThemeSettingsController : ControllerBase
    {
        private const string NoAccount = "This sign-in has no account to save a theme for.";
        // Room for the multipart envelope around a photo of the largest allowed size
        private const int MaxUploadRequestBytes = BackgroundPhotoRules.MaxBytes + 64 * 1024;

        private readonly IMediator _mediator;

        public ThemeSettingsController(IMediator mediator) => _mediator = mediator;

        [HttpGet]
        public async Task<ActionResult<ThemeSettingsDto>> Get(CancellationToken cancellationToken)
        {
            // An external (Google) sign-in may have no account here, and so nothing saved
            if (User.IsDemoGuest() || User.UserId() is not { } userId) return Ok(new ThemeSettingsDto(null, false));
            return Ok(await _mediator.Send(new GetThemeSettingsQuery(userId), cancellationToken));
        }

        [HttpPut]
        [NotForDemoGuest("The demo guest's theme is kept in the browser only.")]
        public async Task<ActionResult> Save([FromBody] SaveThemeSettingsRequest request, CancellationToken cancellationToken)
        {
            if (User.UserId() is not { } userId) return BadRequest(new { message = NoAccount });
            await _mediator.Send(new SaveThemeSettingsCommand(userId, request.Theme, request.DashboardTiles, request.Background), cancellationToken);
            return NoContent();
        }

        /// <summary>The user's own background photo (JPEG, PNG, WebP). It replaces the one they had. Only they can get it.</summary>
        [HttpPost("photo")]
        [NotForDemoGuest("Your own photo is turned off in the guest demo.")]
        [RequestSizeLimit(MaxUploadRequestBytes)]
        public async Task<ActionResult> UploadPhoto(IFormFile file, CancellationToken cancellationToken)
        {
            if (User.UserId() is not { } userId) return BadRequest(new { message = NoAccount });

            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, cancellationToken);
            return Ok(new { photoId = await _mediator.Send(new SaveBackgroundPhotoCommand(userId, buffer.ToArray()), cancellationToken) });
        }

        [HttpGet("photo/{photoId}")]
        public async Task<IActionResult> GetPhoto(string photoId, CancellationToken cancellationToken)
        {
            var photo = User.UserId() is { } userId
                ? await _mediator.Send(new GetBackgroundPhotoQuery(userId, photoId), cancellationToken)
                : null;
            if (photo == null) return NotFound();

            // A new photo gets a new id, so the browser may keep this one; "private" keeps shared caches out
            Response.Headers["Cache-Control"] = "private, max-age=2592000";
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return File(photo.Data, photo.ContentType);
        }

        [HttpDelete("photo")]
        [NotForDemoGuest("Your own photo is turned off in the guest demo.")]
        public async Task<ActionResult> DeletePhoto(CancellationToken cancellationToken)
        {
            if (User.UserId() is not { } userId) return BadRequest(new { message = NoAccount });
            await _mediator.Send(new DeleteBackgroundPhotoCommand(userId), cancellationToken);
            return NoContent();
        }
    }
}
