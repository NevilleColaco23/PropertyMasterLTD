using Microsoft.Extensions.Logging;

namespace PropertyMaster.Application.Assistant;

/// <summary>The name of the feature (Microsoft.FeatureManagement) that says "this caller may use the assistant right now".</summary>
public static class AssistantFeature
{
    public const string Name = "Assistant";
    public const string FilterName = "AssistantAccess";
}

// ----- What the API receives and sends -----

/// <param name="Role">"user" or "assistant". Nothing else is accepted from the client, so history can't carry a fake system prompt or tool result.</param>
public sealed record AssistantChatMessage(string Role, string Content);

/// <summary>
/// One chat turn. ConversationId (a GUID the panel makes when it starts) is required: waiting actions are kept per conversation. ConfirmActionId is what a Confirm button sends back for an action the assistant asked to confirm;
/// typing an explicit "yes" also confirms it.
/// </summary>
public sealed record AssistantChatRequest(string? Message, List<AssistantChatMessage>? History, string? ConfirmActionId, string? ConversationId = null);

public enum AssistantChatOutcome
{
    Replied,
    /// <summary>Not allowed (switch off, no access, expired): HTTP 403.</summary>
    Forbidden,
    /// <summary>Today's messages are used up: HTTP 429.</summary>
    LimitReached,
    /// <summary>The message was empty or too long: HTTP 400.</summary>
    Invalid,
    /// <summary>The AI provider is busy (it returned 429) or cannot be reached: HTTP 503. The message was not counted.</summary>
    ProviderUnavailable
}

public sealed record AssistantChatResult(
    AssistantChatOutcome Outcome, string Reply, int? RemainingToday = null, string? Reason = null, string? PendingActionId = null,
    IReadOnlyList<AssistantSource>? Sources = null);

/// <summary>The "assistant available" value for the Angular chat panel and the Query Builder page.</summary>
/// <param name="Message">Why the assistant is not available, ready to show; null while it is.</param>
public sealed record AssistantStatus(bool Available, string Reason, int? RemainingToday, string? Message = null)
{
    /// <summary>Today's messages are used up (429), as opposed to no access (403).</summary>
    public bool IsLimit() => Reason is "limitReached" or "guestLimitReached";

    /// <summary>The text for a caller the feature refused. The feature can also be off in the configuration, which the policy does not know.</summary>
    public string WhyNot() => string.IsNullOrEmpty(Message) ? AssistantMessages.Disabled : Message;
}

public static class AssistantMessages
{
    public const string Disabled = "The assistant is switched off.";
    public const string GuestDisabled = "The assistant is not available in the demo.";
    public const string NotEnabled = "The assistant is not enabled for your account. Ask an admin to turn it on.";
    public const string Expired = "Your access to the assistant has ended. Ask an admin to extend it.";
    public const string LimitReached = "You have used all of your assistant messages for today. Please try again tomorrow.";
    public const string GuestLimitReached = "The demo limit for today is used up: the demo's daily assistant messages are shared by all visitors. Please try again tomorrow.";
    public const string ProviderBusy = "The assistant is very busy right now. Please try again in a minute. This message was not counted.";
    public const string ProviderUnreachable = "The assistant is not reachable right now. Please try again later. This message was not counted.";
    public const string Invalid = "Please type a message (up to 1000 characters).";
    public const string InvalidConversation = "The chat could not be matched to a conversation. Please reload the page and try again.";

    public static string For(AssistantAccessStatus status) => status switch
    {
        AssistantAccessStatus.Disabled => Disabled,
        AssistantAccessStatus.GuestDisabled => GuestDisabled,
        AssistantAccessStatus.NotEnabled => NotEnabled,
        AssistantAccessStatus.Expired => Expired,
        AssistantAccessStatus.LimitReached => LimitReached,
        AssistantAccessStatus.GuestLimitReached => GuestLimitReached,
        _ => ""
    };

    public static string ReasonOf(AssistantAccessStatus status) => status switch
    {
        AssistantAccessStatus.Allowed => "ok",
        AssistantAccessStatus.Disabled => "disabled",
        AssistantAccessStatus.GuestDisabled => "guestDisabled",
        AssistantAccessStatus.NotEnabled => "notEnabled",
        AssistantAccessStatus.Expired => "expired",
        AssistantAccessStatus.LimitReached => "limitReached",
        AssistantAccessStatus.GuestLimitReached => "guestLimitReached",
        _ => "unknown"
    };
}

// ----- The agent (implemented with Semantic Kernel in Infrastructure) -----

public enum AssistantProviderFailure { Busy, Unreachable }

/// <summary>The AI provider answered 429 (busy) or could not be reached. The message carries wording that is safe to show.</summary>
public class AssistantProviderException : Exception
{
    public AssistantProviderFailure Failure { get; }

    /// <summary>The "reason" the client gets.</summary>
    public string Reason => Failure == AssistantProviderFailure.Busy ? "providerBusy" : "providerUnreachable";

    public AssistantProviderException(AssistantProviderFailure failure, Exception? inner = null)
        : base(failure == AssistantProviderFailure.Busy ? AssistantMessages.ProviderBusy : AssistantMessages.ProviderUnreachable, inner) =>
        Failure = failure;
}

/// <summary>What the agent gets: already-cleaned history and the new message. Who the caller is comes from <see cref="IAssistantCallerContext"/>.</summary>
public sealed record AssistantAgentRequest(string Message, IReadOnlyList<AssistantChatMessage> History);

public sealed record AssistantAgentReply(string Reply, string? PendingActionId = null);

/// <summary>The assistant. The rest of the code does not know which AI provider is behind it.</summary>
public interface IAssistantAgent
{
    /// <exception cref="AssistantProviderException">The provider is busy or unreachable.</exception>
    Task<AssistantAgentReply> ReplyAsync(AssistantAgentRequest request, CancellationToken ct = default);
}

