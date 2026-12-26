namespace PropertyMaster.Application.Assistant;

/// <summary>What became of one counted call: exactly one of Answer, Refused and Failure is set.</summary>
/// <param name="Refused">The caller may not send a message now; nothing was counted or called.</param>
/// <param name="Failure">The provider was busy or unreachable; the message was given back.</param>
/// <param name="Remaining">Messages left today after this call.</param>
public sealed record AssistantCountedCall<T>(T? Answer, AssistantAccessResult? Refused, AssistantProviderException? Failure, int Remaining) where T : class;

/// <summary>
/// One message to the AI provider under the assistant's rules, for the chat and for the Query Builder's sentences:
/// checks the caller, counts the message, and gives it back when the provider is busy or unreachable.
/// </summary>
public sealed class AssistantMessageCounter
{
    private readonly IAssistantAccessPolicy _policy;
    private readonly IAssistantUsageStore _usage;
    private readonly TimeProvider _clock;

    public AssistantMessageCounter(IAssistantAccessPolicy policy, IAssistantUsageStore usage, TimeProvider clock)
    {
        _policy = policy;
        _usage = usage;
        _clock = clock;
    }

    public async Task<AssistantCountedCall<T>> CallAsync<T>(AssistantCaller caller, Func<Task<T>> call, CancellationToken ct = default) where T : class
    {
        // The API checks everything on every message; the UI is only a convenience.
        var access = await _policy.CheckAsync(caller, ct);
        if (!access.IsAllowed) return new(null, access, null, access.Remaining);

        // Count the message now (atomic), so parallel requests can't go past the limit. A message the provider never answers is given back.
        var subject = AssistantUsageKey.For(caller);
        var day = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);
        if (!await _usage.TryConsumeAsync(subject, day, access.Limit, ct))
            return new(null, access with { Status = caller.IsDemoGuest ? AssistantAccessStatus.GuestLimitReached : AssistantAccessStatus.LimitReached, Used = access.Limit }, null, 0);

        try
        {
            return new(await call(), null, null, Math.Max(0, access.Limit - access.Used - 1));
        }
        catch (AssistantProviderException ex)
        {
            await _usage.ReleaseAsync(subject, day, CancellationToken.None);
            return new(null, null, ex, Math.Max(0, access.Limit - access.Used));
        }
    }
}
