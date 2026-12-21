using Microsoft.AspNetCore.Mvc;
using Microsoft.FeatureManagement;
using PropertyMaster.Application.Assistant;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// The signed-in caller of the assistant, from the request's token: who they are, and which properties they may work
    /// with (their own, or only the demo property for the demo guest). Never from anything the client sends in the body.
    /// </summary>
    public class HttpAssistantCallerContext : IAssistantCallerContext
    {
        private readonly IHttpContextAccessor _http;
        private readonly IUserPropertyScope _scope;

        public HttpAssistantCallerContext(IHttpContextAccessor http, IUserPropertyScope scope)
        {
            _http = http;
            _scope = scope;
        }

        private System.Security.Claims.ClaimsPrincipal? User => _http.HttpContext?.User;

        private int UserId
        {
            get
            {
                var claim = User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                            ?? User?.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub)?.Value;
                return int.TryParse(claim, out var id) ? id : 0;
            }
        }

        public AssistantCaller Caller => new(UserId, User.IsDemoGuest());

        public async Task<IReadOnlyList<int>> AllowedPropertyIdsAsync(CancellationToken ct = default) =>
            User == null ? Array.Empty<int>() : await _scope.PropertyIdsAsync(User, UserId, ct);
    }

    /// <summary>
    /// The AI booking assistant. The API decides everything here, never the UI: 403 when the assistant is off for the
    /// caller or their access has ended, 429 when today's messages are used up, with the friendly text in "reply".
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/Assistant")]
    public class AssistantController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly IFeatureManager _features;
        private readonly IAssistantCallerContext _context;

        public AssistantController(IMediator mediator, IFeatureManager features, IAssistantCallerContext context)
        {
            _mediator = mediator;
            _features = features;
            _context = context;
        }

        /// <summary>Whether the signed-in user can use the assistant now, so the app shows the chat panel only for them.</summary>
        [HttpGet("status")]
        public async Task<IActionResult> Status(CancellationToken ct)
        {
            var status = await _mediator.Send(new AssistantStatusQuery(_context.Caller), ct);
            // The feature filter and the status query share one rule; the feature manager is the gate everything else uses
            var available = await _features.IsEnabledAsync(AssistantFeature.Name, ct);
            return Ok(status with { Available = available });
        }

        /// <summary>
        /// Cancel: discards the action the assistant asked the user to confirm. Only the caller's own waiting action is
        /// touched (someone else's id, or one from another conversation, is a 404; a missing or invalid conversationId is a 400), and it costs no message. Always allowed, even when the assistant is off.
        /// </summary>
        [HttpDelete("pending/{id}")]
        public async Task<IActionResult> DiscardPending(string id, [FromQuery] string? conversationId, CancellationToken ct)
        {
            if (AssistantConversation.Normalize(conversationId) == null)
                return BadRequest(new { reply = AssistantMessages.InvalidConversation });
            var discarded = await _mediator.Send(new DiscardPendingActionCommand(_context.Caller.UserId, conversationId, id), ct);
            return discarded ? NoContent() : NotFound(new { reply = "Nothing was waiting for confirmation." });
        }

        /// <summary>One chat turn: the new message plus the conversation so far.</summary>
        [HttpPost("chat")]
        public async Task<IActionResult> Chat([FromBody] AssistantChatRequest body, CancellationToken ct)
        {
            if (body == null) return BadRequest(new { reply = AssistantMessages.Invalid, reason = "invalid" });

            if (!await _features.IsEnabledAsync(AssistantFeature.Name, ct))
            {
                // Disabled, expired, not enabled (403) or out of messages today (429)
                var why = await _mediator.Send(new AssistantStatusQuery(_context.Caller), ct);
                var limit = why.Reason is "limitReached" or "guestLimitReached";
                var reply = why.Reason switch
                {
                    "limitReached" => AssistantMessages.LimitReached,
                    "guestLimitReached" => AssistantMessages.GuestLimitReached,
                    "guestDisabled" => AssistantMessages.GuestDisabled,
                    "notEnabled" => AssistantMessages.NotEnabled,
                    "expired" => AssistantMessages.Expired,
                    _ => AssistantMessages.Disabled
                };
                return StatusCode(limit ? StatusCodes.Status429TooManyRequests : StatusCodes.Status403Forbidden,
                    new { reply, reason = why.Reason, remainingToday = limit ? 0 : (int?)null });
            }

            var result = await _mediator.Send(new AssistantChatCommand(_context.Caller, body.Message, body.History, body.ConfirmActionId, body.ConversationId), ct);
            var payload = new { reply = result.Reply, reason = result.Reason, remainingToday = result.RemainingToday, pendingActionId = result.PendingActionId, sources = result.Sources };
            return result.Outcome switch
            {
                AssistantChatOutcome.Replied => Ok(payload),
                AssistantChatOutcome.Forbidden => StatusCode(StatusCodes.Status403Forbidden, payload),
                AssistantChatOutcome.LimitReached => StatusCode(StatusCodes.Status429TooManyRequests, payload),
                AssistantChatOutcome.Invalid => BadRequest(payload),
                _ => StatusCode(StatusCodes.Status503ServiceUnavailable, payload)
            };
        }
    }
}