/// <summary>
/// What the tools need to know about the current turn: who confirmed what. Scoped (one per request). The chat
/// handler fills it in before the agent runs.
/// </summary>
public sealed class AssistantTurnContext
{
    public string RequestId { get; set; } = Guid.NewGuid().ToString("N");
    public string LastUserMessage { get; set; } = "";
    public string? ConfirmActionId { get; set; }
    /// <summary>The chat panel's conversation (a GUID): waiting actions are only visible inside it.</summary>
    public string ConversationId { get; set; } = "";
    /// <summary>Set by a tool that staged an action this turn, so the API can hand the id to a Confirm button.</summary>
    public string? StagedActionId { get; set; }
    /// <summary>Document matches the document tool returned this turn. The reply's "sources" come from here, never from the model's text.</summary>
    public List<AssistantSource> Sources { get; } = new();
}

// ----- Cleaning what the client sends -----

public static class AssistantHistory
{
    public const int MaxMessageLength = 1000;
    public const int MaxHistoryMessages = 20;
    public const int MaxHistoryContentLength = 2000;

    /// <summary>The last messages, "user" and "assistant" only, trimmed; everything else is dropped.</summary>
    public static List<AssistantChatMessage> Clean(IEnumerable<AssistantChatMessage>? history) =>
        (history ?? Enumerable.Empty<AssistantChatMessage>())
            .Where(m => m != null && !string.IsNullOrWhiteSpace(m.Content)
                        && (string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase)))
            .Select(m => new AssistantChatMessage(m.Role.ToLowerInvariant(), Truncate(m.Content.Trim(), MaxHistoryContentLength)))
            .TakeLast(MaxHistoryMessages)
            .ToList();

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max];
}

// ----- Chat -----

public sealed record AssistantChatCommand(AssistantCaller Caller, string? Message, IReadOnlyList<AssistantChatMessage>? History, string? ConfirmActionId, string? ConversationId = null)
    : IRequest<AssistantChatResult>;

public sealed record AssistantStatusQuery(AssistantCaller Caller) : IRequest<AssistantStatus>;

public class AssistantChatHandler :
    IRequestHandler<AssistantChatCommand, AssistantChatResult>,
    IRequestHandler<AssistantStatusQuery, AssistantStatus>
{
    private readonly IAssistantAccessPolicy _policy;
    private readonly AssistantMessageCounter _counter;
    private readonly IAssistantAgent _agent;
    private readonly AssistantTurnContext _turn;
    private readonly ILogger<AssistantChatHandler> _log;

    public AssistantChatHandler(IAssistantAccessPolicy policy, IAssistantUsageStore usage, IAssistantAgent agent,
        AssistantTurnContext turn, TimeProvider clock, ILogger<AssistantChatHandler> log)
    {
        _policy = policy;
        _counter = new AssistantMessageCounter(policy, usage, clock);
        _agent = agent;
        _turn = turn;
        _log = log;
    }

    public async Task<AssistantStatus> Handle(AssistantStatusQuery request, CancellationToken ct)
    {
        var access = await _policy.CheckAsync(request.Caller, ct);
        return new AssistantStatus(access.IsAllowed, AssistantMessages.ReasonOf(access.Status), access.IsAllowed || access.IsLimit ? access.Remaining : null,
            access.IsAllowed ? null : AssistantMessages.For(access.Status));
    }

    public async Task<AssistantChatResult> Handle(AssistantChatCommand request, CancellationToken ct)
    {
        var message = request.Message?.Trim() ?? "";
        if (message.Length == 0 || message.Length > AssistantHistory.MaxMessageLength)
            return new AssistantChatResult(AssistantChatOutcome.Invalid, AssistantMessages.Invalid);

        // Waiting actions are kept per conversation, so every chat must say which one it is (a GUID); no message is counted for a bad request
        var conversation = AssistantConversation.Normalize(request.ConversationId);
        if (conversation == null)
            return new AssistantChatResult(AssistantChatOutcome.Invalid, AssistantMessages.InvalidConversation);

        var counted = await _counter.CallAsync(request.Caller, () =>
        {
            _turn.RequestId = Guid.NewGuid().ToString("N");
            _turn.ConversationId = conversation;
            _turn.LastUserMessage = message;
            _turn.ConfirmActionId = string.IsNullOrWhiteSpace(request.ConfirmActionId) ? null : request.ConfirmActionId.Trim();
            _turn.StagedActionId = null;
            _turn.Sources.Clear();
            return _agent.ReplyAsync(new AssistantAgentRequest(message, AssistantHistory.Clean(request.History)), ct);
        }, ct);

        if (counted.Refused is { } access) return Refused(access);
        if (counted.Failure is { } ex)
        {
            _log.LogWarning(ex, "Assistant provider {Failure}", ex.Failure);
            return new AssistantChatResult(AssistantChatOutcome.ProviderUnavailable, ex.Message, counted.Remaining, ex.Reason);
        }

        var reply = counted.Answer!;
        return new AssistantChatResult(AssistantChatOutcome.Replied, reply.Reply, counted.Remaining,
            PendingActionId: reply.PendingActionId ?? _turn.StagedActionId,
            Sources: _turn.Sources.Count == 0 ? null : _turn.Sources.ToList());
    }

    private static AssistantChatResult Refused(AssistantAccessResult access) =>
        new(access.IsLimit ? AssistantChatOutcome.LimitReached : AssistantChatOutcome.Forbidden,
            AssistantMessages.For(access.Status), access.IsLimit ? 0 : null, AssistantMessages.ReasonOf(access.Status));
}
