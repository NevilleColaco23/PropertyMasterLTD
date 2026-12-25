using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.Guests;
using PropertyMaster.Application.UserActivity.Attributes;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// Guest Master: guest details with photo and documents. Needs the Guest Master menu in the user's Menu Access
    /// Mapping ("write" to change anything) and only covers the user's own properties. The demo guest login sees and changes
    /// only the guests of the demo property, and can't upload or delete photos or documents.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/GuestMaster")]
    public class GuestMasterController : ControllerBase
    {
        // Room for the multipart envelope around a file of the largest allowed size
        private const int MaxRequestBytes = GuestFileRules.MaxBytes + 64 * 1024;

        private const string NoDemoFileChanges = "The demo guest cannot upload or delete photos or documents.";

        private readonly IMediator _mediator;
        private readonly IGuestMasterAccess _access;
        private readonly int _demoPropertyId;

        public GuestMasterController(IMediator mediator, IGuestMasterAccess access, IConfiguration configuration)
        {
            _mediator = mediator;
            _access = access;
            _demoPropertyId = DemoGuest.DemoPropertyId(configuration);
        }

        private int UserId => this.ActingUserId(0);

        private async Task<GuestAccess> Access(CancellationToken ct)
        {
            // The demo guest is granted every menu automatically, so its permissions can't be trusted: it gets the demo property only
            return User.IsDemoGuest() ? new GuestAccess(true, true, new[] { _demoPropertyId }) : await _access.ForUser(UserId, ct);
        }

        private ObjectResult Denied() =>
            StatusCode(StatusCodes.Status403Forbidden, new { message = "You do not have access to do this in Guest Master." });

        [HttpGet]
        /// <param name="filter">needsDetails, noIdDocument, or empty for all</param>
        /// <param name="propertyIds">The properties selected in the app; only their guests are listed (and only those the user has access to)</param>
        public async Task<IActionResult> List([FromQuery] string? search, [FromQuery] string? filter, [FromQuery] int page,
            [FromQuery] int pageSize = 25, [FromQuery] List<int>? propertyIds = null, CancellationToken ct = default)
        {
            var access = await Access(ct);
            if (!access.CanView) return Denied();
            if (propertyIds is { Count: > 0 })
                access = access with { PropertyIds = access.PropertyIds.Intersect(propertyIds).ToList() };
            return Ok(await _mediator.Send(new GetGuestsQuery(access, search, filter, page, pageSize), ct));
        }

        [HttpGet("{guestId:long}")]
        public async Task<IActionResult> Details(long guestId, CancellationToken ct)
        {
            var access = await Access(ct);
            return access.CanView ? Ok(await _mediator.Send(new GetGuestDetailsQuery(access, guestId), ct)) : Denied();
        }

        [HttpPost]
        [LogCreate("Guest")]
        public async Task<IActionResult> Create([FromBody] SaveGuestRequest request, CancellationToken ct)
        {
            var access = await Access(ct);
            return access.CanEdit ? Ok(new { guestId = await _mediator.Send(new CreateGuestCommand(access, UserId, request), ct) }) : Denied();
        }

        [HttpPut("{guestId:long}")]
        [LogUpdate("Guest")]
        public async Task<IActionResult> Update(long guestId, [FromBody] SaveGuestRequest request, CancellationToken ct)
        {
            var access = await Access(ct);
            if (!access.CanEdit) return Denied();
            await _mediator.Send(new UpdateGuestCommand(access, UserId, guestId, request), ct);
            return NoContent();
        }

        /// <summary>The guest's photo. Not activity-logged: the list asks for one per row.</summary>
        [HttpGet("{guestId:long}/photo/{fileId}")]
        public Task<IActionResult> Photo(long guestId, string fileId, CancellationToken ct) => Serve(guestId, fileId, GuestFileRules.Photo, ct);

        [HttpGet("{guestId:long}/documents/{fileId}")]
        [LogView("Guest Document")]
        public Task<IActionResult> Document(long guestId, string fileId, CancellationToken ct) => Serve(guestId, fileId, GuestFileRules.Document, ct);

        private async Task<IActionResult> Serve(long guestId, string fileId, string kind, CancellationToken ct)
        {
            var access = await Access(ct);
            if (!access.CanView) return Denied();
            var file = await _mediator.Send(new GetGuestFileQuery(access, guestId, fileId, kind), ct);
            // Personal data: never cached, never sniffed into another type, and a download if opened directly
            Response.Headers["Cache-Control"] = "no-store";
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return File(file.Data, file.ContentType, file.FileName);
        }

        [HttpPut("{guestId:long}/photo")]
        [NotForDemoGuest(NoDemoFileChanges)]
        [RequestSizeLimit(MaxRequestBytes)]
        [LogUpdate("Guest Photo")]
        public Task<IActionResult> SetPhoto(long guestId, IFormFile file, CancellationToken ct)
            => Upload(guestId, GuestFileRules.Photo, "Photo", file, ct);

        [HttpPost("{guestId:long}/documents")]
        [NotForDemoGuest(NoDemoFileChanges)]
        [RequestSizeLimit(MaxRequestBytes)]
        [LogCreate("Guest Document")]
        public Task<IActionResult> AddDocument(long guestId, IFormFile file, [FromForm] string type, CancellationToken ct)
            => Upload(guestId, GuestFileRules.Document, type, file, ct);

        private async Task<IActionResult> Upload(long guestId, string kind, string type, IFormFile file, CancellationToken ct)
        {
            var access = await Access(ct);
            if (!access.CanEdit) return Denied();
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            return Ok(new { id = await _mediator.Send(new AddGuestFileCommand(access, UserId, guestId, kind, type, file.FileName, buffer.ToArray()), ct) });
        }

        [HttpDelete("{guestId:long}/files/{fileId}")]
        [NotForDemoGuest(NoDemoFileChanges)]
        [LogDelete("Guest File")]
        public async Task<IActionResult> DeleteFile(long guestId, string fileId, CancellationToken ct)
        {
            var access = await Access(ct);
            if (!access.CanEdit) return Denied();
            await _mediator.Send(new DeleteGuestFileCommand(access, UserId, guestId, fileId), ct);
            return NoContent();
        }
    }
}
