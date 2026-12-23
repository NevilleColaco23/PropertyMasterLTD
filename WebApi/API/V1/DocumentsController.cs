using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.Assistant;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>The JSON body of an import. Markdown or plain text only.</summary>
    public sealed record ImportDocumentBody(int PropertyId, string? DocumentKey, string? Title, string? Language, string? Content);

    /// <summary>
    /// The documents the assistant answers questions from. Import and delete need write access to the property (Property Master
    /// write permission or system admin, and the property in the user's own list; the demo property takes a system admin) and are never
    /// open to the shared demo guest. The handler decides all of it; this controller only passes the signed-in caller on.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/Documents")]
    public class DocumentsController : ControllerBase
    {
        /// <summary>Up to 100,000 characters (a few bytes each in UTF-8) plus the other fields.</summary>
        public const long MaxRequestBytes = 600_000;

        private readonly IMediator _mediator;
        private readonly IAssistantCallerContext _caller;

        public DocumentsController(IMediator mediator, IAssistantCallerContext caller)
        {
            _mediator = mediator;
            _caller = caller;
        }

        /// <summary>The documents of a property: title, language, sections, last update. No text, no embeddings. Needs the same access as import and delete.</summary>
        [HttpGet]
        public async Task<IActionResult> List([FromQuery] int propertyId, CancellationToken ct)
        {
            var result = await _mediator.Send(new ListDocumentsQuery(_caller.Caller, propertyId), ct);
            return result.Status == DocumentListStatus.Ok ? Ok(result.Documents) : StatusCode(StatusCodes.Status403Forbidden, new { message = result.Message });
        }

        /// <summary>Imports a document, or re-imports it (same propertyId and documentKey): unchanged text is not embedded again, chunks that no longer exist are removed.</summary>
        [HttpPost("Import")]
        [RequestSizeLimit(MaxRequestBytes)]
        public async Task<IActionResult> Import([FromBody] ImportDocumentBody? body, CancellationToken ct)
        {
            if (body == null) return BadRequest(new { message = "A JSON body is required." });
            var result = await _mediator.Send(new ImportDocumentCommand(_caller.Caller, body.PropertyId, body.DocumentKey, body.Title, body.Language, body.Content), ct);
            return result.Status switch
            {
                DocumentImportStatus.Imported => Ok(result),
                DocumentImportStatus.Invalid => BadRequest(result),
                DocumentImportStatus.Forbidden => StatusCode(StatusCodes.Status403Forbidden, result),
                DocumentImportStatus.EmbeddingsNotConfigured => StatusCode(StatusCodes.Status503ServiceUnavailable, result),
                _ => StatusCode(StatusCodes.Status503ServiceUnavailable, result)
            };
        }

        /// <summary>The file name and text of a document, for the browser to save. Same access as import and delete.</summary>
        [HttpGet("{documentId}/Download")]
        public async Task<IActionResult> Download(string documentId, CancellationToken ct)
        {
            var result = await _mediator.Send(new DownloadDocumentQuery(_caller.Caller, documentId), ct);
            return result.Status switch
            {
                DocumentDownloadStatus.Ok => Ok(new { result.FileName, result.Content, result.Rebuilt }),
                DocumentDownloadStatus.NotFound => NotFound(new { message = result.Message }),
                _ => StatusCode(StatusCodes.Status403Forbidden, new { message = result.Message })
            };
        }

        /// <summary>Deletes every chunk of a document. Access is checked against the property the document is stored under.</summary>
        [HttpDelete("{documentId}")]
        public async Task<IActionResult> Delete(string documentId, CancellationToken ct)
        {
            var result = await _mediator.Send(new DeleteDocumentCommand(_caller.Caller, documentId), ct);
            return result.Status switch
            {
                DocumentDeleteStatus.Deleted => Ok(result),
                DocumentDeleteStatus.NotFound => NotFound(result),
                _ => StatusCode(StatusCodes.Status403Forbidden, result)
            };
        }
    }
}
